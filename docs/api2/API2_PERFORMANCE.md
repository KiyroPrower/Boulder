# API 2.0 — Performance

Method: each figure is the **median of 15 timed rounds** (after warm-up) of a batch of operations, with the standard deviation across rounds and bytes allocated per operation. Raw data: `results/bench-host.json`, `results/bench-engine-1.4.6.1.json`, `results/bench-engine-1.4.5.8.json`. One machine, one session, with other programs running (a game server was in use): **treat as orders of magnitude, not guarantees**. Large standard deviations are shown, not hidden.

```powershell
dotnet run --project tests/Boulder.Benchmarks -c Release -- docs/api2/results/bench-host.json
powershell -File scripts/run-api2-lab.ps1 -Suite bench -Target 1.4.6.1
```

## Host side (no engine)

| Operation | Median | Std dev | Alloc/op |
| :--- | ---: | ---: | ---: |
| `HasSubscribers` check, nobody listening | 7.8 ns | 6.2 | 0 B |
| Allocate and publish an event, 0 / 1 / 10 subscribers | 58 / 191 / 1192 ns | 8.9 / 49.6 / 28.1 | 40 / 152 / 512 B |
| Event with one handler, not cancelling / cancelling | 169 / 268 ns | 7.2 / 16.3 | 176 / 608 B |
| Packet pipeline, 0 / 1 / 10 middleware | 33 / 35 / 58 ns | 6.3 / 1.9 / 9.3 | 0 B |
| Typed packet handler (read) | 27 ns | 3.5 | 88 B |
| Plugin service: direct call / registry resolve then call | 3.3 / 13.9 ns | 1.3 / 0.9 | 0 B |
| Hooked managed method: none / `AddOnHook` / IL hook | 2.0 / 27 / 11.5 ns | 0.1 / 1.4 / 2.5 | 0 B |
| Managed prefix / postfix | **420 / 244 ns** | 95.5 / 24.0 | 208 B |
| Dispatcher, already on game thread | 30 ns | 14.5 | 56 B |
| Dispatcher, cross-thread to an **idle** pump | 554 ns | 312 | 312 B |

The cross-thread dispatcher figure is queue overhead only: in the real game the call waits for the next tick (up to ~16 ms). Never block the game thread waiting for it.

## On the real engine (1.4.6.1; 1.4.5.8 is in its JSON)

| Operation | Median | Std dev |
| :--- | ---: | ---: |
| Read a tile: `Main.tile[x,y]` / `IGuardedTileAccess.GetTile` / `IWorld.GetTile` | 12.7 / 14.6 / 6.0 ns | 2.0 / 4.1 / 14.6 |
| Read NPC life: direct / `IWorld.GetNpc(i).Life` | 0.9 / 11.9 ns | 0.0 / 1.4 |
| `NPC.CountNPCS`: baseline / detour / managed prefix / IL hook | 191 / 256 / 565 / 320 ns | 21 / 91 / 156 / 66 |
| `NPC.AI`: no plugin / event subscriber / +AI provider / six examples loaded | 2697 / 3168 / 2960 / 2355 ns | 364 / 399 / 200 / 339 |
| `NPC.StrikeNPC`: no plugin / event subscriber / +combat rule / six examples loaded | 2488 / 3133 / 2290 / 2583 ns | 274 / 451 / 298 / 477 |

## Reading it honestly

- With nobody subscribed, engine detours are not attached: the "no plugin" rows are vanilla.
- A subscriber adds roughly 0.4–0.6 µs per call (about 15–25% of an NPC AI tick); with a single sample set this overlaps its own noise, so it is an estimate.
- The abstraction layers cost nanoseconds; direct engine access is faster still.
- The `NPC.CountNPCS` baseline varies between rows (191 vs 249 ns after hooks were removed): the machine noise is the same order as a detour.
- Managed prefix/postfix cost 10–15x a detour. Prefer `AddOnHook` or IL for hot methods.
- Not measured: world generation or save with hooks attached, many players, plugin load time, memory per plugin, long-run drift.
