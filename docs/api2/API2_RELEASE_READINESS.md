# Boulder API 2.0 — Final Release Readiness Report

- **Date:** 2026-12-02
- **Current Version:** `0.6.0-alpha.1`
- **Verdict:** **STAYS ALPHA (`0.6.0-alpha.1`).** Engine-side behaviour, dual-target parity, zero-warning builds, hot-reload ALC reclamation, and automated real-engine suites are proven. Promotion to `0.6.0-beta.1` remains gated on human graphical client acceptance and a real 1–2 hour multiplayer soak session.

---

## 1. Proven Capabilities (Reproducible Evidence)

| Area | Evidence (Both `1.4.5.8` & `1.4.6.1`, Boulder Native) |
| :--- | :--- |
| **Dual-target Release builds** | `dotnet build Boulder.sln -c Release --no-incremental`: **0 errors, 0 warnings** on `1.4.5.8` (`OTAPI 3.3.14`) and `1.4.6.1` (`OTAPI 3.3.15`) |
| **Automated unit & host tests** | `dotnet test tests/Boulder.Tests -c Release`: **73/73 PASS** on `1.4.5.8` and **73/73 PASS** on `1.4.6.1` (includes SDK 1.0 compatibility, EventBus, GameplayRules, HookManager, PacketService, WerewolfDash, and collectible ALC hot-reload) |
| **Complete Event System (`89` total / `88` active)** | [API2_EVENT_COMPATIBILITY.md](API2_EVENT_COMPATIBILITY.md) (regenerated via `generate-api2-event-matrix.py`): **71 `VERIFIED`**, **17 `CLIENT_LIMITED`**, **1 `UNSUPPORTED`** (`ItemCraftEvent`, `[Obsolete(error: true)]`), **0 `PARTIAL`**, **0 `IMPLEMENTED_UNVERIFIED`** across **241/241** real-engine checks per target |
| **Runtime Detours & IL Hooks** | [API2_HOOKING_VALIDATION.md](API2_HOOKING_VALIDATION.md): **32/32** real-engine checks per target (detour, IL hook, chaining, priority, `Before`/`After` plugin IDs, conflict reporting, exception isolation, 5× hot-reload, ALC collection) |
| **Six Official Examples + Challenger Extension** | [API2_PLUGIN_EXAMPLES.md](API2_PLUGIN_EXAMPLES.md): **33/33** real-engine checks per target (with `AdvancedCombat` exact `376` critical assertion deterministic after isolating Town NPC Guide arrows); `Boulder.Challenger.WerewolfDash`: **7/7** real-engine checks per target |
| **Typed & Raw Packet API** | [API2_PACKET_API.md](API2_PACKET_API.md): inbound/outbound interception, mutation, cancellation, filters, 10 typed structs, and 20 truncated-packet resilience checks verified inside the 241 real-engine checks |
| **Microbenchmark Overhead** | [API2_PERFORMANCE.md](API2_PERFORMANCE.md): 15-round median host and real-engine measurements (`0 ns` idle detour overhead when unsubscribed; `CompactTileStorage` read parity preserved) |
| **Developer Documentation & Tooling** | [API2_QUICKSTART.md](API2_QUICKSTART.md), [API_2_0_GUIDE.md](API_2_0_GUIDE.md), [API2_MIGRATION_SDK1_TO_SDK2.md](API2_MIGRATION_SDK1_TO_SDK2.md), [API2_PACKAGING_EVALUATION.md](API2_PACKAGING_EVALUATION.md), `templates/BoulderPlugin/` |

---

## 2. Compiler Warnings Resolved (0 Remaining)

All **15** prior compiler warnings were investigated and fixed at root cause with **zero `#pragma warning disable` or project-wide suppressions**:

| Warning | Count | Root Cause | Resolution | Remaining |
| :--- | :---: | :--- | :--- | :---: |
| `CS0420` (`GameplayRulesEngine.cs`) | `14` | Passing `volatile Entry<T>[]` fields by `ref` stripped `volatile` write semantics inside helpers | Encapsulated each rule array in a private `RuleChannel<T>` owning its `volatile` snapshot field | **0** |
| `CS0618` (`EngineVersionAdapter.cs`) | `1` | Obsolete `Item.NewItem(source, x, y, w, h, ...)` overload simply delegated to the non-obsolete `Vector2 center` overload | Called `Item.NewItem(source, new Vector2(x + width / 2, y + height / 2), type, stack, prefix, noBroadcast: noBroadcast)` directly (identical on `3.3.14` & `3.3.15` and matches `EngineEventBridge` hook) | **0** |

