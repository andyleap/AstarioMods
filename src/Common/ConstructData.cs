using System;
using System.Collections.Generic;
using Engine;
using Entities.Constructs;

namespace AstarioMods.Common;

/// <summary>
/// Per-construct mod data kept with the save game (built on <see cref="SaveData"/>), cleaned up automatically: on each
/// game save, entries whose construct is no longer in the world (scrapped, destroyed, merged away) are dropped.
///
/// Why that test is safe (2026-12-15 build): <c>Engine.World._entities</c> holds every entity of the save, asleep or
/// far away included (only <c>_tickingEntities</c> is a subset), the save writes exactly those, and UIDs come from a
/// counter that only goes up (<c>World._lastUID</c>), so they are never reused. Entries are keyed by Construct.UID,
/// which stays the same across save/load.
///
/// MAIN THREAD ONLY.
/// </summary>
public sealed class ConstructData<T> where T : class
{
    /// <summary>One construct's data as stored in the save; <see cref="Name"/> only makes the file readable.</summary>
    public sealed class Entry
    {
        public ulong Construct { get; set; }
        public string Name { get; set; } = "";
        public T? Data { get; set; }
    }

    public sealed class Doc
    {
        public List<Entry> Constructs { get; set; } = new();
    }

    private readonly string _key;
    private readonly Dictionary<ulong, Entry> _entries = new();

    /// <summary>A save was loaded (or left): all data was replaced.</summary>
    public event Action? Reloaded;

    /// <summary>Normalise loaded data (fill in fields added in later versions, etc.).</summary>
    public Action<T>? Fixup { get; set; }

    /// <param name="key">SaveData key, e.g. the mod's guid (one ConstructData per key).</param>
    public ConstructData(string key)
    {
        _key = key;
        SaveData.Register<Doc>(key, Save, Load);
    }

    public int Count => _entries.Count;

    public T? Get(ulong uid) => _entries.TryGetValue(uid, out var e) ? e.Data : null;

    public T? Get(Construct c) => Get(c.UID);

    /// <summary>The construct's data, made with <paramref name="create"/> the first time.</summary>
    public T GetOrCreate(Construct c, Func<T> create)
    {
        if (!_entries.TryGetValue(c.UID, out var e) || e.Data == null)
        {
            e = new Entry { Construct = c.UID, Data = create() };
            _entries[c.UID] = e;
        }
        e.Name = Ship.NameOf(c);
        return e.Data!;
    }

    public void Set(Construct c, T? data)
    {
        if (data == null) { _entries.Remove(c.UID); return; }
        _entries[c.UID] = new Entry { Construct = c.UID, Name = Ship.NameOf(c), Data = data };
    }

    public bool Remove(ulong uid) => _entries.Remove(uid);

    public IEnumerable<(ulong uid, string name, T data)> All()
    {
        foreach (var e in _entries.Values) if (e.Data != null) yield return (e.Construct, e.Name, e.Data);
    }

    private Doc? Save()
    {
        Prune();
        if (_entries.Count == 0) return null;
        var doc = new Doc();
        foreach (var e in _entries.Values) if (e.Data != null) doc.Constructs.Add(e);
        return doc;
    }

    private void Load(Doc? doc)
    {
        _entries.Clear();
        foreach (var e in doc?.Constructs ?? new())
        {
            if (e?.Data == null) continue;
            try { Fixup?.Invoke(e.Data); }
            catch (Exception ex) { ModHost.ReportError($"{_key} fixup", ex); }
            _entries[e.Construct] = e;
        }
        Reloaded?.Invoke();
    }

    /// <summary>Drop entries whose construct is no longer in the world. Done on every save.</summary>
    public int Prune()
    {
        World? world;
        try { world = Core.Game.World; } catch { return 0; }
        if (world == null || _entries.Count == 0) return 0;
        try { if (world._entities == null || world._entities.Count == 0) return 0; } // not a world we can judge by
        catch { return 0; }

        List<ulong>? gone = null;
        foreach (var uid in _entries.Keys)
        {
            bool alive;
            try { alive = world.TryGet(uid, out Entity e) && e != null && e.TryCast<Construct>() != null; }
            catch { alive = true; } // can't tell: keep
            if (!alive) (gone ??= new()).Add(uid);
        }
        if (gone == null) return 0;
        foreach (var uid in gone) _entries.Remove(uid);
        CommonPlugin.Log.LogInfo($"{_key}: dropped data of {gone.Count} construct(s) no longer in the world");
        return gone.Count;
    }
}
