# API 2.0 — The six example plugins

Source: `plugins/examples/`. Behaviour was verified by the `examples` suite on the real engine (`results/examples-native-1.4.5.8.json`, `results/examples-native-1.4.6.1.json`): **33 of 33 checks passed on both targets**. The suite loads the six plugins as shipped, registers no handlers or rules of its own, and for each plugin repeats the action after unloading it to show vanilla behaviour.

```powershell
powershell -File scripts/run-api2-lab.ps1 -Suite examples -Target 1.4.6.1
```

A scripted TCP peer stands in for the client where a packet is the real input. Nothing here proves how the graphical game looks.

All six declare `"apiVersion": "2.0"`. `AdvancedHook` also declares `requiredCapabilities: ["hooking.monomod-detour"]`.

## AdvancedCombat

- **Should do:** rewrite combat damage with a rule provider: PvE multiplier, extra critical multiplier, PvP scaling and cap.
- **Does:** a strike sent as packet 28 by a client does 125 for a 100 hit (1.25x); a critical 100 does 376 (188 then vanilla doubling); PvP damage is halved (90 becomes 45) and capped at 150 before halving (400 becomes 75), and **the victim's client receives the changed number**. `/combatstats` counts the hits. After unloading the plugin the same actions do 100, 90.
- **Limits:** damage a player takes from NPCs is decided by that player's own vanilla client; the rule's `player` kind only changes what others see. Only `pve`, `npc`, `pvp` damage is enforceable.
- **Compatible:** 1.4.5.8, 1.4.6.1, Native. Bridge: engine strikes yes; PvP depends on TShock accepting the packet.

## CustomNpcAi

- **Should do:** wounded zombies chase their target faster.
- **Does:** over real server ticks a zombie below 50% life reaches speed 3.5 toward its target and covers clearly more ground than a healthy zombie (verified by distance); other NPC types are untouched; the changed NPC is synced to clients (packet 23). After unload a wounded zombie behaves like vanilla.
- **Limits:** applies after vanilla AI each tick; NPC AI does not run when no player is online.
- **Compatible:** both targets, Native and bridge.

## PacketInspector

- **Should do:** count packets, log rejections, and clamp impossible heal values with a typed handler.
- **Does:** `/packetstats` counted 300 of 300 real inbound heal packets; a heal of 30000 reached the other client as 500; a filter-rejected packet was logged and counted. After unload the clamp is gone.
- **Limits:** with the TShock bridge, packets TShock cancels never reach it.
- **Compatible:** both targets, Native; bridge partial.

## WorldModification

- **Should do:** `/platform` builds a stone row, walls and water below the player and syncs them.
- **Does:** a guest is refused; a user with permission gets 20 stone tiles in the real world, 20 walls above them, water, and tile-square packets reach both the acting client and another client.
- **Limits:** liquid settles after placement, so the number of wet cells changes over time; the command needs a player who stands in loaded sections.
- **Compatible:** both targets, Native and bridge.

## GameplayRules

- **Should do:** spawn protection, no PvP before hardmode, optional boss-summon gate, bonus loot.
- **Does:** mining beside spawn is refused and the tile is resent; mining outside the radius works; the `owner` group lifts the protection; PvP toggling is refused before hardmode and allowed in hardmode; with `BossSummonsOnlyInHardmode` the Eye of Cthulhu summon packet is refused; the loot rule adds the configured bonus drop. After unload spawn can be mined and there is no bonus.
- **Limits:** a vanilla client simulates its own movement and crafting, so physics and recipe rules are not enforceable (the example does not use them).
- **Compatible:** both targets, Native. Bridge: depends on TShock accepting the same packets.

## AdvancedHook

- **Should do:** detour real Terraria methods: a peaceful-mode prefix on `NPC.SpawnNPC` and a return-value postfix on `Lang.GetNPCNameValue`.
- **Does:** the postfix suffixes a real return value; with peaceful mode on, 4000 spawner passes created no hostile NPCs, while off they created some; unloading restores the method and `GetAllHooks()` is empty.
- **Limits:** the postfix's suffix is read from its config; the prefix cancels the whole spawn pass, not individual spawns.
- **Compatible:** both targets, Native and bridge.

## What this does not prove

- Behaviour with the graphical client (see `API2_CLIENT_ACCEPTANCE.md`).
- PvP and packet-driven rules under the TShock bridge, which can refuse the same packets.
- Long-running stability: the suites run for a few minutes on a small disposable world.

## Determinism note (AdvancedCombat)

`MessageBuffer` packet 28 -> `NPC.StrikeNPC` -> `Main.CalculateDamageNPCsTake` has no random variance (`100 * 1.25 = 125`, critical `Math.Round(100 * 1.25 * 1.5) * 2 = 376`). An earlier 1.4.5.8 run recorded `dealt=388` (`376 + 12`) because `CombatExample` spawned the test zombie 4 tiles from world spawn where the Guide (`NPCID.Guide`, base wooden arrow damage `12` in `NPC.AI_007_TownEntities`, unmodified `"npc"` strike) could hit it during the 20-tick settle window. `CombatExample` now runs in the isolated sky test area and clears active projectiles between strikes, keeping the exact `critical == 376` assertion.
