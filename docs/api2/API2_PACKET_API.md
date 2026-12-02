# API 2.0 — Packet API

Verified on the real engine by the `events` suite, section `packet-api` (`results/events-native-*.json`, subject `PacketApi`): all checks pass on both targets, native mode.

## Pipeline order (inbound)

Measured on live traffic: `IPacketMiddleware` > `PacketReceivedEvent` > `IPacketService` typed handler/filter > semantic event (for example `PlayerHealEvent`). Outbound: middleware > `PacketSendingEvent` > typed handler/filter > `PacketSentEvent`.

## What is typed

| Struct | Packet | Read | Modify | Verified on live packets |
| :--- | :--- | :---: | :---: | :--- |
| `TileEditPacket` | 17 | yes | yes | modified tile type reaches the world |
| `PlaceObjectPacket` | 79 | yes | yes | modified position moves the object |
| `LiquidSetPacket` | 48 | yes | yes | modified amount reaches the world |
| `PlayerSlotPacket` | 5 | yes | yes | modified stack reaches the server inventory |
| `PlayerHealPacket` | 35 | yes | yes | other client receives the modified value |
| `PvpTogglePacket` | 30 | yes | yes | state follows the modification |
| `PlayerTeamPacket` | 45 | yes | yes | team follows the modification |
| `PlayerAddBuffPacket` | 55 | yes | yes | victim receives the modified duration |
| `TilePointPacket` | 31, 46, 59 | yes | yes | sign-read redirect observed |
| `ConnectRequestPacket` | 1 | yes | no (variable length) | version string read on a real handshake |

Everything else uses `RegisterFilter` (raw span) or `SpanPacketReader`/`SpanPacketWriter`.

## Behaviours verified

- Inbound: receive, modify, cancel (nothing relayed), filter.
- Outbound: a typed handler changing a heal means the other client receives the new value; an outbound filter drops the packet for that client.
- Execution order of every stage (above).
- Truncated payloads for 20 packet ids sent by a client: no typed handler was invoked, the server stayed up and kept answering commands.

## Rules

- Inbound modifications keep the packet length (patched in place). A `PacketReceivedEvent.ModifiedPayload` of a different length is refused with a warning. Outbound `PacketSendingEvent.ModifiedPayload` may change length.
- An outbound modification cancels the original send and sends a private copy (OTAPI transmits its own parameters, so assigning to the hook arguments has no effect). Other `SendBytes` subscribers see the cancel.
- A typed packet is decoded only when the payload is long enough; otherwise the handler is skipped and vanilla's own validation runs.

## Not promised

- Universal interception: only packets that reach `GetData`/`SendBytes` are seen, and under the TShock bridge packets TShock cancels never arrive.
- Other packet structs: candidates that are stable across 1.4.5.8 and 1.4.6.1 (layouts compared) are 12, 13, 27, 29, 40, 61, 65, 70, 71, 117, 118. They are decoded internally by the event translator but not exposed as `IPacketService` structs yet. Packet 41 differs between versions (an extra field in 1.4.6.1) and must not be typed.
- A client's reaction to a modified or resent packet.
