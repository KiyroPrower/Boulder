# Boulder v0.5.0-rc3 — Vanilla Terraria 1.4.6.1 Client Acceptance Protocol

**Target Server Build:** Boulder `v0.5.0-rc3` (Environment B — `OTAPI.Upcoming 3.3.15`, **Terraria `v1.4.6.1` / Protocol `329`**, `.NET 10.0.15 LTS`, `CompactTileStorage` + `CompactTileWorldSerializer` active)  
**Target Client:** Official Steam Vanilla Terraria `v1.4.6.1` (`C:\Program Files (x86)\Steam\steamapps\common\Terraria\Terraria.exe`, verified `FileVersion=1.4.6.1`, `curRelease=329`)  
**Acceptance Port:** **`17777`** (WebAdmin **`17878`**) — isolated from any existing port `7777` server  
**Current Acceptance Status:** **PENDING MANUAL EXECUTION WITH GRAPHICAL CLIENT**

---

## 1. Explicit Automation Boundary (Zero Fabrication Policy)

An automated CLI agent **cannot** interactively drive the DirectX/XNA graphical `Terraria.exe` client window (character selection, movement, inventory interactions, chest UI, combat, tile placement/mining, visual rendering inspection).

Therefore:
- Automated TCP protocol probes (`Packet 1 "Terraria329"` -> `Packet 3` -> `Packet 68/6` -> `Packet 7`), live `IntegrationProbe` `/probe tiletest`, byte-for-byte `CompactTileWorldSerializer` tests, and xUnit tests are **engineering prerequisites ONLY** and are **NOT** treated as graphical gameplay sign-off.
- **The stable `v0.5.0` release tag MUST NOT be created until all 20 manual items below are executed and signed off with the real graphical Steam Terraria `1.4.6.1` client.**

---

## 2. Turnkey Launch Instructions (100% Isolated Disposable Environment)

Safety guardrails enforced in [scripts/run-vanilla-1461-acceptance.ps1](scripts/run-vanilla-1461-acceptance.ps1):
- **Disposable world ONLY:** `%TEMP%\Boulder_1461_Acceptance\save\AcceptanceWorld_1461.wld`
- **Dedicated isolated port:** **`17777`** (WebAdmin **`17878`**)
- **Protected paths hard-blocked:** Refuses to run if pointed at Steam's Terraria directory, `Documents\My Games\Terraria`, or `C:\Users\Casa\Desktop\TShock`
- **Full preserved logs:** Timestamped console + `IntegrationProbe` logs saved with session header & exit code in `%TEMP%\Boulder_1461_Acceptance\logs\acceptance_<timestamp>.log`
- **Safe graceful shutdown:** Type `/save` then `/stop` in the server console (or in-game), plus automatic REST `/stop` fallback in `finally` if interrupted

