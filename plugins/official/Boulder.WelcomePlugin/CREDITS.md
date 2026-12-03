# Credits & Attribution — Boulder.WelcomePlugin

## Original Work
- **Plugin Name:** Boulder Welcome (`Boulder.WelcomePlugin`)
- **Original Creator(s):** Boulder Team
- **Upstream Repository:** [KiyroPrower/Boulder](https://github.com/KiyroPrower/Boulder) (`plugins/official/Boulder.WelcomePlugin`)
- **Version:** `1.0.0`
- **License:** First-party Boulder plugin (see `docs/architecture/LICENSES.md` for Boulder distribution and GPL-3.0 compatibility terms)

## Boulder API 2.0 Implementation & Release Status
- **Default Release Bundle Status:** First-party default plugin — the **ONLY** plugin bundled in default Boulder server releases (`Boulder-v<Version>-Terraria-1.4.6.1-net10.zip`).
- Pure Boulder API 2.0 Layer 1 implementation (`BoulderPluginBase`, zero OTAPI or TShock dependencies) targeting `Boulder.Sdk`.
- Persists server-wide join counts in isolated async SQLite WAL storage (`IPluginStorage` key `total_joins`) and loads typed configuration (`WelcomeConfig`).
- Exposes the cross-plugin `IWelcomeService` via `IPluginContext.ExposeService<IWelcomeService>(this)` and greets players on `PlayerJoinedEvent`.
- Registers `/welcome` (manifest permission `boulder.welcome.use`).
