"""Builds docs/api2/API2_EVENT_COMPATIBILITY.md from the lab results.

Statuses are computed, never typed in: an event is VERIFIED only when the lab observed it AND exercised every
promise its contract makes (each cancel, each settable property) on both Terraria targets in Boulder Native.
Usage: python scripts/generate-api2-event-matrix.py
"""
import json, os, re, sys
from collections import defaultdict

root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
results_dir = os.path.join(root, "docs", "api2", "results")
sys.stdout.reconfigure(encoding="utf-8")

# event: (original Terraria hook or packet, firing condition, thread note, client-limited note or "")
META = {
    "ConnectionAttemptEvent": ("On.Netplay.OnConnectionAccepted", "A socket is accepted, before a slot exists", "network accept", ""),
    "ConnectionEstablishedEvent": ("1.4.6.1: On.RemoteClient.Activate; 1.4.5.8: On.Netplay.OnConnectionAccepted", "A client slot is assigned", "game loop", ""),
    "ConnectionClosedEvent": ("On.RemoteClient.Reset", "A slot with a joined player is reset", "game loop", ""),
    "ProtocolValidationEvent": ("OTAPI Hooks.MessageBuffer.GetData, packet 1", "Client sends its version string", "game loop", ""),
    "PacketReceivedEvent": ("OTAPI Hooks.MessageBuffer.GetData", "Every inbound packet that passes the firewall and middleware", "game loop", ""),
    "PacketSendingEvent": ("OTAPI Hooks.NetMessage.SendBytes", "Before each outbound send, once per recipient", "thread that sends", ""),
    "PacketSentEvent": ("OTAPI Hooks.NetMessage.SendBytes", "Right after the buffer is handed to the socket layer", "thread that sends", ""),
    "PacketRejectedEvent": ("Boulder pipeline", "A packet is cancelled by middleware, an event, a handler or a filter", "game loop", ""),
    "PacketRateLimitedEvent": ("Boulder firewall", "A client exceeds a firewall limit", "game loop", ""),
    "PlayerConnectingEvent": ("GetData packet 1", "Client sends its version string", "game loop", ""),
    "PlayerJoiningEvent": ("On.NetMessage.greetPlayer", "After greetPlayer, before bans are checked", "game loop", ""),
    "PlayerJoinedEvent": ("On.NetMessage.greetPlayer", "After greetPlayer", "game loop", ""),
    "PlayerConnectedEvent": ("On.NetMessage.greetPlayer", "After greetPlayer", "game loop", ""),
    "PlayerInitializedEvent": ("On.NetMessage.greetPlayer", "After greetPlayer; the server has sent packet 129", "game loop", ""),
    "PlayerSpawnEvent": ("GetData packet 12", "Client reports a spawn (join, recall, team swap)", "game loop", "Own spawn point is client-owned"),
    "PlayerRespawnEvent": ("GetData packet 12 (context 0)", "A dead client revives", "game loop", "Own spawn point is client-owned"),
    "PlayerDisconnectingEvent": ("On.RemoteClient.Reset", "Slot reset begins", "game loop", ""),
    "PlayerDisconnectedEvent": ("On.RemoteClient.Reset", "Slot reset done", "game loop", ""),
    "PlayerLeftEvent": ("On.RemoteClient.Reset", "Slot reset done (SDK 1.0 event)", "game loop", ""),
    "PlayerDeathEvent": ("GetData packet 118", "A client reports its own death", "game loop", "The reporting client is already dead locally"),
    "PlayerHurtEvent": ("GetData packet 117", "A client reports damage to itself, or hits a hostile player", "game loop", "Self damage is decided by the client; PvP damage is enforced"),
    "PlayerHealEvent": ("GetData packet 35", "A client reports a heal effect", "game loop", ""),
    "PlayerMoveEvent": ("GetData packet 13", "A client's position changed", "game loop", "The server resends the position; the client may rubber-band"),
    "PlayerTeleportEvent": ("GetData packet 65", "A client teleports", "game loop", ""),
    "PlayerCommandEvent": ("On.ChatCommandProcessor.ProcessIncomingMessage", "A chat line starts with the prefix and Boulder owns the command", "game loop", ""),
    "PlayerChatEvent": ("On.ChatCommandProcessor.ProcessIncomingMessage", "A chat line that is not a command", "game loop", ""),
    "PlayerInventoryUpdateEvent": ("GetData packet 5", "A client reports a slot change", "game loop", "Without server-side characters the client keeps its own inventory"),
    "PlayerInventoryChangeEvent": ("GetData packet 5", "A client reports a slot change (SDK 1.0 event)", "game loop", ""),
    "PlayerItemUseEvent": ("GetData packet 13", "The use-item control goes from released to pressed", "game loop", "The client still plays the swing"),
    "PlayerItemDropEvent": ("GetData packet 21", "A client drops a new item (index 400)", "game loop", ""),
    "PlayerItemPickupEvent": ("GetData packets 21 and 151", "A client removes an item reserved for it", "game loop", "The client already holds the item"),
    "PlayerEquipmentChangeEvent": ("GetData packet 5", "An armor, dye or misc slot changes", "game loop", "Without server-side characters the client keeps its own inventory"),
    "PlayerBuffApplyEvent": ("GetData packets 55 and 50", "A PvP buff, or a new buff in the client's own list", "game loop", "DurationTicks is only carried by packet 55"),
    "PlayerBuffRemoveEvent": ("GetData packet 50", "A buff disappears from the client's own list", "game loop", "Own buffs are client-owned"),
    "PlayerPvpToggleEvent": ("GetData packet 30", "A client toggles PvP", "game loop", ""),
    "PlayerTeamChangeEvent": ("GetData packets 45 and 157", "A client changes team", "game loop", ""),
    "PlayerInteractionEvent": ("GetData packets 19, 46, 47, 59", "Door, sign read, sign edit, switch", "game loop", ""),
    "WorldLoadingEvent": ("On.WorldGen.serverLoadWorld", "Before the world file loads", "world load thread", ""),
    "WorldLoadedEvent": ("On.WorldGen.serverLoadWorld", "After the world loads", "world load thread", ""),
    "WorldSavingEvent": ("On.WorldFile.SaveWorld", "Before a world save", "thread that saves", ""),
    "WorldSavedEvent": ("On.WorldFile.SaveWorld", "After a world save", "thread that saves", ""),
    "WorldGenerationEvent": ("On.WorldGen.GenerateWorld", "A new world starts generating", "generation thread", ""),
    "WorldGenerationStepEvent": ("On.GenPass.Apply", "Each generation pass", "generation thread", ""),
    "WorldTileUpdateEvent": ("GetData packet 17", "A client edits a tile", "game loop", ""),
    "WorldTilePlaceEvent": ("GetData packets 17 and 79", "A client places a tile or object", "game loop", ""),
    "WorldTileBreakEvent": ("GetData packet 17", "A client mines a tile", "game loop", ""),
    "WorldWallUpdateEvent": ("GetData packet 17", "A client places or removes a wall", "game loop", ""),
    "WorldLiquidUpdateEvent": ("GetData packet 48", "A client sets liquid", "game loop", ""),
    "TileEditEvent": ("GetData packet 17", "A client edits a tile (SDK 1.0 event)", "game loop", ""),
    "WorldChestOpenEvent": ("GetData packet 31", "A client opens a chest", "game loop", ""),
    "WorldChestCloseEvent": ("GetData packet 33", "A client closes a chest", "game loop", ""),
    "WorldTimeUpdateEvent": ("On.Main.UpdateTime", "Day/night transition only", "game loop", ""),
    "WorldWeatherUpdateEvent": ("Polled each tick", "Rain flag or wind target changes", "game loop", ""),
    "WorldInvasionEvent": ("On.Main.StartInvasion", "An invasion is started", "game loop", ""),
    "WorldEventStartEvent": ("On.WorldGen.StartHardmode, OTAPI Hooks.WorldGen.Meteor, GetData 61, polled flags", "Hardmode, meteor, boss summon: before. Blood moon, eclipse, pumpkin and frost moon, slime rain, invasion, lantern night: one tick after", "game loop", ""),
    "WorldEventEndEvent": ("Polled each tick", "A polled global event flag clears", "game loop", ""),
    "NpcSpawnAttemptEvent": ("On.NPC.NewNPC", "Any NPC spawn request", "caller's thread", ""),
    "NpcSpawnEvent": ("OTAPI Hooks.NPC.Spawn", "An NPC slot was filled (SDK 1.0 event)", "caller's thread", ""),
    "NpcDespawnEvent": ("On.NPC.CheckActive", "A living NPC is deactivated by the engine", "game loop", ""),
    "NpcDeathEvent": ("OTAPI Hooks.NPC.Killed", "An NPC dies", "game loop", ""),
    "NpcKilledEvent": ("OTAPI Hooks.NPC.Killed", "An NPC dies (SDK 1.0 event)", "game loop", ""),
    "NpcHurtEvent": ("On.NPC.StrikeNPC", "A strike reaches the server (client hit, server hit, projectile)", "game loop", "The attacking client predicts its own damage numbers"),
    "NpcHealEvent": ("On.NPC.HealEffect", "The heal effect is shown", "game loop", ""),
    "NpcAiUpdateEvent": ("On.NPC.AI", "Every NPC AI tick (only with players online)", "game loop", ""),
    "NpcTargetChangeEvent": ("On.NPC.TargetClosest", "The chosen target changes", "game loop", ""),
    "NpcLootEvent": ("OTAPI Hooks.NPC.DropLoot", "Each loot stack, before it is created", "game loop", ""),
    "NpcDropEvent": ("OTAPI Hooks.NPC.DropLoot and BossBag", "Each loot stack and boss bag, before it is created", "game loop", ""),
    "NpcInteractionEvent": ("GetData packets 40, 70, 71", "Talk, catch, release", "game loop", ""),
    "ProjectileSpawnEvent": ("GetData packet 27; On.Projectile.NewProjectile", "A client or the server creates a projectile", "game loop", "A client keeps its own copy of the projectile"),
    "ProjectileUpdateEvent": ("On.Projectile.AI", "Every projectile AI tick", "game loop", ""),
    "ProjectileCollisionEvent": ("On.Projectile.HandleMovement", "Velocity changed on a tile-colliding projectile", "game loop", ""),
    "ProjectileDamageEvent": ("On.NPC.StrikeNPC", "A projectile damages an NPC", "game loop", "Hits on players are decided by the client"),
    "ProjectileKillEvent": ("On.Projectile.Kill", "A projectile is destroyed", "game loop", ""),
    "ItemCreateEvent": ("On.Item.NewItem", "A world item is created", "caller's thread", ""),
    "ItemUseEvent": ("GetData packet 13", "The use-item control goes from released to pressed", "game loop", "The client still plays the swing"),
    "ItemConsumeEvent": ("GetData packet 5", "A stack gets smaller", "game loop", "Also fires when a stack is moved or split"),
    "ItemDropEvent": ("GetData packet 21", "A client drops a new item", "game loop", ""),
    "ItemPickupEvent": ("GetData packets 21 and 151", "A client removes an item reserved for it", "game loop", "The client already holds the item"),
    "ItemTransformEvent": ("On.WorldItem.GetShimmered", "A world item shimmers", "game loop", ""),
    "ItemCraftEvent": ("none", "Never raised", "-", "Crafting is local to the vanilla client"),
    "ItemPrefixChangeEvent": ("GetData packet 5", "Same item, new prefix", "game loop", ""),
    "ServerInitializingEvent": ("Boulder host", "After plugins load, before the server starts", "host thread", ""),
    "ServerInitializedEvent": ("Boulder host", "After plugins load", "host thread", ""),
    "ServerStartingEvent": ("Boulder host", "Before Terraria launches", "host thread", ""),
    "ServerStartedEvent": ("Boulder host", "First game tick", "game loop", ""),
    "ServerTickEvent": ("On.Main.DoUpdate", "Every tick", "game loop", ""),
    "ServerStoppingEvent": ("Boulder host", "Shutdown requested or loop exited", "any", ""),
    "ServerStoppedEvent": ("Boulder host", "After the Terraria loop exits", "host thread", ""),
    "ServerErrorEvent": ("Boulder host", "An isolated error (for example a throwing main-thread action)", "any thread", ""),
}

