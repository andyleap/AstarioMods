using System;
using System.Collections.Generic;
using Engine;
using Entities.Constructs;
using HarmonyLib;

namespace AstarioMods.Common;

/// <summary>
/// Per-block mod data (e.g. presets on a cockpit), kept with the save game (built on <see cref="SaveData"/>).
///
/// Blocks have no UID; a block is (construct UID, grid position), checked against its block type id. Facts
/// (2026-12-15 build): a block's position in its construct never changes; blocks only change construct through
/// <c>Block.Migrate(destination)</c>, called by <c>Construct.TrySplit</c> (a ship breaking in two) and
/// <c>Construct.Merge</c>. A patch on Migrate moves the data to the new block, so it follows the block.
///
/// On every game save, entries are dropped whose construct is gone, or whose position no longer holds a block of the
/// same type (removed, destroyed, replaced by something else). Not carried into blueprints.
/// MAIN THREAD ONLY.
/// </summary>
public sealed class BlockData<T> where T : class
{
    /// <summary>One block's data as stored in the save. <see cref="Name"/> (the construct's) only makes the file readable.</summary>
    public sealed class Entry
    {
        public ulong Construct { get; set; }
        public int[] Pos { get; set; } = new int[3];
        public string Block { get; set; } = "";
        public string Name { get; set; } = "";
        public T? Data { get; set; }
    }

    public sealed class Doc
    {
        public List<Entry> Blocks { get; set; } = new();
    }

    private readonly string _key;
    private readonly Dictionary<(ulong c, int x, int y, int z), Entry> _entries = new();

    /// <summary>A save was loaded (or left): all data was replaced.</summary>
    public event Action? Reloaded;

    /// <summary>Normalise loaded data (fill in fields added in later versions, etc.).</summary>
    public Action<T>? Fixup { get; set; }

    /// <param name="key">SaveData key, e.g. the mod's guid (one store per key).</param>
    public BlockData(string key)
    {
        _key = key;
        SaveData.Register<Doc>(key, Save, Load);
        BlockData.Track(Migrated);
    }

    public int Count => _entries.Count;

    private static (ulong, int, int, int) KeyOf(Block b)
    {
        var p = b.position;
        return (b.construct.UID, p.x, p.y, p.z);
    }

    private static string TypeOf(Block b)
    {
        try { return b.id?.id ?? ""; } catch { return ""; }
    }

    public T? Get(Block b) => _entries.TryGetValue(KeyOf(b), out var e) && e.Block == TypeOf(b) ? e.Data : null;

    /// <summary>The block's data, made with <paramref name="create"/> the first time (or if the block was replaced).</summary>
    public T GetOrCreate(Block b, Func<T> create)
    {
        var k = KeyOf(b);
        string type = TypeOf(b);
        if (!_entries.TryGetValue(k, out var e) || e.Data == null || e.Block != type)
        {
            e = new Entry { Construct = k.Item1, Pos = new[] { k.Item2, k.Item3, k.Item4 }, Block = type, Data = create() };
            _entries[k] = e;
        }
        e.Name = Ship.NameOf(b.construct);
        return e.Data!;
    }

    public void Set(Block b, T? data)
    {
        var k = KeyOf(b);
        if (data == null) { _entries.Remove(k); return; }
        _entries[k] = new Entry
        {
            Construct = k.Item1, Pos = new[] { k.Item2, k.Item3, k.Item4 }, Block = TypeOf(b), Name = Ship.NameOf(b.construct), Data = data,
        };
    }

    public bool Remove(Block b) => _entries.Remove(KeyOf(b));

    /// <summary>Every entry: construct UID, block position, block type id, data.</summary>
    public IEnumerable<(ulong construct, int[] pos, string block, T data)> All()
    {
        foreach (var e in _entries.Values) if (e.Data != null) yield return (e.Construct, e.Pos, e.Block, e.Data);
    }

    private void Migrated(Block from, Block to)
    {
        var k = KeyOf(from);
        if (!_entries.TryGetValue(k, out var e)) return;
        _entries.Remove(k);
        var nk = KeyOf(to);
        e.Construct = nk.Item1;
        e.Pos = new[] { nk.Item2, nk.Item3, nk.Item4 };
        e.Name = Ship.NameOf(to.construct);
        _entries[nk] = e;
    }

    private Doc? Save()
    {
        Prune();
        if (_entries.Count == 0) return null;
        var doc = new Doc();
        foreach (var e in _entries.Values) if (e.Data != null) doc.Blocks.Add(e);
        return doc;
    }

    private void Load(Doc? doc)
    {
        _entries.Clear();
        foreach (var e in doc?.Blocks ?? new())
        {
            if (e?.Data == null || e.Pos == null || e.Pos.Length != 3) continue;
            try { Fixup?.Invoke(e.Data); }
            catch (Exception ex) { ModHost.ReportError($"{_key} fixup", ex); }
            _entries[(e.Construct, e.Pos[0], e.Pos[1], e.Pos[2])] = e;
        }
        Reloaded?.Invoke();
    }

    /// <summary>Drop entries whose block is gone (construct gone, or no block of that type at that position). Done on every save.</summary>
    public int Prune()
    {
        World? world;
        try { world = Core.Game.World; } catch { return 0; }
        if (world == null || _entries.Count == 0) return 0;
        try { if (world._entities == null || world._entities.Count == 0) return 0; }
        catch { return 0; }

        List<(ulong, int, int, int)>? gone = null;
        foreach (var (k, e) in _entries)
        {
            bool alive;
            try
            {
                alive = false;
                if (world.TryGet(k.c, out Entity ent) && ent?.TryCast<Construct>() is { } c
                    && c.TryGetBlock(new Int3 { x = k.x, y = k.y, z = k.z }, out var b) && b != null)
                {
                    var p = b.position;
                    alive = p.x == k.x && p.y == k.y && p.z == k.z && TypeOf(b) == e.Block;
                }
            }
            catch { alive = true; } // can't tell: keep
            if (!alive) (gone ??= new()).Add(k);
        }
        if (gone == null) return 0;
        foreach (var k in gone) _entries.Remove(k);
        CommonPlugin.Log.LogInfo($"{_key}: dropped data of {gone.Count} block(s) no longer in the world");
        return gone.Count;
    }
}

/// <summary>Moves every <see cref="BlockData{T}"/> entry along when a block changes construct.</summary>
public static class BlockData
{
    private static readonly List<Action<Block, Block>> _stores = new();

    internal static void Track(Action<Block, Block> migrated) => _stores.Add(migrated);

    internal static void Install(Harmony h)
    {
        try
        {
            var m = AccessTools.Method(typeof(Block), nameof(Block.Migrate));
            if (m == null) { CommonPlugin.Log.LogWarning("block data: Block.Migrate not found; block data won't follow splits/merges"); return; }
            h.Patch(m, postfix: new HarmonyMethod(typeof(BlockData), nameof(MigratePostfix)));
        }
        catch (Exception e) { CommonPlugin.Log.LogWarning($"block data: couldn't patch Block.Migrate: {e.Message}"); }
    }

    private static void MigratePostfix(Block __instance, Block __0)
    {
        if (_stores.Count == 0 || __instance == null || __0 == null) return;
        try
        {
            if (__instance.construct == null || __0.construct == null) return;
            foreach (var s in _stores) s(__instance, __0);
        }
        catch (Exception e) { ModHost.ReportError("block data migrate", e); }
    }
}
