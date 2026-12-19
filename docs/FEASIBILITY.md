# Technical feasibility report — OasisBot 2.10.1

## Decision: GO for a pinned .NET 8/x86 Bridge, x64 Manager and isolated User roots

This is an evidence report, not a claim of live Windows validation.

### Verified source identity

- Tag: `2.10.1` (annotated tag dereferenced through GitHub refs API).
- Commit: `333392804c241197e4b6895cb21cb3f1bf747ad5`.
- Commit timestamp: `2026-10-11T07:57:43Z`.
- SDUI submodule pinned by this commit: `a965d1943ba19e66171d82bab507f788f8d13f72`.
- Official portable ZIP: `OasisBot-Portable-2.10.1.zip`, 26,714,268 bytes.
- Verified SHA-256: `80837c76f0146782b18a77ad4d58988df0b408487913c315b314e346df065a84`.
- Upstream license: GNU AGPL-3.0; see `LICENSE` and `docs/OASISBOT-SOURCE-OFFER.txt`.

### Verified framework and process model

| Evidence | Finding |
|---|---|
| `Application/OasisBot/OasisBot.csproj` | `net8.0-windows`, `PlatformTarget=x86`, WinForms, `UseWPF=False`, informational version 2.10.1 |
| Release `OasisBot.runtimeconfig.json` | Microsoft.NETCore.App 8.0.0 and Microsoft.WindowsDesktop.App 8.0.0 |
| PE metadata of release `OasisBot.dll`, `RSBot.Core.dll`, plugins | managed assemblies with PE machine `0x14c` (I386/x86) |
| Release root and `Data/Plugins/RSBot.Core.dll` | identical SHA-256 `f5b8582744ecb7034ad2922854955cc71b2fe1f6124ff864d154f9178179a4b9` |
| `Program.Main` | one WinForms process; separate headless mode exists, but this product uses normal GUI mode |

A separate x64 WPF process can host the Manager and communicate with an x86 bot. Shared contracts target `net8.0` and have no Windows/UI dependencies.

### Verified plugin loading

`Library/RSBot.Core/Plugins/PluginManager.cs`:

- line 19: `InitialDirectory => Path.Combine(Kernel.BasePath, "Data", "Plugins")`;
- line 43: enumerates `*.dll`;
- `Assembly.LoadFrom`, then public non-abstract `IPlugin` implementations;
- `Activator.CreateInstance`; `Initialize()` called by the original application;
- `OnLoadCharacter()` called by `Main.ApplyPlayerConfig` after `OnLoadCharacter`;
- packet handlers/hooks are separately registered;
- load failures are silently caught by the loader, so a silent non-load is possible.

`IPlugin` requires only `InternalName`, `Initialize()` and `OnLoadCharacter()`. The Bridge implements this interface, targets `net8.0-windows` x86, and references the exact release core assembly.

### Verified APIs and integration points

| Capability | Verified symbol / source | Classification |
|---|---|---|
| Character readiness | `RSBot.Core.Game.Ready` (`Game.cs:121`), `Game.Player` (`Game.cs:57`) | public read |
| Character state event | `RSBot.Core.Event.EventManager.SubscribeEvent("OnLoadCharacter", ...)` and `OnExitClient` | public event bus |
| Automation state | `RSBot.Core.Kernel.Bot`, `Bot.Running` (`Bot.cs:21`) | public |
| Start automation | `Bot.Start()` (`Bot.cs:57`) | public; refuses when `Botbase == null` or already running |
| Stop automation | `Bot.Stop()` (`Bot.cs:105`) | public; cancellation + botbase stop |
| Botbase state | `Bot.Botbase`, `Botbase.Name` | public read |
| Graceful process close | `Process.CloseMainWindow()` on the pre-authorized current bot process | OS API, not arbitrary IPC |
| Status | PID + `Process.StartTime`, `Game.Ready`, `Bot.Running` | public + OS |
| Logs | `OnAddLog(string, LogLevel)` event | public event bus |
| General settings | `GlobalConfig.Get/Set/Save`, keys consumed in `Plugins/RSBot.General/Views/Main.cs` and `GeneralManager.cs` | public persistence APIs |
| Skills settings | `PlayerConfig.Get/Set/Save`, keys consumed in `SkillsManager.cs` and `Skills/Views/Main.cs` | public persistence APIs |
| Protection settings | `PlayerConfig.Get/Set/Save`, keys consumed in `Protection/Components/**` | public persistence APIs |
| Profile | `ProfileManager.SelectedProfile`, profile files | public |