TARGETS = ["1.4.6.1", "1.4.5.8"]


def load(name):
    path = os.path.join(results_dir, name)
    return json.load(open(path, encoding="utf-8")) if os.path.exists(path) else None


def index(rows):
    """event -> {checks: {check: ok}, notes}"""
    by = defaultdict(lambda: {"pass": set(), "fail": set(), "consumed": False})
    for row in rows or []:
        match = re.match(r"([A-Za-z]+Event)\b", row["subject"])
        if not match:
            continue
        check = row["check"]
        kind = "observe" if check.startswith("observe") else "cancel" if check.startswith("cancel") else \
            "mutate:" + re.split(r"[ (]", check[len("mutate:"):])[0] if check.startswith("mutate:") else check
        slot = by[match.group(1)]
        (slot["pass"] if row["ok"] else slot["fail"]).add(kind)
        if not row["ok"] and "consumedBeforeBoulder" in row.get("note", ""):
            slot["consumed"] = True
    return by


contracts = {c["name"]: c for c in load("contracts-1.4.6.1.json") or []}
native = {t: index(load(f"events-native-{t}.json")) for t in TARGETS}
bridge = {k: index(load(f"events-bridge-{k}-1.4.5.8.json")) for k in ("tshock", "all")}
have_bridge = all(load(f"events-bridge-{k}-1.4.5.8.json") for k in ("tshock", "all"))


