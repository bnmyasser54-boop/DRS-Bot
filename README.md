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

The default Manager targets **.NET Framework 4.8**, which is included with supported Windows 10/11 installations; it does not bundle .NET Core/.NET Desktop runtimes. The Lite archive is about 3 MB compressed. Extract the entire ZIP locally, then run **`Start-OasisManager.bat`** first. The launcher waits for the application and displays its exit code. If it still closes immediately, send that exit code and the sanitized `%LOCALAPPDATA%\OasisManager\manager-crash.log` (if created).

If Windows Defender SmartScreen appears, verify the download source; Properties → Unblock is only appropriate for a file you trust. Do not disable antivirus. If the EXE was quarantined, check your antivirus protection history. Running directly from inside a ZIP or from a network/OneDrive-synchronized folder can also prevent startup; extract locally first. OasisBot itself still requires its official .NET 8 runtime files, which are supplied by the OasisBot distribution rather than duplicated in the Manager.

## Security notes

Never commit a GitHub token or signing key. Tokens are only passed through the child process environment and are never logged. Bridge IPC is local-only. Update signatures must be verified against a trusted embedded key, never a key downloaded alongside the update. Revoke any token exposed in chat.

## License and upstream source

OasisManager source is provided under AGPL-3.0; see `LICENSE`. OasisBot is AGPL-3.0. The corresponding upstream source is available at:

https://github.com/Silkroad-Developer-Community/OasisBot/tree/333392804c241197e4b6895cb21cb3f1bf747ad5

See `docs/OASISBOT-SOURCE-OFFER.txt` when distributing patched binaries.
