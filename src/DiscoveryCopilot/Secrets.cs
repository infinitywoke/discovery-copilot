using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscoveryCopilot;

/// <summary>
/// API key access. The key is read ONLY on the server side from (1) the OPENAI_API_KEY environment variable
/// (process, then user, then machine scope on Windows) or (2) Windows Credential Manager (generic credential
/// "DiscoveryCopilot/OPENAI_API_KEY", written by the `store-key` command). It is never sent to the browser,
/// never logged, and never written to disk by this app.
/// </summary>
public static class Secrets
{
    public const string CredentialTarget = "DiscoveryCopilot/OPENAI_API_KEY";
    static readonly Regex KeyPattern = new(@"sk-[A-Za-z0-9_\-]{8,}", RegexOptions.Compiled);

    public static string Scrub(string s) => string.IsNullOrEmpty(s) ? s : KeyPattern.Replace(s, "sk-***redacted***");

    public static (string? key, string source) GetApiKey()
    {
        var k = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (!string.IsNullOrWhiteSpace(k)) return (k.Trim(), "env:process");
        if (OperatingSystem.IsWindows())
        {
            k = Environment.GetEnvironmentVariable("OPENAI_API_KEY", EnvironmentVariableTarget.User);
            if (!string.IsNullOrWhiteSpace(k)) return (k.Trim(), "env:user");
            k = Environment.GetEnvironmentVariable("OPENAI_API_KEY", EnvironmentVariableTarget.Machine);
            if (!string.IsNullOrWhiteSpace(k)) return (k.Trim(), "env:machine");
            k = CredRead(CredentialTarget);
            if (!string.IsNullOrWhiteSpace(k)) return (k.Trim(), "windows-credential-manager");
        }
        return (null, "none");
    }

    /// <summary>Prompts for the key with hidden input and stores it in Windows Credential Manager.</summary>
    public static int StoreKeyInteractive()
    {
        if (!OperatingSystem.IsWindows()) { Console.WriteLine("store-key is only supported on Windows. Use the OPENAI_API_KEY environment variable."); return 2; }
        Console.Write("Paste your OpenAI API key (input hidden), then press Enter: ");
        var sb = new StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(intercept: true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; continue; }
            sb.Append(k.KeyChar);
        }
        Console.WriteLine();
        var key = sb.ToString().Trim();
        if (key.Length < 20) { Console.WriteLine("That does not look like an API key; nothing stored."); return 2; }
        if (!CredWrite(CredentialTarget, key)) { Console.WriteLine("Failed to write to Windows Credential Manager."); return 1; }
        Console.WriteLine($"Stored in Windows Credential Manager as '{CredentialTarget}' (length {key.Length}). Run `config-test` to verify.");
        return 0;
    }

    // ---- Windows Credential Manager interop (generic credentials) ----
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct CREDENTIAL
    {
        public uint Flags; public uint Type; public string TargetName; public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize; public IntPtr CredentialBlob; public uint Persist;
        public uint AttributeCount; public IntPtr Attributes; public string? TargetAlias; public string? UserName;
    }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CredReadW")]
    static extern bool CredReadNative(string target, uint type, uint flags, out IntPtr cred);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CredWriteW")]
    static extern bool CredWriteNative(ref CREDENTIAL cred, uint flags);
    [DllImport("advapi32.dll")] static extern void CredFree(IntPtr cred);

    static string? CredRead(string target)
    {
        try
        {
            if (!CredReadNative(target, 1 /*GENERIC*/, 0, out var p)) return null;
            try
            {
                var c = Marshal.PtrToStructure<CREDENTIAL>(p);
                if (c.CredentialBlob == IntPtr.Zero || c.CredentialBlobSize == 0) return null;
                return Marshal.PtrToStringUni(c.CredentialBlob, (int)c.CredentialBlobSize / 2);
            }
            finally { CredFree(p); }
        }
        catch { return null; }
    }

    static bool CredWrite(string target, string secret)
    {
        var bytes = Encoding.Unicode.GetBytes(secret);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var c = new CREDENTIAL { Type = 1, TargetName = target, CredentialBlob = blob, CredentialBlobSize = (uint)bytes.Length, Persist = 2 /*LOCAL_MACHINE*/, UserName = "openai" };
            return CredWriteNative(ref c, 0);
        }
        finally { Marshal.FreeHGlobal(blob); }
    }
}
