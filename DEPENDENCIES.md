# Dependencies

Runtime: .NET 8 (SDK 8.0.x to build). Verified build on SDK 8.0.428 (Linux) on 14 Dec 2026; the laptop builds with its own .NET 8 SDK.

| Package | Version | License (from package metadata) | Used for |
|---|---|---|---|
| NAudio | 2.2.1 | MIT (license file, © Mark Heath) | Audio capture/playback umbrella |
| NAudio.Core, NAudio.Wasapi, NAudio.WinMM, NAudio.Midi, NAudio.Asio | 2.2.1 | MIT | WASAPI capture, loopback (transitive) |
| NAudio.WinForms | 2.2.1 | MIT | transitive on the Windows target |
| QRCoder | 1.9.0 | MIT | Console QR code for the phone link |
| System.Drawing.Common | 6.0.0 | MIT | transitive (QRCoder) |
| Microsoft.Win32.SystemEvents | 6.0.0 | MIT | transitive |
| Microsoft.Win32.Registry, System.Security.AccessControl, System.Security.Principal.Windows | 4.7.0 | MIT | transitive (NAudio) |
| Microsoft.NETCore.Platforms | 3.1.0 | MIT | transitive |

Inventory command: `dotnet list src/DiscoveryCopilot package --include-transitive`. Licenses read from the `.nuspec` files in the local NuGet cache.

External services (not dependencies in the license sense): OpenAI realtime transcription and Responses API, used under the owner's OpenAI account and terms. Model names in `appsettings.json` are as configured on 27 Nov 2026.

Test tooling: bash, curl, python3 (shell tests); PowerShell (paid Windows scripts); headless Chromium (screenshots, optional).

All third-party licenses are permissive and compatible with any license the owner may choose; MIT requires keeping their copyright notices when redistributing binaries.
