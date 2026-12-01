# ADR-002: Plugin-First Architecture, Manifest Lifecycle, and Collectible ALC Hot-Reload

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

TShock embeds permissions, authentication, moderation, regions, and admin commands into a monolithic core, and loads plugins via non-collectible `Assembly.Load` with no dependency ordering, manifest validation, or safe runtime unloading.

## Decision

1. Model Boulder as a minimal plugin-first runtime host. Official gameplay/admin systems (`Boulder.WelcomePlugin`, `Boulder.Permissions`, `Boulder.Moderation`, `Boulder.Protection`, `Boulder.HappinessRemoval`) are shipped as independent plugins built exclusively against `Boulder.Sdk`.
2. Enforce a formal plugin lifecycle: `Discovered -> Validated -> DependenciesResolved -> Loaded -> Initialized -> Enabled -> Disabled -> Unloaded`.
3. Support structured `plugin.json` manifests (schema `v1.0`) with topological dependency sorting (Kahn's algorithm), circular-dependency rejection, conflict detection, API version verification, and isolated failure containment.
4. Load plugin assemblies from shadow-copied `MemoryStream` bytes into collectible `AssemblyLoadContext(isCollectible: true)` instances so Windows never locks `.dll` files on disk, while auto-unregistering all commands, events, packet middlewares, scheduled timers, and cross-plugin services on unload.

## Consequences

- **Positive:** Plugins can be replaced, removed, or hot-reloaded without restarting the server; one broken plugin never brings down the host.
- **Honest Security & Hot-Reload Limit:** In-process C# plugins execute as trusted code. Hot-reload cannot safely unload plugins that leak static references into third-party runtime detours or hold unmanaged handles; Boulder reports ALC collection status (`WeakReference`) as a leak diagnostic.
