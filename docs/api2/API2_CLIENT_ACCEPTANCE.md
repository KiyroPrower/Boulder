# API 2.0 — Acceptance with the real Terraria client

**Status: NOT RUN.** Every result below is empty on purpose. Only a person using the graphical client may fill it in. The automated suites use a scripted TCP client and prove nothing about what the game displays or predicts.

## Requirements

- Terraria client with protocol 329 (1.4.6.1; the Steam 1.4.6.2 build uses the same protocol number).
- Two clients are needed only for the PvP and relay steps (marked **2P**).
- A character you can lose. Use a **Classic** character (the test world is not Journey).

## Setup

```powershell
powershell -ExecutionPolicy Bypass -File scripts/start-acceptance-server.ps1
```

Join `127.0.0.1`, port `17777`. The script prints the folder where `acceptance-*.jsonl` is written. The server is disposable: it does not use your installed server or your worlds.

In-game commands (from the recorder plugin):

| Command | Effect |
| :--- | :--- |
| `/accept step <name>` | Marks a new step; clears counters and overrides |
| `/accept counts` | Shows and logs how often each event fired in this step |
| `/accept cancel <Event>` | Cancels that event until the next step |
| `/accept set <Event> <Property> <value>` | Overrides a value |
| `/accept reset` | Clears overrides |
| `/accept report` | Writes a Markdown summary table of all recorded steps, event counts, and applied overrides |

For each step: run `/accept step <n>`, do the actions, run `/accept counts`, then repeat the action with the override. Record **PASS** only if every pass criterion holds. If something differs, record **FAIL** with what you saw; do not adjust the criterion.

## Checklist