*Note on `CS1591` (XML documentation):* `Boulder.Sdk`, `Boulder.Hooking`, and `Boulder.Engine.Api` generate IntelliSense XML files (`<GenerateDocumentationFile>true</GenerateDocumentationFile>`) while keeping `CS1591` excluded during alpha; exact per-assembly XML coverage counts are tracked in [API2_PACKAGING_EVALUATION.md](API2_PACKAGING_EVALUATION.md).

---

## 3. Real Tests Executed vs Pending Manual Tests

### Executed (Automated & Real Dedicated Engine with Scripted TCP Peers)
- **Dual-target Release builds (`--no-incremental`):** `1.4.5.8` (`0` errors, `0` warnings) & `1.4.6.1` (`0` errors, `0` warnings).
- **Automated `Boulder.Tests`:** `73/73 PASS` on both targets (including root-cause timer-delegate severing fix in `PluginScheduler` for deterministic collectible ALC unloading).
- **Real-engine lab suites (`scripts/run-api2-lab.ps1`, Boulder Native):**
  - `1.4.5.8`: `events` **241/241**, `hooks` **32/32**, `examples` **33/33**, `werewolf` **7/7** (`cleanExit=True`).
  - `1.4.6.1`: `events` **241/241**, `hooks` **32/32**, `examples` **33/33**, `werewolf` **7/7** (`cleanExit=True`).
- **Manual test harness readiness smoke checks (`%TEMP%`, isolated `1.4.6.1` Native):**
  - `scripts/start-acceptance-server.ps1 -PrepareOnly`: published server + `Boulder.AcceptanceRecorder` (with `/accept report` + mutation/cancel logging + protected path guardrails) with `0` errors.
  - `scripts/start-soak-server.ps1 -SmokeSeconds 12`: booted `1.4.6.1` Native with `7` API 2.0 plugins (`CompactTileStorage`), captured CSV + summary JSON + `/bapi` snapshots (`2/2` active hooks, `0` conflicts, `0` log errors), verified `/save` (`SoakWorld.wld` `2,946,761 B`), and exited cleanly (`cleanExit=True`). **This verifies the monitoring harness only — it is NOT a multiplayer soak test.**

### Pending Manual Execution (Blocks Beta Promotion)
1. **Graphical Terraria `1.4.6.1` Client Acceptance (`NOT RUN`):**
   - Kit ready: `powershell -ExecutionPolicy Bypass -File scripts/start-acceptance-server.ps1` + 27-step checklist in [API2_CLIENT_ACCEPTANCE.md](API2_CLIENT_ACCEPTANCE.md) (connect, enter world, movement, chat, commands, inventory, items, build, mine, interactions, chests, NPCs, combat, projectiles, 2P PvP, death, respawn, teleport, disconnect/reconnect, save/restart, plus `/accept report`).
2. **1–2 Hour Real Multiplayer Stability Soak (`NOT RUN`):**
   - Kit ready: `powershell -ExecutionPolicy Bypass -File scripts/start-soak-server.ps1 -DurationMinutes 90 -PluginProfile all` + protocol & pass thresholds in [API2_MULTIPLAYER_SOAK.md](API2_MULTIPLAYER_SOAK.md) (requires >= 2 real human Terraria `1.4.6.1` clients; scripted TCP peers do not count).

---

## 4. Stability Results

- **Controlled automated runs:** Zero crashes, zero isolated exceptions, clean collectible ALC unload verified across reloads (including timer-bearing plugins after severing timer callbacks on `Dispose`).
- **1–2 hour live multiplayer stability:** **NOT RUN** (pending human 2-player session via `scripts/start-soak-server.ps1`). No long-run memory plateau, multi-player TPS profile, or world-persistence claim is made beyond the harness smoke check.

---

## 5. Compatibility Matrix (Native vs TShock Bridge — Strictly Separated)

### Boulder Native (Zero TSAPI / Zero TShock)
| Target | OTAPI | Protocol | Build & xUnit (`73/73`) | Events (`241`) | Hooks (`32`) | Examples (`33`) | Graphical Client Acceptance |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: |
| **Terraria `1.4.6.1` (default)** | `3.3.15` | `329` | **PASS** (0 warn) | **PASS** | **PASS** | **PASS** | **NOT RUN** |
| **Terraria `1.4.5.8`** | `3.3.14` | `326` | **PASS** (0 warn) | **PASS** | **PASS** | **PASS** | **NOT RUN** |

