using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Boulder.Benchmarking;
using Boulder.Hooking;
using Boulder.Sdk.Events;
using Boulder.Sdk.Gameplay;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.EventLab;

/// <summary>Overhead measured on the real engine, on the game thread, with repeated rounds.</summary>
public sealed partial class LabPlugin
{
    private long _benchSink;
    private delegate int CountDelegate(int type);

    private sealed class PassiveAi : INpcAiProvider, ICombatRuleProvider
    {
        public bool AppliesTo(int npcType, int aiStyle) => true;
        public void UpdateAi(NpcAiContext context) { }
        public void EvaluateDamage(CombatDamageContext context) { }
    }

    private async Task RunBenchSuiteAsync()
    {
        var results = new List<Measurement>();
        async Task Add(string group, string name, int operations, Action<int> batch) =>
            results.Add(await Game(() => Measure.Run(group, name, operations, batch)));

        (int x, int y, int npcIndex) = await Game(() =>
        {
            int index = NPC.NewNPC(new EntitySource_WorldEvent(), Main.spawnTileX * 16, (Main.spawnTileY - 30) * 16, NPCID.Zombie);
            return (Main.spawnTileX, Main.spawnTileY + 5, index);
        });
        var world = _context.Server.World!;

        await Add("direct engine vs abstraction", "read tile type: Main.tile[x,y].type", 200_000, n =>
        {
            for (int i = 0; i < n; i++) _benchSink += Main.tile[x + (i & 31), y].type;
        });
        await Add("direct engine vs abstraction", "read tile type: IGuardedTileAccess.GetTile", 200_000, n =>
        {
            for (int i = 0; i < n; i++) _benchSink += _engine.Tiles.GetTile(x + (i & 31), y)!.type;
        });
        await Add("direct engine vs abstraction", "read tile type: IWorld.GetTile snapshot", 200_000, n =>
        {
            for (int i = 0; i < n; i++) _benchSink += world.GetTile(x + (i & 31), y)!.Value.TileType;
        });
        await Add("direct engine vs abstraction", "read NPC life: Main.npc[i].life", 200_000, n =>
        {
            for (int i = 0; i < n; i++) _benchSink += Main.npc[npcIndex].life;
        });
        await Add("direct engine vs abstraction", "read NPC life: IWorld.GetNpc(i).Life", 200_000, n =>
        {
            for (int i = 0; i < n; i++) _benchSink += world.GetNpc(npcIndex)!.Life;
        });

        // Real engine method under every hook kind.
        MethodInfo count = typeof(NPC).GetMethod("CountNPCS", new[] { typeof(int) })!;
        Action<int> callCount = n =>
        {
            for (int i = 0; i < n; i++) _benchSink += NPC.CountNPCS(NPCID.Zombie);
        };
        const int CountOps = 20_000;
        await Add("hooks on NPC.CountNPCS", "unhooked (baseline)", CountOps, callCount);
        using (_hooks.AddOnHook("bench", count, new Func<CountDelegate, int, int>((orig, type) => orig(type))))
            await Add("hooks on NPC.CountNPCS", "RuntimeDetour calling orig", CountOps, callCount);
        using (_hooks.AddPrefix("bench", count, _ => { }))
            await Add("hooks on NPC.CountNPCS", "managed prefix", CountOps, callCount);
        using (_hooks.AddILHook("bench", count, il =>
        {
            var cursor = new ILCursor(il);
            while (cursor.TryGotoNext(MoveType.Before, i => i.OpCode == OpCodes.Ret))
            {
                cursor.Emit(OpCodes.Ldc_I4_0);
                cursor.Emit(OpCodes.Add);
                cursor.Index++;
            }
        }))
            await Add("hooks on NPC.CountNPCS", "IL hook (two inlined instructions)", CountOps, callCount);
        await Add("hooks on NPC.CountNPCS", "after all hooks were disposed", CountOps, callCount);

        // Gameplay paths: no plugin, then a subscriber, then a rule provider.
        Action<int> runAi = n =>
        {
            NPC npc = Main.npc[npcIndex];
            for (int i = 0; i < n; i++)
            {
                npc.active = true;
                npc.life = npc.lifeMax;
                npc.AI();
            }
        };
        Action<int> strike = n =>
        {
            NPC npc = Main.npc[npcIndex];
            for (int i = 0; i < n; i++)
            {
                npc.active = true;
                npc.life = npc.lifeMax = 1_000_000;
                npc.StrikeNPC(1, 0f, 0);
            }
        };
        await Add("gameplay path: NPC.AI (zombie)", "no subscriber or provider (no detour)", 2_000, runAi);
        await Add("gameplay path: NPC.StrikeNPC", "no subscriber or rule (no detour)", 2_000, strike);

        _context.Subscribe<NpcAiUpdateEvent>(_ => _benchSink++);
        _context.Subscribe<NpcHurtEvent>(_ => _benchSink++);
        await Add("gameplay path: NPC.AI (zombie)", "one NpcAiUpdateEvent subscriber", 2_000, runAi);
        await Add("gameplay path: NPC.StrikeNPC", "one NpcHurtEvent subscriber", 2_000, strike);

        var passive = new PassiveAi();
        _context.GameplayRules!.RegisterNpcAiProvider(Metadata.Id, passive);
        _context.GameplayRules.RegisterCombatRule(Metadata.Id, passive);
        await Add("gameplay path: NPC.AI (zombie)", "subscriber plus one AI provider", 2_000, runAi);
        await Add("gameplay path: NPC.StrikeNPC", "subscriber plus one combat rule", 2_000, strike);

        // Same measurements again with the six example plugins loaded (they sit outside the plugins folder).
        string examples = Path.Combine(AppContext.BaseDirectory, "examples-off");
        int loaded = 0;
        if (Directory.Exists(examples))
        {
            foreach (string dll in Directory.EnumerateFiles(examples, "Boulder.Example.*.dll", SearchOption.AllDirectories))
            {
                loaded += (await Command($"bplugins load \"{dll}\"")).Contains("Loaded plugin") ? 1 : 0;
            }
        }

        Record("bench", "six example plugins loaded for the comparison", loaded == 6, $"{loaded} loaded");
        await Add("with six example plugins", "NPC.AI (zombie) with all six examples loaded", 2_000, runAi);
        await Add("with six example plugins", "NPC.StrikeNPC with all six examples loaded", 2_000, strike);
        await Add("with six example plugins", "NPC.CountNPCS with the example detours loaded", CountOps, callCount);

        var report = new
        {
            machine = new
            {
                os = RuntimeInformation.OSDescription,
                runtime = RuntimeInformation.FrameworkDescription,
                logicalProcessors = Environment.ProcessorCount,
                terraria = Main.versionNumber
            },
            results
        };
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(_output)!, $"bench-engine-{Main.versionNumber.TrimStart('v')}.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Record("bench", "engine measurements written", results.Count >= 16, $"{results.Count} measurements of {Measure.Rounds} rounds");
    }
}