def promises(contract):
    need = {"observe"}
    if contract["cancellable"]:
        need.add("cancel")
    need.update("mutate:" + p for p in contract["mutable"])
    return need


def native_state(name, contract):
    if contract["neverRaised"]:
        return "UNSUPPORTED", "never raised"
    need = promises(contract)
    notes = []
    verified, partial = True, False
    for target in TARGETS:
        slot = native[target][name]
        missing = need - slot["pass"] - slot["fail"]
        if slot["fail"] or missing:
            verified = False
        if slot["fail"]:
            notes.append(f"{target} failed: {', '.join(sorted(slot['fail']))}")
        if missing:
            notes.append(f"{target} untested: {', '.join(sorted(missing))}")
        if slot["pass"]:
            partial = True
    if verified:
        return "VERIFIED", ""
    return ("PARTIAL" if partial else "IMPLEMENTED_UNVERIFIED"), "; ".join(notes)


def bridge_state(name, contract):
    if contract["neverRaised"]:
        return "n/a"
    need = promises(contract)
    kinds = []
    for key in ("tshock", "all"):
        slot = bridge[key][name]
        if slot["fail"] or need - slot["pass"]:
            kinds.append("consumed" if slot["consumed"] else "failed")
        else:
            kinds.append("ok")
    if kinds == ["ok", "ok"]:
        return "OK"
    label = "BRIDGE_UNSUPPORTED" if "consumed" in kinds else "FAILED"
    scope = {("consumed", "consumed"): "TShock", ("consumed", "ok"): "TShock", ("ok", "consumed"): "a plugin"}.get(tuple(kinds), "")
    return f"{label} ({scope or 'see notes'})" if label == "BRIDGE_UNSUPPORTED" else label


