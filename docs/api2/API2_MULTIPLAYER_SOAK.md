# API 2.0 — Multiplayer & Extended Stability Soak (1–2 Hours)

**Status: NOT RUN (human multiplayer session pending).** Do not substitute scripted TCP peers for real players. Only fill the Results section below after a live 1–2 hour session with at least **two real Terraria 1.4.6.1 graphical clients**.

## Goal

Prove that Boulder Native (`1.4.6.1`, `CompactTileStorage`, zero TShock bridge) with API 2.0 plugins active (hooks, `INpcAiProvider`, `ICombatRuleProvider`, `IPacketService`, `IEventBus`) stays responsive, leak-free, and world-consistent across a continuous 1–2 hour multiplayer session.

## Setup

```powershell
powershell -ExecutionPolicy Bypass -File scripts/start-soak-server.ps1 -DurationMinutes 90 -PluginProfile all
```

- Connects Terraria `1.4.6.1` clients to `127.0.0.1:17778` (or LAN IP on port `17778`).
- Loads the six API 2.0 example plugins plus `Boulder.Challenger.WerewolfDash` (`7` API 2.0 plugins total) on a disposable `SoakWorld.wld` in `%TEMP%\Boulder_Api2_Soak`.
- Never touches `Desktop\TShock`, Steam Terraria, or `Documents\My Games\Terraria`.
- Samples every `10 s` into `telemetry\soak-metrics-*.csv` and writes `telemetry\soak-summary-*.json` on completion (or `Ctrl+C`).

## Monitored Signals

| Metric | Source | Pass Target (1–2h, >= 2 players) |
| :--- | :--- | :--- |
| **TPS** | `/api/v1/metrics` (`currentTps`) | Average `>= 59.5`, no sustained drops `< 55` outside world saves |
| **Tick time** | `/api/v1/metrics` (`averageTickMs`, `p95`, `p99`, `max`) | `p99 < 16.6 ms` |
| **CPU %** | Process `TotalProcessorTime` | No runaway spin loops |
| **RAM & GC** | Working Set MB, GC Heap MB, Gen0/1/2 | Stable plateau after warmup; GC heap slope `< 15 MB/hour` |
| **Hooks & plugin time** | `/bapi status`, `/bapi performance`, `/bapi hooks conflicts`, `subsystemTimings` | Zero unexpected hook failures or slow-handler storms |
| **Network & exceptions** | `totalInboundPackets`, `totalDroppedPackets`, server log error scan | Zero unhandled crashes; no spurious drops on legitimate traffic |
| **World consistency** | Periodic `/save` every 15 min + `.wld` size & SHA-256 + rejoin check | Every save succeeds; placed structures & chest items persist after restart |

## Suggested 1–2 Hour Multiplayer Scenario

1. **0–20 min:** Two players join, explore surface and underground, mine ore, build a shared base with chests and liquid pools, trigger `WorldModification` (`/platform`) and `GameplayRules` spawn protection.
2. **20–45 min:** Night combat (`AdvancedCombat`, `CustomNpcAi`, `WerewolfDash` `/wdash spawn`), bow/magic projectiles, PvP duel after toggling hardmode or verifying pre-hardmode block.
3. **45–75 min:** Boss fight (Eye of Cthulhu / King Slime / Eater or Brain), verify loot rules, `PacketInspector` (`/packetstats`), and `/bapi performance`.
4. **75–90+ min:** Run `/bplugins reload boulder.example.combat` and `/bplugins reload boulder.challenger.werewolfdash` live while both players remain connected; verify `ALC collected` in server log, disconnect and reconnect both players, run `/save`, stop, restart with `-Keep`, and confirm world consistency.

## Results

| Field | Value |
| :--- | :--- |
| Status | **NOT RUN** |
| Date | |
| Players | |
| Duration | |
| Min / Avg TPS | |
| Worst P99 / Max Tick | |
| Start / End / Peak RAM (MB) & GC Slope | |
| Log Errors / Exceptions | |
| World Save Integrity & Rejoin Check | |
| Summary JSON Attached | |