| # | Operation and actions | Events that must be recorded | Override to try | Pass criteria | Result |
| :-- | :--- | :--- | :--- | :--- | :--- |
| 1 | **Connect** (start the step from a second session, or read the `startup` entries) | `ConnectionEstablishedEvent`, `ProtocolValidationEvent`, `PlayerConnectingEvent`, `PlayerJoiningEvent` | — | Client reaches the loading screen without error | |
| 2 | **Enter world** | `PlayerSpawnEvent`, `PlayerJoinedEvent`, `PlayerConnectedEvent`, `PlayerInitializedEvent` | — | You spawn in the world; MOTD appears | |
| 3 | **Movement**: walk, jump, fall | `PlayerMoveEvent` | `cancel PlayerMove`, walk, `reset` | While cancelled the server pulls you back; after reset movement is normal and not stuck | |
| 4 | **Chat**: send `hello` | `PlayerChatEvent` | `set PlayerChat Message changed` / `cancel PlayerChat` | Chat shows `changed` / shows nothing | |
| 5 | **Commands**: send `/help` | `PlayerCommandEvent` | `cancel PlayerCommand` | No help output while cancelled (note: `/accept` itself is also cancelled; use `/accept` before enabling, and leave the step by reconnecting) | |
| 6 | **Inventory**: move, split, and swap stacks | `PlayerInventoryUpdateEvent`, `PlayerInventoryChangeEvent` | `cancel PlayerInventoryUpdate` | Expected client limitation: your inventory keeps the change; relog and note what persisted | |
| 7 | **Equipment**: equip and remove armor | `PlayerEquipmentChangeEvent` | — | One event per slot change | |
| 8 | **Item use**: swing a tool, drink a potion | `PlayerItemUseEvent`, `ItemUseEvent`, `ItemConsumeEvent` | `cancel PlayerItemUse` | Note whether others (2P) still see the swing; the local animation is expected to continue | |
| 9 | **Drop and pick up** a stack | `PlayerItemDropEvent`, `ItemDropEvent`, `ItemCreateEvent`, `PlayerItemPickupEvent`, `ItemPickupEvent` | `cancel PlayerItemDrop`; `set ItemDrop Stack 1` | Cancelled drop: the full stack returns to you, none lost, none duplicated. Stack override: only 1 appears on the ground; check for lost or duplicated items | |
| 10 | **Building**: blocks, walls, a work bench, water bucket | `WorldTilePlaceEvent`, `WorldWallUpdateEvent`, `WorldLiquidUpdateEvent`, `WorldTileUpdateEvent`, `TileEditEvent` | `cancel WorldTilePlace`; `set WorldTilePlace TileType 1` | Cancel: the block disappears on your screen. Override: stone appears. Count lost items | |
| 11 | **Mining**: blocks and walls | `WorldTileBreakEvent`, `WorldWallUpdateEvent` | `cancel WorldTileBreak` | The block reappears and drops nothing | |
| 12 | **Interactions**: door, switch, sign read and edit | `PlayerInteractionEvent` | `cancel PlayerInteraction` | Door and sign do not change for others; note what your client shows | |
| 13 | **Chests**: open, move items, close | `WorldChestOpenEvent`, `WorldChestCloseEvent` | `cancel WorldChestOpen` | Chest does not open | |
| 14 | **NPCs**: talk to the Guide, catch and release a critter | `NpcInteractionEvent` | `cancel NpcInteraction` | Note whether the dialogue window still opens locally | |
| 15 | **NPC spawning**: wait at night | `NpcSpawnAttemptEvent`, `NpcSpawnEvent`, `NpcAiUpdateEvent`, `NpcTargetChangeEvent` | `cancel NpcSpawnAttempt` | No new enemies appear | |
| 16 | **Combat with NPCs**: melee and ranged | `NpcHurtEvent`, `NpcDeathEvent`, `NpcLootEvent`, `NpcDropEvent` | `set NpcHurt Damage 1` | Enemies stay alive; note how far the client's damage numbers differ from the real health. No invisible or immortal ghost enemy | |
| 17 | **Projectiles**: bow, thrown weapon | `ProjectileSpawnEvent`, `ProjectileKillEvent`, `ProjectileDamageEvent` | `cancel ProjectileSpawn` | Projectile disappears, deals no damage | |
| 18 | **PvP (2P)**: enable PvP, hit each other | `PlayerPvpToggleEvent`, `PlayerHurtEvent` | `set PlayerHurt Damage 1` | The victim loses 1 life (server-enforced) | |
| 19 | **Damage from an enemy** | `PlayerHurtEvent` | `cancel PlayerHurt` | Expected client limitation: you still lose life locally. Confirm that this is what happens | |
| 20 | **Team (2P)** | `PlayerTeamChangeEvent` | `cancel PlayerTeamChange` | Team does not change for the other player | |
| 21 | **Death** | `PlayerDeathEvent` | — | One event per death | |
| 22 | **Respawn** | `PlayerSpawnEvent`, `PlayerRespawnEvent` | — | You respawn normally | |
| 23 | **Teleport**: magic mirror or recall potion | `PlayerSpawnEvent` (recall), `PlayerTeleportEvent` for pylons or rods | — | Events match the action; you arrive correctly | |
| 24 | **Disconnect** | `PlayerDisconnectingEvent`, `PlayerDisconnectedEvent`, `PlayerLeftEvent`, `ConnectionClosedEvent` | — | The server logs one leave | |
| 25 | **Reconnect** | steps 1–2 again | — | Joins cleanly with world changes preserved | |
| 26 | **Save**: type `save` in the server console | `WorldSavingEvent`, `WorldSavedEvent` | — | Save completes | |
| 27 | **Restart**: type `exit`, start again with `-Keep`, rejoin | `ServerStoppingEvent`, `ServerStoppedEvent` in the first log | — | World changes from steps 10–11 are still there | |

## Approval

The acceptance passes only when every row is PASS, or is a FAIL that is recorded as a known limitation in `API2_RELEASE_READINESS.md` after review. Attach the `acceptance-*.jsonl` file and the server console output.

| Field | Value |
| :--- | :--- |
| Tester | |
| Date | |
| Client version | |
| Commit tested | |
| Overall result | NOT RUN |