rows = []
counts = defaultdict(int)
for name in sorted(contracts):
    c = contracts[name]
    state, note = native_state(name, c)
    meta = META.get(name, ("?", "?", "?", ""))
    if state == "VERIFIED" and meta[3] and "client" in meta[3].lower() or state == "VERIFIED" and meta[3] and name in (
            "PlayerHurtEvent", "PlayerDeathEvent", "PlayerInventoryUpdateEvent", "PlayerEquipmentChangeEvent",
            "PlayerBuffRemoveEvent", "PlayerBuffApplyEvent", "PlayerItemUseEvent", "ItemUseEvent", "ItemConsumeEvent",
            "PlayerSpawnEvent", "PlayerRespawnEvent", "PlayerItemPickupEvent", "ItemPickupEvent", "NpcHurtEvent",
            "ProjectileDamageEvent", "ProjectileSpawnEvent", "PlayerMoveEvent"):
        state = "CLIENT_LIMITED"
    counts[state] += 1
    bridge_cell = bridge_state(name, c) if have_bridge else "not run"
    rows.append((name, c, state, note, meta, bridge_cell))

out = []
out.append("# API 2.0 — Event compatibility matrix\n")
out.append("Generated by `scripts/generate-api2-event-matrix.py` from the results in `docs/api2/results/`. Do not edit by hand: rerun `scripts/run-api2-lab.ps1` and the generator.\n")
out.append("## How to read it\n")
out.append("- **VERIFIED**: the lab observed the event, cancelled it, and changed each settable property on the real engine, and the result reached the engine, on **both** Terraria targets in Boulder Native.")
out.append("- **CLIENT_LIMITED**: verified on the server, but the vanilla client owns the outcome for its own character (see the note).")
out.append("- **PARTIAL**: some promises hold, some failed. **IMPLEMENTED_UNVERIFIED**: promises with no passing test. **UNSUPPORTED**: cannot be raised. **BRIDGE_UNSUPPORTED**: works natively but not with the current TShock bridge.")
out.append("- The lab drives real engine methods and a scripted TCP peer. It does **not** use the graphical game client: see `API2_CLIENT_ACCEPTANCE.md`.")
out.append("- Bridge column: `OK` when every check also passed in both bridge runs (TShock alone, and TShock with the installed plugin set). See `API2_TSHOCK_BRIDGE_COMPATIBILITY.md`.\n")
out.append("## Summary\n")
out.append("| State | Events |\n| :--- | ---: |")
for state in ("VERIFIED", "CLIENT_LIMITED", "PARTIAL", "IMPLEMENTED_UNVERIFIED", "UNSUPPORTED"):
    out.append(f"| {state} | {counts[state]} |")
