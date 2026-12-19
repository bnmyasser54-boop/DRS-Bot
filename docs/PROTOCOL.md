# NDJSON protocol v1

Transport: local Windows Named Pipe, one authenticated client per Bridge session. Frames are UTF-8 JSON terminated by exactly one LF. CR is rejected. Maximum frame: 65,536 bytes. Maximum queued events: 128 (drop-oldest). Each connection is authenticated once. The Bridge compares a 64-hex-character token in fixed time and validates the pipe session, profile, protocol version, PID and UTC process start time in the Manager client.

## Envelope

```json
{
  "kind": "Request",
  "protocolVersion": 1,
  "operation": "system.status",
  "correlationId": "a1b2c3",
  "payload": {}
}
```

Kinds: `Handshake`, `HandshakeResult`, `Request`, `Response`, `Event`.

The handshake carries `protocolVersion`, `token`, `sessionId` and `profile`. The response carries `success`, `processId`, `processStartUtc`, `sessionId`, `profile` and `capabilities`. Invalid tokens, versions, profiles or sessions are rejected without exposing expected values.

Requests and responses carry a correlation ID (1–64 ASCII letters/digits/`-`/`_`). A duplicate correlation ID is a separate frame; it is not deduplicated. Clients must use unique IDs per outstanding request. Responses may arrive in any order.

## Operations

| Operation | Payload | Response |
|---|---|---|
| `system.status` | omitted/empty | `BridgeStatus` |
| `system.startAutomation` | empty | `{started, message}`; fails unless character loaded and botbase selected |
| `system.stopAutomation` | empty | `{stopped}` |
| `system.shutdownProcess` | empty | `{graceful}`; only current pre-authorized process may close its own main window |
| `general.read` | empty | `SettingValue[]` |
| `general.update` | object of allowed key/value pairs | `{status, applied[], rejected[]}` |
| `skills.read` | empty | `SettingValue[]`; requires character loaded |
| `skills.update` | object of allowed key/value pairs | `{status, applied[], rejected[]}` |
| `protection.read` | empty | `SettingValue[]`; requires character loaded |
| `protection.update` | object of allowed key/value pairs | `{status, applied[], rejected[]}` |
| `coverage.read` | empty | `CoverageItem[]` |
| `logs.read` | `{count?:1..500}` | live-log note; events push new entries |

`SettingValue`: `{key, type, value, writable, status}`. Types are `boolean`, `integer`, `number` or `string`. Read-only values direct the user to Original Bot. Unknown keys, unsupported types and out-of-range values are rejected. Mixed writes save the accepted set and report rejected keys; no success is reported for rejected values.

## Errors

`Unauthorized`, `ProtocolMismatch`, `InvalidMessage`, `UnsupportedOperation`, `InvalidPayload`, `NotConnected`, `CharacterNotLoaded`, `IncompatibleState`, `ProfileMismatch`, `Timeout`, `Busy`, `InternalError`.

Errors return safe messages only. Tokens, credentials and raw stack traces are never sent.

## Events

- `status.changed`: `BridgeStatus`
- `character.loaded`: `{character}`
- `character.unloaded`: `{}`
- `automation.started` / `automation.stopped`: `BridgeStatus`
- `process.shutdownRequested`: `{graceful}`
- `connection.disconnected`: `{atUtc}`
- `log.appended`: `{atUtc,severity,source,message}`

Events are best-effort and bounded; a slow client can lose old events but cannot grow memory without bound. Status is resent after handshake, so clients can recover.

## Security behavior

No operation accepts a path, command line, script, shell command or assembly name. `OASISBOT_BRIDGE_TOKEN`, session, profile and user root are environment-only inputs. Token lifetime is one bot process session; reconnect requires a fresh client handshake with the same still-valid session secret. There is no LAN/network listener.
