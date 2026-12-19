# OasisManager

Local-first WPF Manager and authenticated Named Pipe Bridge for **OasisBot Portable 2.10.1**, pinned to commit `333392804c241197e4b6895cb21cb3f1bf747ad5`.

> Status: Windows CI builds the pinned OasisBot app, patched General plugin, Bridge and WPF Manager successfully; 14 cross-platform tests and Windows Named Pipe tests pass. Actual plugin loading, multi-process profile isolation and live gameplay are **not verified** until the Windows integration checklist is run. Read `docs/VERIFICATION.md` before using this build.

## What is included

- One x64 WPF Manager, one x86 Bridge plugin and one bot process per profile.
- NDJSON protocol v1 with token authentication, bounded frames/events, correlation IDs and structured errors.
- Separate launch, connect, start automation, stop automation, shutdown and emergency termination concepts.
- Exclusive profile locking, PID + start-time identity checking, per-profile `User` roots.
- Dashboard, General, Skills, Protection, Original Bot, Logs, Coverage and Settings pages.
- Dark/light preference, persistent local settings, rotating/redacted logs.
- Strict RSA-SHA256 manifest/package verification primitives and archive validation.
- Deterministic patch that redirects only OasisBot user data to `OASISBOT_USER_ROOT`.
- 14 runnable cross-platform tests plus Windows-only pipe handshake tests.

## Prerequisites

- Windows 10/11 x64.
- [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0).
- OasisBot Portable **2.10.1** (not another version).
- A legal Silkroad client folder containing `media.pk2` and `data.pk2`.
- The Lite package must include the patched `BotPatch` assemblies built by Windows CI.

No runtime is bundled in Lite. OasisBot and game files are not redistributed in the Lite archive.

## If the EXE does not open

Lite requires the .NET 8 Desktop Runtime. Use **`OasisManager-Full-Portable-0.1.0.zip`** instead: it includes the complete Windows x64 .NET Desktop runtime and needs no .NET installation. Extract the entire ZIP to a short path such as `C:\OasisManager`, then run **`Start-OasisManager.bat`** first. The launcher waits for the application and displays its exit code. The packaged full build includes `coreclr.dll`, `hostfxr.dll`, `hostpolicy.dll`, WPF/WinForms assemblies and `includedFrameworks` in its runtimeconfig. It was packaged but not executed in the Linux build sandbox.

If Windows Defender SmartScreen appears, verify the download source; Properties → Unblock is only appropriate for a file you trust. Do not disable antivirus. If the EXE was quarantined, check your antivirus protection history. Running directly from inside a ZIP or from a network/OneDrive-synchronized folder can also prevent startup; extract locally first.

## Install and run

1. Download and extract `OasisManager-Lite-0.1.0.zip` into a writable folder.
2. Run `OasisManager.App.exe`.
3. Open **Settings** and select the extracted OasisBot 2.10.1 folder.
4. Select the Silkroad folder and save.
5. Add/select a profile, then click **Launch process**.
6. The Manager stages an isolated bot runtime and authenticates the Bridge.
7. In **Original Bot**, select your game client if requested and log in manually.
8. Select a botbase in Original Bot. Wait until character state is loaded.
9. Return to the Manager and click **Start automation**.
10. **Stop automation** leaves the process alive; **Shutdown process** closes it gracefully.

The selected OasisBot installation is never overwritten. Existing profile data is never deleted. Removing a profile only hides it from the list and retains its data.

## Build

Windows is authoritative. The workflow downloads the official release, checks its pinned SHA-256, clones the exact source commit, applies the patch, builds OasisBot, runs tests (including Windows Pipe tests), builds the Bridge/Manager and packages Lite.

```powershell
git clone https://github.com/bnmyasser54-boop/DRS-Bot.git
cd DRS-Bot
dotnet build src/OasisManager.App/OasisManager.App.csproj -c Release
dotnet run --project tests/OasisManager.Tests/OasisManager.Tests.csproj -c Release
```

The checked-in `patches/` file applies to the exact upstream tag. See `docs/FEASIBILITY.md` for symbols and compatibility evidence.

## Honest limitations

- Original Bot uses safe Show/Hide, not HWND reparenting.
- Only the settings enumerated in `SettingCatalog` are exposed. Credential, captcha, login and complex skill-list controls are intentionally excluded.
- Automatic update installation is disabled until a trusted signing public key is embedded by a protected release workflow.
- No claim of full feature parity or live gameplay correctness is made.
- Upstream warnings remain in the OasisBot build; this project does not modify unrelated code to silence them.

## Security notes

Never commit a GitHub token or signing key. Tokens are only passed through the child process environment and are never logged. Bridge IPC is local-only. Update signatures must be verified against a trusted embedded key, never a key downloaded alongside the update. Revoke any token exposed in chat.

## License and upstream source

OasisManager source is provided under AGPL-3.0; see `LICENSE`. OasisBot is AGPL-3.0. The corresponding upstream source is available at:

https://github.com/Silkroad-Developer-Community/OasisBot/tree/333392804c241197e4b6895cb21cb3f1bf747ad5

See `docs/OASISBOT-SOURCE-OFFER.txt` when distributing patched binaries.
