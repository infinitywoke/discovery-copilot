#if WINDOWS_AUDIO
using System.Runtime.InteropServices;

namespace DiscoveryCopilot.Audio;

/// <summary>
/// Application (process-tree) loopback capture via ActivateAudioInterfaceAsync("VAD\\Process_Loopback").
/// Captures ONLY the audio rendered by the target process tree (e.g. WhatsApp Desktop), independent of which
/// output device (earphones) it plays to. Based on Microsoft's ApplicationLoopback sample, implemented with
/// raw COM interop because NAudio 2.2.1 does not wrap it. Format requested: 48 kHz, 16-bit, stereo PCM.
/// </summary>
public sealed class ProcessLoopbackCapture : ICaptureSource
{
    const int SampleRate = 48000, Channels = 2, Bits = 16;
    readonly int _pid;
    Thread? _thread;
    volatile bool _run;
    readonly ManualResetEventSlim _started = new();
    Exception? _startError;

    public string Name => "incoming";
    public string Description { get; }
    public event Action<float[], int>? Samples;
    public event Action<string>? Failed;

    public ProcessLoopbackCapture(int pid, string label)
    {
        _pid = pid;
        Description = $"Process loopback: {label} (incl. child processes) [{SampleRate} Hz]";
    }

    public void Start()
    {
        _run = true;
        _thread = new Thread(Run) { IsBackground = true, Name = "process-loopback", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        if (!_started.Wait(5000)) throw new TimeoutException("Process loopback activation timed out.");
        if (_startError != null) throw _startError;
    }

    void Run()
    {
        IAudioClient? client = null; IAudioCaptureClient? cap = null;
        IntPtr pFmt = IntPtr.Zero;
        try
        {
            client = Activate(_pid);
            pFmt = Marshal.AllocHGlobal(18);
            // WAVEFORMATEX
            Marshal.WriteInt16(pFmt, 0, 1); // WAVE_FORMAT_PCM
            Marshal.WriteInt16(pFmt, 2, Channels);
            Marshal.WriteInt32(pFmt, 4, SampleRate);
            Marshal.WriteInt32(pFmt, 8, SampleRate * Channels * Bits / 8);
            Marshal.WriteInt16(pFmt, 12, (short)(Channels * Bits / 8));
            Marshal.WriteInt16(pFmt, 14, Bits);
            Marshal.WriteInt16(pFmt, 16, 0);
            const uint LOOPBACK = 0x00020000, AUTOCONVERTPCM = 0x80000000, SRC_DEFAULT_QUALITY = 0x08000000;
            client.Initialize(0 /*shared*/, LOOPBACK | AUTOCONVERTPCM | SRC_DEFAULT_QUALITY, 2_000_000 /*200ms*/, 0, pFmt, IntPtr.Zero);
            var iid = typeof(IAudioCaptureClient).GUID;
            client.GetService(ref iid, out var svc);
            cap = (IAudioCaptureClient)svc;
            client.Start();
        }
        catch (Exception ex) { _startError = ex; _started.Set(); Cleanup(client, cap, pFmt); return; }
        _started.Set();

        int blockAlign = Channels * Bits / 8;
        var buf = new byte[SampleRate * blockAlign]; // 1s scratch
        try
        {
            while (_run)
            {
                cap.GetNextPacketSize(out int packet);
                while (packet > 0)
                {
                    cap.GetBuffer(out IntPtr data, out int frames, out int flags, out _, out _);
                    int bytes = frames * blockAlign;
                    if (bytes > buf.Length) buf = new byte[bytes];
                    if ((flags & 0x2) != 0) Array.Clear(buf, 0, bytes); // AUDCLNT_BUFFERFLAGS_SILENT
                    else Marshal.Copy(data, buf, 0, bytes);
                    cap.ReleaseBuffer(frames);
                    var f = PcmUtil.BytesToFloat(buf, bytes, Bits, false);
                    Samples?.Invoke(PcmUtil.Downmix(f, Channels), SampleRate);
                    cap.GetNextPacketSize(out packet);
                }
                Thread.Sleep(10);
            }
        }
        catch (Exception ex) { Failed?.Invoke("Process loopback stopped: " + ex.Message); }
        finally
        {
            try { client.Stop(); } catch { }
            Cleanup(client, cap, pFmt);
        }
    }

    static void Cleanup(IAudioClient? client, IAudioCaptureClient? cap, IntPtr pFmt)
    {
        if (cap != null) Marshal.ReleaseComObject(cap);
        if (client != null) Marshal.ReleaseComObject(client);
        if (pFmt != IntPtr.Zero) Marshal.FreeHGlobal(pFmt);
    }

    static IAudioClient Activate(int pid)
    {
        // AUDIOCLIENT_ACTIVATION_PARAMS { ActivationType=PROCESS_LOOPBACK(1), { TargetProcessId, ProcessLoopbackMode=INCLUDE_TREE(0) } }
        IntPtr pParams = Marshal.AllocHGlobal(12);
        IntPtr pVar = Marshal.AllocHGlobal(Marshal.SizeOf<PROPVARIANT_BLOB>());
        try
        {
            Marshal.WriteInt32(pParams, 0, 1);
            Marshal.WriteInt32(pParams, 4, pid);
            Marshal.WriteInt32(pParams, 8, 0);
            var pv = new PROPVARIANT_BLOB { vt = 65 /*VT_BLOB*/, cbSize = 12, pBlobData = pParams };
            Marshal.StructureToPtr(pv, pVar, false);

            var handler = new ActivationHandler();
            var iid = typeof(IAudioClient).GUID;
            ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, pVar, handler, out var op);
            if (!handler.Done.Wait(5000)) throw new TimeoutException("ActivateAudioInterfaceAsync did not complete.");
            op.GetActivateResult(out int hr, out object iface);
            if (hr != 0) Marshal.ThrowExceptionForHR(hr);
            return (IAudioClient)iface;
        }
        finally { Marshal.FreeHGlobal(pParams); Marshal.FreeHGlobal(pVar); }
    }

    public void Stop() { _run = false; _thread?.Join(1000); }
    public void Dispose() => Stop();

    // ---------------- COM interop ----------------
    [StructLayout(LayoutKind.Sequential)]
    struct PROPVARIANT_BLOB { public ushort vt; public ushort r1, r2, r3; public uint cbSize; public IntPtr pBlobData; }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    static extern void ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath, ref Guid riid, IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler, out IActivateAudioInterfaceAsyncOperation activationOperation);

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceCompletionHandler { void ActivateCompleted(IActivateAudioInterfaceAsyncOperation op); }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceAsyncOperation { void GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface); }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAgileObject { }

    [ComVisible(true)]
    sealed class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEventSlim Done = new();
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation op) => Done.Set();
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        void Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out int padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr closest);
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long def, out long min);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr h);
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr data, out int numFrames, out int flags, out long devicePosition, out long qpcPosition);
        void ReleaseBuffer(int numFrames);
        void GetNextPacketSize(out int numFrames);
    }
}
#endif