No gameplay packets, login automation, captcha automation, credential reads or arbitrary command execution are used.

### Configuration paths and required patch

At the original tag, `Kernel.BasePath` is `AppDomain.CurrentDomain.BaseDirectory`. User files are hardcoded under `<bot>/User`; there is no `OASISBOT_USER_ROOT`. Environment variable support must not be assumed.

The deterministic patch `patches/oasisbot-2.10.1-user-root.patch`:

1. Adds `RSBot.Core.UserPaths.Root`, which uses `OASISBOT_USER_ROOT` when present and otherwise preserves original behavior.
2. Redirects profile list, global/player/general config, account data and exception logs to that root.
3. Leaves `Kernel.BasePath` unchanged so plugins, botbases, languages, scripts and native dependencies still come from the immutable installation.
4. Makes `Config.Save()` use same-directory temporary file + replace/move, preserving a `.bak`.
5. Touches 8 files, adds 49 lines and changes 12 lines. No bot loop or network behavior changes.

The Manager copies the selected distribution into `%LOCALAPPDATA%\OasisManager\BotRuntimes\<fingerprint>` and replaces only the patched assemblies there. The selected bot installation is not overwritten. The original official release remains the compile reference and launch compatibility baseline.

### Window hosting decision

The original UI is WinForms, not WPF (`Program.Main`, `Main : UIWindow`). No source evidence proves that HWND reparenting preserves this application's message loop, DPI, focus and SDUI behavior. **NO-GO for claiming native embedding.** The implemented fallback is explicit Show/Hide using the owned process's `MainWindowHandle`; the full original UI remains available. Native embedding is NOT VERIFIED and is not enabled.

### Security architecture

- 256-bit token per bot session and 128-bit session/pipe identifier.
- Token/session/profile/root supplied through child environment; profile only is on argv.
- Named Pipe `CurrentUserOnly`, byte mode, asynchronous, max one server instance.
- One authenticated client per server session; fixed-time token comparison; 10-second handshake and 30-second request timeouts.
- NDJSON maximum 64 KiB, strict envelope allowlist, bounded 128-event channel with drop-oldest, serialized writes, malformed-frame rejection.
- Reconnects create a new authenticated client session. PID alone is never trusted; handshake verifies PID, UTC start time, profile and session.
- Profile locks use exclusive file handles; crash recovery releases OS locks.
- No TCP/HTTP listener and no arbitrary shell/path command operation.

### Updates and signing

RSA-SHA256 detached manifest verification, package size/hash checks, strict archive extraction, staging and directory-level rollback are implemented and unit-tested. **No trusted signing public key is configured in this build**, so in-app automatic update controls are disabled and no stable update release is published. A release signing key must be provisioned before this feature can pass acceptance.

### Chosen matrix

| Component | TFM | Architecture |
|---|---|---|
| Manager | net8.0-windows, WPF | win-x64 |
| Bridge | net8.0-windows, WinForms reference surface | x86 |
| Protocol | net8.0 | AnyCPU |
| Infrastructure | net8.0 | AnyCPU |
| OasisBot | unchanged net8.0-windows baseline + minimal paths/config patch | x86 |

## Go/no-go by feature

| Feature | Decision |
|---|---|
| Local IPC/status | GO |
| Process vs automation lifecycle | GO |
| Profile isolation | GO with the documented patch |
| Scalar General/Skills/Protection settings | GO for the enumerated catalog only |
| Login/captcha/character selection | Original UI only, by design |
| Original UI embedding | NO-GO; safe Show/Hide fallback |
| Live gameplay verification | NOT VERIFIED; requires Windows + game |
| Signed automatic updates | NO-GO until signing trust is provisioned |
| Windows integration tests | GO on Windows CI; NOT VERIFIED in this Linux sandbox |
