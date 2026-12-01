# Boulder v0.5.0-rc2 — Vanilla Terraria 1.4.6.1 Client Acceptance Protocol

**Target Server Build:** Boulder `v0.5.0-rc2` (Environment B — `OTAPI.Upcoming 3.3.15`, **Terraria `v1.4.6.1` / Protocol `329`**, `.NET 10.0.15 LTS`, `CompactTileStorage` active)  
**Target Client:** Official Steam Vanilla Terraria `v1.4.6.1` (`C:\Program Files (x86)\Steam\steamapps\common\Terraria\Terraria.exe`, verified `FileVersion=1.4.6.1`, `curRelease=329`)  
**Current Acceptance Status:** **PENDING MANUAL EXECUTION WITH GRAPHICAL CLIENT**

---

## 1. Explicit Automation Blocker (Zero Fabrication Policy)

An automated CLI agent **cannot** interactively drive the DirectX/XNA graphical `Terraria.exe` client window (character selection, movement, inventory clicks, chest UI, combat, tile placement/mining, visual rendering verification).

Per Section 5 and Section 9 of the Boulder v0.5.0 specification:
- Automated TCP protocol probes (`Packet 1 "Terraria329"` -> `Packet 3` -> `Packet 68/6` -> `Packet 7`), live `IntegrationProbe` `/probe tiletest`, and xUnit tests are **complementary verification only** and are **NOT** treated as proof of graphical gameplay.
- **Boulder `v0.5.0` MUST NOT be promoted from `v0.5.0-rc2` to stable `v0.5.0` until all 20 items below are executed and checked off with the real graphical Steam Terraria `1.4.6.1` client.**

---

## 2. Turnkey Launch Instructions (100% Isolated Disposable Environment)

No existing installation (`C:\Users\Casa\Desktop\TShock`) or user world (`Documents\My Games\Terraria\Worlds`) is modified by this script.