Run in PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Users\Casa\.gemini\antigravity\scratch\Boulder\scripts\run-vanilla-1461-acceptance.ps1"
```

Optional parameters:
- `-Port 17777` (default isolated acceptance port)
- `-WorldSize 3` (test a disposable `8400×2400` Large world; default `1` = Small)
- `-TileProvider default` (troubleshooting comparison against vanilla `Tile[,]`)
- `-FreshWorld` (delete previous disposable acceptance world and generate a fresh one)

Then launch **Steam Terraria `1.4.6.1`** -> **Multiplayer** -> **Join via IP** -> **`127.0.0.1`** -> Port **`17777`**.

---

## 3. Mandatory 20-Point Manual Graphical Client Acceptance Checklist

Every row below **MUST be executed manually** by a human operator using the graphical Steam Terraria `1.4.6.1` client:

| # | Execution Mode | Manual Operation in Graphical Steam Terraria `1.4.6.1` | Expected Server / Client Observation | Status |
| :-: | :---: | :--- | :--- | :---: |
| **1** | Manual (Host) | Launch Boulder via `run-vanilla-1461-acceptance.ps1` | Banner shows `v0.5.0-rc3`, `Terraria v1.4.6.1 (Protocol 329 / OTAPI 3.3.15)`, `.NET 10.0.15`, `Tile storage provider active: compact`, `Listening on port 17777` | `[ ]` |
| **2** | Manual (GUI) | Connect Steam Terraria `1.4.6.1` to `127.0.0.1:17777` | Client connects without version mismatch or disconnect | `[ ]` |
| **3** | Manual (GUI) | Complete protocol handshake & world tile download | World download reaches 100%, zero client crash (`Main.UpdateWeather` sanitized) | `[ ]` |
| **4** | Manual (GUI) | Enter the world at spawn | Character spawns cleanly; MOTD displays `Protocol 329`; `IntegrationProbe` logs `PlayerJoined` with name, HP, and coordinates | `[ ]` |
| **5** | Manual (GUI) | Walk, jump, and explore surface & caves | Smooth movement, zero rubber-banding; `/tps` reports ~60 TPS (`Main.DoUpdate` active loop) | `[ ]` |
| **6** | Manual (GUI) | Use equipped tools/weapons (pickaxe, axe, sword) | Animations, swings, and collisions behave identically to vanilla | `[ ]` |
| **7** | Manual (GUI) | Open inventory; move, equip, drop, and pick up items | Inventory syncs cleanly; `IntegrationProbe` logs `InventoryChange` (`PlayerInventoryChangeEvent`) | `[ ]` |
| **8** | Manual (GUI) | Place blocks, walls, torches, platforms, furniture, slopes | Tiles render & sync immediately; `IntegrationProbe` logs `TileEdit` (`TileEditEvent`) | `[ ]` |
| **9** | Manual (GUI) | Mine/break placed & natural blocks and walls | Tiles break cleanly & drop items; `IntegrationProbe` logs `TileEdit` | `[ ]` |
| **10** | Manual (GUI) | Place/open a chest, deposit & withdraw items, close chest | Chest items persist cleanly with zero duplication or loss | `[ ]` |
| **11** | Manual (GUI) | Talk to the Guide (or any Town NPC) | Dialogue & crafting help open cleanly without crash or desync | `[ ]` |
| **12** | Manual (GUI) | Fight and defeat an enemy (e.g., Slime / Zombie) | Enemy takes damage, drops loot; `IntegrationProbe` tracks `NpcSpawnEvent` & `NpcKilledEvent` | `[ ]` |
| **13** | Manual (GUI) | Fire projectiles (bow/arrows, shurikens, staff, boomerang) | Projectiles spawn, collide with tiles/NPCs, and despawn normally | `[ ]` |
| **14** | Manual (GUI) | Send chat message + run `/probe status`, `/probe tiletest`, `/probe mutate heal`, `/tps` | Chat broadcasts (`PlayerChatEvent` logged); `/probe tiletest` returns `PASS`; `/probe mutate heal` visibly restores HP | `[ ]` |
| **15** | Manual (GUI) | Die (fall/enemy/lava) and respawn at spawn | Death message & tombstone appear; player respawns cleanly | `[ ]` |
| **16** | Manual (GUI) | Click Save & Exit back to main menu | `IntegrationProbe` logs `PlayerLeft` cleanly; zero server exceptions | `[ ]` |
| **17** | Manual (GUI) | Reconnect to `127.0.0.1:17777` | Handshake & world reload succeed cleanly (`PlayerJoined` logged again) | `[ ]` |
| **18** | Manual (Host/GUI) | Run `/save` in game or server console | Log reports `World saved in ... ms (alloc=... MB, GC gen0=+0..., tileStorage=compact)` with zero errors | `[ ]` |
| **19** | Manual (Host) | Run `/stop`, confirm `ExitCode=0`, then re-run `run-vanilla-1461-acceptance.ps1` | Server shuts down cleanly, reloads `AcceptanceWorld_1461.wld` (`World tiles loaded in ... ms ... fastPath=True`), `IntegrationProbe` increments `loadCount` | `[ ]` |
| **20** | Manual (GUI) | Reconnect and visually inspect placed blocks, mined areas, slopes/walls, and chest contents | Every world modification and chest item matches pre-restart state identically | `[ ]` |

---

## 4. Automated Prerequisite vs. Manual Graphical Verification Matrix

| Event / Subsystem | Automated Prerequisite Status (CLI / xUnit / TCP) | Manual Graphical `1.4.6.1` Status |
| :--- | :---: | :---: |
| `CompactTileStorage` + `CompactTileWorldSerializer` byte-for-byte parity | **VERIFIED** (`0` byte diff vs vanilla, `0 B` save handle allocs) | Pending steps #8–#10, #18–#20 |
| Terraria `1.4.6.1` (`Protocol 329`) TCP handshake + `326` rejection | **VERIFIED** (live TCP probe `[163, 3] + [7]` & `[163, 2]`) | Pending steps #2–#4 |
| `PlayerJoinedEvent` (`NetMessage.greetPlayer`) | Wired | Pending step #4 |
| `PlayerLeftEvent` (`RemoteClient.Reset`) | Wired | Pending step #16 |
| `PlayerChatEvent` (`ChatCommandProcessor`) | Detour verified | Pending step #14 |
| `PlayerInventoryChangeEvent` (`Packet 5 PlayerSlot`) | Wired + unit-tested | Pending step #7 |
| `TileEditEvent` (`Packet 17 TileEdit`) | Wired + unit-tested | Pending steps #8–#9 |
| `NpcSpawnEvent` / `NpcKilledEvent` | `NpcSpawnEvent` fired live; `NpcKilled` wired | Pending step #12 |
| `ServerTickEvent` (`DoUpdate` + idle tick) | Idle tick verified live (`P50 = 0.001 ms`) | Pending active 60 TPS step #5 |

---

## 5. Sign-Off Record (Required Before Tagging Stable `v0.5.0`)

- **Tester:** *(pending manual execution)*
- **Date:** *(pending)*
- **Captured Log File:** *(attach `%TEMP%\Boulder_1461_Acceptance\logs\acceptance_*.log`)*
- **Checklist Result:** `PENDING (0 / 20 manual graphical checks completed)`