out.append(f"| **Total** | **{len(rows)}** |\n")
out.append("## Matrix\n")
out.append("Columns 1.4.5.8 and 1.4.6.1 show `ok` when every promise of the contract passed natively on that target.\n")
out.append("| Event | Original hook or packet | Fires when | Cancel | Settable values | Thread | State | 1.4.5.8 | 1.4.6.1 | Native | Bridge | Automated test | Real-engine test |")
out.append("| :--- | :--- | :--- | :---: | :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |")
for name, c, state, note, meta, bridge_cell in rows:
    def target_cell(t):
        if c["neverRaised"]:
            return "n/a"
        slot = native[t][name]
        need = promises(c)
        return "ok" if not slot["fail"] and not (need - slot["pass"]) else "see notes"
    cancel = "yes" if c["cancellable"] else "no (notification)"
    mutable = ", ".join(c["mutable"]) or "none"
    automated = "PacketEventTranslator unit tests" if name in {"PlayerHurtEvent", "PlayerItemDropEvent", "PlayerItemUseEvent",
        "PlayerConnectingEvent", "ProjectileSpawnEvent", "WorldTilePlaceEvent", "WorldTileUpdateEvent", "PlayerHealEvent"} else \
        "EventBus unit tests" if name in {"PlayerJoinedEvent"} else "-"
    real = "no" if c["neverRaised"] else "event lab (both targets)"
    out.append(f"| `{name}` | {meta[0]} | {meta[1]} | {cancel} | {mutable} | {meta[2]} | **{state}** | {target_cell('1.4.5.8')} | {target_cell('1.4.6.1')} | {'ok' if state in ('VERIFIED', 'CLIENT_LIMITED') else 'see notes'} | {bridge_cell} | {automated} | {real} |")

out.append("\n## Notes per event\n")
for name, c, state, note, meta, bridge_cell in rows:
    pieces = []
    if meta[3]:
        pieces.append(meta[3])
    if note:
        pieces.append(note)
    if pieces:
        out.append(f"- `{name}`: " + ". ".join(pieces) + ".")

out.append("\n## Contracts that were corrected during validation\n")
out.append("- `NpcHealEvent`, `PlayerItemPickupEvent`, `ItemPickupEvent`, `WorldLoadingEvent`, `WorldGenerationEvent` are now notifications: the operation they sit on could not be cancelled or changed.")
out.append("- `ItemCraftEvent` is marked `[Obsolete(error: true)]`: it was never raised.")
out.append("- `PlayerDeathEvent.DeathReason`, `ProjectileDamageEvent.TargetIsPlayer`, `ConnectionAttemptEvent.ClientIndex` and `.ProtocolVersion` were removed: they never carried a value or had no effect.")
out.append("- `PlayerInitializedEvent` was waiting for a packet no client sends; it is now raised after the join sequence. `ServerInitializingEvent` was raised before any plugin could subscribe; it now follows plugin loading.")
out.append("- `PacketSendingEvent.ModifiedPayload` (and outbound `IPacketService` handlers) were silently ignored because OTAPI sends its own parameters; they now take effect.")
out.append("- `NpcSpawnEvent` (SDK 1.0) now really prevents the NPC when cancelled.")

path = os.path.join(root, "docs", "api2", "API2_EVENT_COMPATIBILITY.md")
open(path, "w", encoding="utf-8", newline="\n").write("\n".join(out) + "\n")
print("wrote", path, dict(counts))
