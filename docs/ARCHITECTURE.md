# Boulder Architecture (v0.1.0)

Boulder is designed as a **hexagonal, engine-decoupled Terraria server**. All business logic, security, storage, plugin lifecycle management, and observability live in pure `.NET 10` libraries with **zero dependency on Terraria/OTAPI globals**.

## Architectural Layers

```text
+-------------------------------------------------------------------+
|                        Boulder.Server (Host)                      |
|   DI Composition Root | Config | CLI (--headless / --self-check)  |
+------------------------------+------------------------------------+
                               |
         +---------------------+---------------------+
         v                                           v
+-----------------------+               +---------------------------+
|     Boulder.Web       |               |   Boulder.Engine.Otapi    |
| Kestrel HTTP + WS UI  |               | Direct OTAPI 3.3.14 Hooks |
| Bearer Auth REST API  |               | (Zero TSAPI, Zero TShock) |
+-----------+-----------+               +-------------+-------------+
            |                                         |
            +--------------------+--------------------+
                                 v
+-------------------------------------------------------------------+
|                           Boulder.Core                            |
|  PluginManager (Collectible ALC) | SpatialRegionIndex (O(1) Grid) |
|  PacketFirewallMiddleware | TickProfiler | EventBus | RBAC | SSC  |
+---------------------+------------------------+--------------------+
                      |                        |
                      v                        v
            +-------------------+    +-------------------+
            |  Boulder.Storage  |    |  Boulder.Protocol |
            | Async SQLite WAL  |    | SpanPacketReader  |
            | Versioned SSC     |    | PacketPipeline    |
            +-------------------+    +-------------------+
                      \                        /
                       \                      /
                        v                    v
                       +----------------------+
                       |     Boulder.Sdk      |
                       | Contracts for Plugins|
                       +----------------------+
```

## Key Engineering Decisions

### 1. True Plugin Hot-Reload without Windows File Locks
- Each plugin runs inside its own `PluginLoadContext : AssemblyLoadContext(isCollectible: true)`.
- Assemblies (and `.pdb` symbols) are read into byte buffers and loaded via `LoadFromStream`, so the `.dll` on disk is **never locked**.
- Every command, event subscription, and packet middleware registered through `IPluginContext` is tagged with the plugin's `OwnerId`. On unload or hot-reload, Boulder disables the plugin, removes all owned registrations, disposes its isolated DI `ServiceProvider`, unloads the ALC, and verifies GC collection via a `WeakReference`.

### 2. Zero-Allocation Packet Pipeline & Firewall
- `OTAPI.Hooks.MessageBuffer.GetData` passes a slice (`ReadOnlySpan<byte>`) of `MessageBuffer.readBuffer` straight into `PacketPipeline.Execute`.
- `PacketFirewallMiddleware` runs at priority `-1000` with fixed-size per-slot structs (`ClientBucket[256]`) — zero per-packet heap allocations. It enforces global packet/s caps, TileEdit/Liquid spam caps, Projectile spam caps, max payload size, and automatic kick thresholds.

### 3. O(1) Spatial Region Index
- Worlds are partitioned into 32×32 tile chunks (`tileX >> 5`, `tileY >> 5`) packed into 64-bit chunk keys inside a `ReaderWriterLockSlim`-protected dictionary.
- Every `TileEdit` hits only the exact chunk bucket for that coordinate, sorts overlapping regions by descending `Priority`, and enforces owner/member/group/bypass rules in constant time.

### 4. Non-Blocking Async SQLite WAL & Transactional SSC
- All database connections run with `PRAGMA journal_mode = WAL`, `synchronous = NORMAL`, `foreign_keys = ON`, and `busy_timeout = 5000`.
- Reads run concurrently off the main game thread; writes serialize cleanly through an async `SemaphoreSlim` transaction gate so the 60 TPS game loop never stalls on disk I/O.
- `SscRepository.SaveTransactionalAsync` atomically bumps the character version, updates `ssc_characters`, archives a full snapshot in `ssc_history`, and prunes older snapshots — enabling instant rollback via `/ssc rollback <account> <version>`.
