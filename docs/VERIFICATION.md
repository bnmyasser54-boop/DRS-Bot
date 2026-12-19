# Verification report

## Environment actually used

- Linux x64 sandbox (no Windows desktop, no Silkroad client, no live game session).
- .NET SDK 8.0.428, invariant globalization mode.
- NuGet packages restored and Windows-targeted projects cross-compiled with `EnableWindowsTargeting=true`.
- Exact upstream commit and release downloaded from public GitHub; no runtime OasisBot process was launched.

## Build evidence

| Item | Result |
|---|---|
| Protocol + Infrastructure | PASS — compiled, 0 errors |
| Bridge `net8.0-windows` x86 against exact release `RSBot.Core.dll` | PASS — 0 errors, 0 warnings |
| WPF Manager `net8.0-windows` win-x64 | PASS — 0 errors, 0 warnings |
| Patched upstream `RSBot.Core` Release | PASS — 0 errors; 131 pre-existing upstream warnings |
| Patched upstream `RSBot.General` Release | PASS — 0 errors; 132 pre-existing upstream warnings |
| Full patched OasisBot application + General on Windows | PASS — authoritative Windows CI run [50448195237](https://github.com/bnmyasser54-boop/DRS-Bot/actions/runs/50448195237), 0 errors (upstream warnings remain) |
| Windows Named Pipe handshake tests | PASS — executed by Windows CI (valid/invalid token, protocol mismatch, wrong profile) |
| Windows Lite packaging | PASS — CI produced and inspected `OasisManager-Lite-0.1.0.zip` |

A successful compile proves syntax/reference compatibility only. It does **not** prove plugin loading, ACL behavior, persistence inside a running bot, UI embedding, profile isolation under multiple processes, or gameplay behavior.

## Executed tests

Linux run:

```text
PASS NDJSON partial reads
PASS NDJSON rejects malformed and oversized frames
PASS Handshake token constant-time validation
PASS Protocol version mismatch is rejected
PASS Unsupported operation rejected
PASS Duplicate correlation IDs are independent frames
PASS Profile traversal and reserved names rejected
PASS Profile lock exclusivity and stale recovery
PASS Settings catalog range and type validation
PASS Atomic configuration writes and backup
PASS SHA-256 package verification and tamper rejection
PASS Manifest invalid signature rejected
PASS Archive traversal, unexpected files and reparse tricks rejected
PASS Secret redaction
RESULT: 14/14 passed
```

`tests/OasisManager.Tests/WindowsIpcTests.cs` was compiled and **executed successfully on Windows CI**. It tests successful handshake plus wrong token, protocol version and profile over a real `NamedPipeServerStream` with `CurrentUserOnly`. It uses a strict test server, not the live OasisBot Bridge.

Authoritative Windows CI run: https://github.com/bnmyasser54-boop/DRS-Bot/actions/runs/50448195237 — all steps succeeded, including upstream managed app/plugin build, tests, Bridge/Manager build and package inspection.

Downloaded CI Lite SHA-256: `a34c172f4788db5673e1d4d4872f1ccab61e33fb6306c291479b8677da200473`. Archive inspection confirmed the entry EXE, runtimeconfig, Bridge and patched Core/General at their intended paths. This is not proof of live plugin loading or gameplay.

## Acceptance matrix

| # | Criterion | Status | Evidence / remaining test |
|---:|---|---|---|
| 1 | Identify/launch correct executable | NOT VERIFIED | File version + PE machine + required file checks implemented; run on Windows with portable 2.10.1 |
| 2 | Bridge compatible runtime | PASS (compile-level) | net8.0-windows x86; exact target core; runtimeconfig confirms .NET 8 WindowsDesktop |
| 3 | Bridge loads in real OasisBot | NOT VERIFIED | Run Windows integration checklist; inspect status event and bridge log |
| 4 | Valid token authenticates | NOT VERIFIED | Logic implemented; Windows pipe test must run |
| 5 | Invalid/missing token rejected | NOT VERIFIED | Logic implemented; Windows negative tests must run |
| 6 | Pipe current-user ACL | NOT VERIFIED | `PipeOptions.CurrentUserOnly` used; inspect ACL and test second user |
| 7 | Protocol mismatch safely handled | PASS (unit-level) | version test; real pipe Windows test pending |
| 8 | Multiple profiles isolated | NOT VERIFIED | Separate roots/locks implemented; launch two profiles on Windows and inspect files |
| 9 | Duplicate launch prevented | PASS (lock-level) | Exclusive lock test passed; live duplicate UI test pending |
| 10 | No wrong-profile routing | NOT VERIFIED | Session/profile/PID/start-time handshake implemented; Windows integration pending |
| 11 | Process/automation separate | PASS (code/unit-level) | Separate models/buttons; UI runtime test pending |
| 12 | No automation before character | NOT VERIFIED | Bridge checks `Game.Ready` + `Game.Player`; live test pending |
| 13 | Settings persist through verified APIs | NOT VERIFIED | Source-traced GlobalConfig/PlayerConfig calls; live read/write/restart test pending |
| 14 | Unsupported settings honest | PASS | Read-only catalog + coverage matrix + Original UI fallback |
| 15 | Original UI embedding or fallback | NOT VERIFIED | Show/Hide fallback implemented; native reparenting intentionally disabled; test Show/Hide on Windows |
| 16 | Manager shutdown behavior | NOT VERIFIED | Explicit KeepBotsOnExit setting, default keep; test both modes |
| 17 | Signature + hash before update | PASS (primitive tests) | RSA tamper and SHA tamper tests passed; trusted key absent, end-to-end disabled |
| 18 | Unsafe archive entries rejected | PASS | Traversal/unexpected-file tests passed; symlink/reparse Windows test pending |
| 19 | Failed update preserves version | NOT VERIFIED | Rollback code implemented; no signed package/restart test |
| 20 | Lite/incremental intended contents | PASS (Windows Lite) | CI archive inspected; required assemblies and paths present, no traversal entries. Local incremental archive inspected; signed incremental release still pending |
| 21 | CI fails on tests/package errors | PASS | Workflow correctly failed on earlier defects, then all gates passed on run 50448195237 |
| 22 | English/Arabic docs accurate | PASS | README + Arabic quick-start describe prerequisites and limitations |
| 23 | Coverage reflects reality | PASS | Runtime coverage payload and docs distinguish implementation/verification |

## Exact Windows integration checklist still required

1. Install .NET 8 Desktop Runtime x64; extract Lite.
2. Select official Portable 2.10.1 and a valid Silkroad folder.
3. Launch one profile; verify original UI appears, `bridge.log` has no disable reason, and Manager reports authenticated status.
4. Confirm bot writes only under `%LOCALAPPDATA%\OasisManager\Profiles\<profile>\User`; compare selected installation before/after.
5. Test start automation before character (must fail), after character without botbase (must fail), and after selecting botbase (must succeed).
6. Change one General and one Protection scalar; verify readback, file backup and persistence after process restart.
7. Launch two profiles simultaneously; test separate status, file roots and no cross-profile commands.
8. Attempt duplicate launch; test Manager crash/reopen lock recovery.
9. Test Show/Hide Original Bot, minimize/restore, focus, resize, DPI 100/150/200%, and process exit while visible.
10. Test both Manager-close policies.
11. Run `dotnet run --project tests/OasisManager.Tests` on Windows; verify the pipe handshake tests execute.
12. Inspect pipe DACL with a second Windows user.
13. Provision a protected release signing key, publish to a test release and test tamper, restart failure and rollback.
14. Inspect CI-produced Lite and incremental ZIP contents before any stable release.

Until these are executed, the package must not be described as production-verified.