Run in PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Users\Casa\.gemini\antigravity\scratch\Boulder\scripts\run-vanilla-1461-acceptance.ps1"
```

Optional switches:
- `-TileProvider default` (to compare against vanilla OTAPI `Tile[,]` if troubleshooting)
- `-WorldSize 3` (to test an `8400×2400` Large disposable world)
- `-Port 7777` (default Terraria port)

What the script automatically does:
1. Publishes a clean Environment B (`Terraria 1.4.6.1` / `OTAPI 3.3.15`) server into `%TEMP%\Boulder_1461_Acceptance\server`.
2. Installs `Boulder.IntegrationProbe` (logging all 8 engine events below).
3. Enables `Engine.TileStorage.Provider = "compact"` with `ValidateOnStartup = true`.
4. Generates a disposable world at `%TEMP%\Boulder_1461_Acceptance\save\AcceptanceWorld_1461.wld`.
5. Mirrors the complete server & `IntegrationProbe` log to `%TEMP%\Boulder_1461_Acceptance\logs\acceptance_<timestamp>.log`.

Then launch **Steam Terraria `1.4.6.1`** -> **Multiplayer** -> **Join via IP** -> **`127.0.0.1`** -> Port **`7777`**.

---

## 3. Mandatory 20-Point Graphical Vanilla Client Acceptance Checklist

| # | Operation to Execute in Vanilla Terraria `1.4.6.1` | Expected Server / Client Observation | Status |
| :-: | :--- | :--- | :---: |
| **1** | Launch Boulder via `run-vanilla-1461-acceptance.ps1` | Banner shows `v0.5.0-rc2`, `.NET 10.0.15`, `Tile storage provider active: compact`, `OTAPI 1.4.6.1 (3.3.15)`, `Listening on port 7777` | `[ ]` |
| **2** | Connect vanilla Steam Terraria `1.4.6.1` to `127.0.0.1:7777` | Client accepts connection without version mismatch | `[ ]` |
| **3** | Complete protocol handshake & world tile download | World progress reaches 100%, zero client crash (`Main.UpdateWeather` sanitized) | `[ ]` |
| **4** | Enter the world at spawn | Character spawns normally; MOTD appears; `IntegrationProbe` logs `PlayerJoined` with real name, HP, and tile coordinates | `[ ]` |
| **5** | Walk, jump, and move across surface/caves | Smooth movement, zero rubber-banding; `/tps` shows ~60 TPS (`Main.DoUpdate` active loop) | `[ ]` |
| **6** | Use equipped tools/weapons (pickaxe, axe, sword) | Animations, swings, and world interactions behave identically to vanilla | `[ ]` |
| **7** | Open inventory & rearrange/equip/drop/pick up items | Inventory syncs cleanly; `IntegrationProbe` logs `InventoryChange` (`PlayerInventoryChangeEvent`) | `[ ]` |
| **8** | Place blocks, walls, torches, platforms, furniture | Tiles appear immediately & stay synced; `IntegrationProbe` logs `TileEdit` (`TileEditEvent`) | `[ ]` |
| **9** | Mine/destroy placed & natural tiles and walls | Tiles break cleanly & drop items; `IntegrationProbe` logs `TileEdit` | `[ ]` |
| **10** | Place or locate a chest, open it, deposit/withdraw items, close it | Chest contents persist cleanly without item duplication or loss | `[ ]` |
| **11** | Talk to the Guide (or any Town NPC) | Dialogue opens cleanly without crash or desync | `[ ]` |
| **12** | Engage and defeat an enemy (e.g., Slime / Zombie) | Enemy takes damage, drops loot; `IntegrationProbe` tracks `NpcSpawnEvent` & `NpcKilledEvent` | `[ ]` |
| **13** | Fire projectiles (bow/arrows, shurikens, staff, boomerang) | Projectiles spawn, collide with tiles/enemies, and despawn cleanly | `[ ]` |
| **14** | Send chat messages + run `/probe status`, `/probe tiletest`, `/probe mutate heal`, `/tps` | Chat broadcasts normally (`PlayerChatEvent` logged); `/probe tiletest` reports `PASS`; `/probe mutate heal` restores HP visibly | `[ ]` |
| **15** | Die (fall/enemy/lava) and respawn at spawn | Death message appears, tombstone drops, player respawns cleanly | `[ ]` |
| **16** | Save & Exit back to main menu (disconnect) | `IntegrationProbe` logs `PlayerLeft` cleanly; zero server errors | `[ ]` |
| **17** | Reconnect to `127.0.0.1:7777` | Handshake & world reload succeed cleanly (`PlayerJoined` logged again) | `[ ]` |
| **18** | Run `/save` in game or server console | World saves cleanly with zero corruption errors | `[ ]` |
| **19** | Run `/stop`, then re-run `run-vanilla-1461-acceptance.ps1` (reloads saved world) | Server exits with code `0`, restarts cleanly on existing `AcceptanceWorld_1461.wld`, `IntegrationProbe` increments `loadCount` | `[ ]` |
| **20** | Reconnect and verify placed tiles, mined areas, and chest items persisted | All world edits, slopes/paints/walls/liquids, and chest contents match pre-restart state identically | `[ ]` |

---

## 4. Boulder SDK Event Verification Matrix (Observed via `IntegrationProbe`)

| Required Event | Actual Boulder SDK Event Type | Engine Wiring | Verified in Live Process? | Verified with Graphical `1.4.6.1` Client? |
| :--- | :--- | :--- | :---: | :---: |
| `PlayerJoined` | `PlayerJoinedEvent` | `On.Terraria.NetMessage.greetPlayer` | Wired | Pending step #4 |
| `PlayerLeft` | `PlayerLeftEvent` | `On.Terraria.RemoteClient.Reset` | Wired | Pending step #16 |
| `PlayerChat` | `PlayerChatEvent` | `On.Terraria.Chat.ChatCommandProcessor.ProcessIncomingMessage` | Detour verified | Pending step #14 |
| `PlayerInventoryChange` | `PlayerInventoryChangeEvent` | `Hooks.MessageBuffer.GetData` (`Packet 5 PlayerSlot`) | Wired + unit-tested | Pending step #7 |
| `WorldTileUpdate` | `TileEditEvent` | `Hooks.MessageBuffer.GetData` (`Packet 17 TileEdit`) | Wired + unit-tested | Pending steps #8–#9 |
| `NpcSpawn` | `NpcSpawnEvent` | `Hooks.NPC.Spawn` | **YES (fired live)** | Pending step #12 |
| `NpcDeath` | `NpcKilledEvent` | `Hooks.NPC.Killed` | Wired | Pending step #12 |
| `ServerTickEvent` | `ServerTickEvent` | `On.Terraria.Main.DoUpdate` + `OnTickForThirdPartySoftwareOnly` | **YES (fired live)** | Pending active 60 TPS step #5 |

---

## 5. Sign-Off Record

- **Tester:** *(pending)*
- **Date:** *(pending)*
- **Captured Log File:** *(attach `%TEMP%\Boulder_1461_Acceptance\logs\acceptance_*.log`)*
- **Result:** `PENDING`
