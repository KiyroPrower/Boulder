# API 2.0 — TShock bridge compatibility

The bridge runs only on Terraria 1.4.5.8. Boulder Native does not load TShock or TSAPI and was validated separately (see `API2_EVENT_COMPATIBILITY.md`).

Method: the lab ran on a copy of the binaries of an existing bridge installation (databases, accounts and configuration were not copied), in three setups: **TSAPI alone**, **TSAPI + TShock**, and **TSAPI + TShock + the installed plugins**. Results: `results/events-bridge-tshock-1.4.5.8.json`, `results/events-bridge-all-1.4.5.8.json`, `results/trace-*.json`. Reproduce:

```powershell
powershell -File scripts/run-api2-lab.ps1 -Suite trace  -Target 1.4.5.8 -Mode bridge -BridgeSource <install> -BridgePlugins none
powershell -File scripts/run-api2-lab.ps1 -Suite events -Target 1.4.5.8 -Mode bridge -BridgeSource <install> -BridgePlugins tshock
```

## Root cause

`OTAPI Hooks.MessageBuffer.GetData` runs, in order: Boulder's early command hook, **TSAPI**, Boulder's main handler. Observed with a probe subscribed before and after the chain:

| Setup | Packets 12, 17 (break), 30, 45, 65, 82 |
| :--- | :--- |
| TSAPI alone | all reach Boulder |
| TSAPI + TShock | **some are cancelled by TShock before Boulder sees them** |

So the cause is **events consumed** by TShock. It is not an unregistered hook, an initialization-order problem, or a method replaced by the bridge. When TShock rejects a packet the operation does not happen in the game either, so a Boulder event not firing is consistent.

Part of it is TShock's anti-cheat judging a scripted client. With a realistic state the same packets pass: PvP toggle and team change pass after a 6 s pause (TShock rate-limits them); tile break passes when a pickaxe is held (it is rejected with dirt held); a creature release without the item gets the client kicked.

## Compatibility matrix

| Event group | Bridge | Why |
| :--- | :--- | :--- |
| NPC spawn attempt, spawn, AI, target, hurt, death, loot, drop, despawn | **OK** | Engine methods, independent of packets (NPC spawn works) |
| Projectile spawn (server), update, kill, collision, damage | **OK** | Engine methods |
| Item create, transform | **OK** | Engine methods |
| World: loading, loaded, saving, saved, generation, time, weather, events, invasion, hardmode, meteor | **OK** | Engine methods or polling |
| Server lifecycle, connection, protocol validation, packet received/sending/sent/rejected | **OK** | |
| Tile place/break/wall/liquid, chests, interactions, inventory, equipment, item use/drop/pickup, heal | **OK when TShock accepts the packet** | Consumed otherwise |
| `PlayerSpawnEvent`, `PlayerRespawnEvent` | **BRIDGE_UNSUPPORTED** | TShock consumes packet 12 |
| `PlayerDeathEvent` | **BRIDGE_UNSUPPORTED** | TShock consumes packet 118 |
| `PlayerChatEvent`, `PlayerCommandEvent` | **BRIDGE_UNSUPPORTED** | TShock consumes packet 82 and handles chat and commands itself |
| `PlayerHurtEvent` (PvP), `PlayerTeleportEvent`, `PlayerBuffRemoveEvent`, `NpcInteractionEvent` (release), boss summon | **BRIDGE_UNSUPPORTED** in the lab | TShock consumed the lab's packets (anti-cheat); not retested with a real client |
| `PlayerTeamChangeEvent` | OK with TShock alone; **consumed when the installed plugin set is loaded** | A legacy plugin consumed packet 45 |

Rule of thumb: an event driven by a client packet needs that packet to pass TShock first.

## Not changed on purpose

No workaround was added. Reordering Boulder ahead of TSAPI, or calling Boulder from TShock's own handlers, would let Boulder act on packets TShock rejected and make the bridge behave differently from either server. Native stays independent of TShock.

## Unverified

Gameplay under the bridge with the graphical client; the 1.4.6.1 bridge (it does not exist); any plugin set other than the one tested.
