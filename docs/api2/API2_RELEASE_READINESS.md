# API 2.0 — Release readiness

**Verdict: stays ALPHA (`0.6.0-alpha.1`).** The engine-side behaviour is proven, but the criteria that need a real client, packaged distribution and a migration guide are open. Nothing below was marked done without a run behind it.

## Proven (reproducible)

| Claim | Evidence |
| :--- | :--- |
| Unit and integration tests, both targets | `dotnet test tests/Boulder.Tests -c Release` with `-p:BoulderTerrariaTarget=1.4.5.8` and `1.4.6.1`: 72/72 each |
| Every public event classified | `API2_EVENT_COMPATIBILITY.md`: 71 VERIFIED, 17 CLIENT_LIMITED, 1 UNSUPPORTED, 0 unverified. 241 real-engine checks per target, native |
| Hooks | 32/32 real-engine checks per target; see `API2_HOOKING_VALIDATION.md` |
| Six examples | 33/33 behaviour checks per target; see `API2_PLUGIN_EXAMPLES.md` |
| Packet API | Part of the 241 checks; see `API2_PACKET_API.md` |
| Native independent of TShock | Native runs never load TSAPI or TShock |
| Bridge limits documented | `API2_TSHOCK_BRIDGE_COMPATIBILITY.md` |
| Overhead measured | `API2_PERFORMANCE.md` (15 rounds per figure) |

## Real bugs found and fixed in this phase

Outbound packet modifications were ignored; `NpcSpawnEvent` cancel had no effect; `PlayerInitializedEvent` and `ServerInitializingEvent` could never be received; `NpcDespawnEvent` never fired; hooked methods changed exception types and crashed on wrongly typed hook values; `HookOptions.Before/After` ignored plugin ids; unloading plugins that read config leaked their whole load context (and reported leaks that did not exist). Plus misleading contracts (cancel or setters with no effect) corrected or removed.

## Open before a beta

1. **Real client acceptance**: kit and checklist ready (`API2_CLIENT_ACCEPTANCE.md`, `scripts/start-acceptance-server.ps1`), **not run**. Needs a person.
2. **Real-client behaviour of every CLIENT_LIMITED event** (what the player sees after a resync or cancel).
3. **NuGet packages and XML-doc coverage**: not done (the migration guide exists: `API2_MIGRATION_SDK1_TO_SDK2.md`). The SDK and layers are consumed by project reference; `templates/BoulderPlugin` and `plugins/examples` build against a checkout.
4. **Roslyn analyzers and source generators**: not started (explicitly optional).
5. **Bridge**: events consumed by TShock stay unsupported; gameplay under the bridge was not run with a real client.
6. **Soak and scale**: no multi-hour run, no more than two scripted peers, small worlds only.
7. **Performance claims** are single-machine and noisy (see the document).
8. `IPacketService` exposes ten packet structs; others are raw.

## How to re-verify everything

```powershell
dotnet test tests/Boulder.Tests -c Release
foreach ($t in '1.4.6.1','1.4.5.8') { foreach ($s in 'events','hooks','examples') { powershell -File scripts/run-api2-lab.ps1 -Suite $s -Target $t } }
python scripts/generate-api2-event-matrix.py
```