### TShock Compatibility Bridge (Separate — `1.4.5.8` Only)
- Documented independently in [API2_TSHOCK_BRIDGE_COMPATIBILITY.md](API2_TSHOCK_BRIDGE_COMPATIBILITY.md).
- Does **not** exist for `1.4.6.1`.
- Engine-driven events (`NPC.*`, `Projectile.*`, `Item.NewItem`, `World*`, `Server*`) work under the bridge; packet-driven events consumed by TShock/legacy plugins before Boulder's main handler (`PlayerSpawnEvent`, `PlayerDeathEvent`, `PlayerChatEvent`, `PlayerCommandEvent`, etc.) remain `BRIDGE_UNSUPPORTED` by design so Boulder Native stays independent of TShock.

---

## 6. Known Limitations

1. **Vanilla client authority (`17 CLIENT_LIMITED` events + `ItemCraftEvent` `UNSUPPORTED`):** without Server-Side Characters, the vanilla client owns its own movement physics, local crafting, local inventory, and self-damage from NPCs/environment. Server-enforced combat covers PvE NPC damage and PvP damage.
2. **No CLR sandbox:** plugins execute in-process as native .NET assemblies; `AssemblyLoadContext` provides hot-unload, not security isolation. `/bapi` tracks only hooks registered via `IHookManager`.
3. **Typed packet coverage:** `IPacketService` provides 10 typed packet structs; other packets use `RegisterFilter` and `SpanPacketReader`/`SpanPacketWriter`.
4. **Distribution & tooling:** NuGet packages are **not** published yet (evaluated in [API2_PACKAGING_EVALUATION.md](API2_PACKAGING_EVALUATION.md)); Roslyn analyzers and source generators remain optional/unimplemented.
5. **Single-machine microbenchmarks:** figures in [API2_PERFORMANCE.md](API2_PERFORMANCE.md) are indicative orders of magnitude; managed `AddPrefix`/`AddPostfix` cost ~10–15× an `AddOnHook`/IL hook.

---

## 7. Versioning Recommendation

- **Keep version at `0.6.0-alpha.1`.** Do **not** tag a release or publish NuGet packages yet.
- **Promote to `0.6.0-beta.1` only after:**
  1. Human graphical client acceptance completes all 27 steps in [API2_CLIENT_ACCEPTANCE.md](API2_CLIENT_ACCEPTANCE.md) with attached `acceptance-*.jsonl` + `/accept report`.
  2. Real 1–2 hour >=2-player multiplayer soak passes all thresholds in [API2_MULTIPLAYER_SOAK.md](API2_MULTIPLAYER_SOAK.md) with attached `soak-summary-*.json` and `soak-metrics-*.csv`.
  3. Any visual/desync/contract fixes uncovered in (1) and (2) land and pass dual-target verification.
- **Promote to `0.6.0` stable** once `beta` contracts freeze, XML-doc coverage on primary interfaces is complete, and NuGet packages (`Boulder.Protocol`, `Boulder.Sdk`, `Boulder.Hooking`, target-split `Boulder.Engine.Api`) are published.

---

## 8. Re-Verification Commands

```powershell
# Dual-target clean Release build (0 errors, 0 warnings) + 73/73 automated tests
foreach ($t in '1.4.5.8','1.4.6.1') {
    dotnet build Boulder.sln -c Release -p:BoulderTerrariaTarget=$t --no-incremental
    dotnet test tests/Boulder.Tests/Boulder.Tests.csproj -c Release -p:BoulderTerrariaTarget=$t --no-build
}

# Dual-target real-engine labs + event matrix regeneration
foreach ($t in '1.4.6.1','1.4.5.8') {
    foreach ($s in 'events','hooks','examples','werewolf') {
        powershell -File scripts/run-api2-lab.ps1 -Suite $s -Target $t
    }
}
python scripts/generate-api2-event-matrix.py

# Manual 1.4.6.1 graphical client acceptance (human tester)
powershell -ExecutionPolicy Bypass -File scripts/start-acceptance-server.ps1

# Manual 1.4.6.1 1-2h multiplayer soak (2+ human testers)
powershell -ExecutionPolicy Bypass -File scripts/start-soak-server.ps1 -DurationMinutes 90 -PluginProfile all
```
