using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using HarmonyLib;

namespace AstarioMods.Common;

/// <summary>
/// Mod data that belongs to a save game: each mod registers a key and gets its data back when that save is loaded,
/// and writes it whenever the game saves (autosave, Escape-menu save, save on exit).
///
/// Stored as <c>astariomods.json</c> inside the save's folder (<c>Core.Game.CurrentPath</c>), next to the game's own
/// files, so it is copied, moved and deleted with the save. Facts (2026-12-15 build): a save is a folder of json files
/// that <c>Serialization.StandardSerializer.Write</c> overwrites one by one with File.WriteAllText (nothing else in the
/// folder is touched); every save goes through <c>Core.Game.SaveGame</c> (Game.Tick autosave, EscapeMenu.OnSave/OnExit).
///
/// Data of mods that aren't installed is kept as it was. Changes made after the last save are lost if the game isn't
/// saved, like everything else in the world. MAIN THREAD ONLY.
/// </summary>
public static class SaveData
{
    public const string FileName = "astariomods.json";

    private sealed class Entry
    {
        public Type Type = null!;
        public Func<object?> Save = null!;
        public Action<object?> Load = null!;
    }

    private sealed class FileDoc
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, JsonElement> Mods { get; set; } = new();
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private static readonly Dictionary<string, Entry> _mods = new();
    /// <summary>What the file held for every key, including mods that aren't installed.</summary>
    private static Dictionary<string, JsonElement> _raw = new();
    private static string? _loadedFrom;

    /// <summary>The save folder the current data belongs to (null: no game, or a multiplayer client).</summary>
    public static string? CurrentSave => _loadedFrom;

    /// <summary>
    /// Keep <typeparamref name="T"/> with the save under <paramref name="key"/> (use the mod's guid).
    /// <paramref name="load"/> gets the saved value when a save is loaded, or null (new game, or a save from before the
    /// mod): reset to defaults then. <paramref name="save"/> is called on every game save. T is (de)serialized with
    /// System.Text.Json (camelCase), so give it public get/set properties.
    /// </summary>
    public static void Register<T>(string key, Func<T?> save, Action<T?> load) where T : class
    {
        _mods[key] = new Entry { Type = typeof(T), Save = () => save(), Load = o => load(o as T) };
        if (_loadedFrom != null) Deliver(key, _mods[key]); // registered late: catch up
    }

    internal static void Install(Harmony h)
    {
        try
        {
            var m = AccessTools.Method(typeof(Core.Game), nameof(Core.Game.SaveGame));
            if (m == null) { CommonPlugin.Log.LogWarning("save data: Core.Game.SaveGame not found; mod data won't be saved"); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(SaveData), nameof(SaveGamePrefix)));
        }
        catch (Exception e) { CommonPlugin.Log.LogWarning($"save data: couldn't patch Core.Game.SaveGame: {e.Message}"); }
    }

    private static string? GamePath()
    {
        try { return Core.Game.CurrentPath; }
        catch { return null; }
    }

    /// <summary>Called by ModHost while in a game: (re)load when the save folder changes.</summary>
    internal static void Poll()
    {
        var path = GamePath();
        if (string.IsNullOrEmpty(path)) path = null;
        if (path == _loadedFrom) return;
        Load(path);
    }

    /// <summary>Leaving the game: forget the data (mods get null).</summary>
    internal static void Clear()
    {
        if (_loadedFrom == null && _raw.Count == 0) return;
        _loadedFrom = null;
        _raw = new();
        foreach (var (key, e) in _mods) Deliver(key, e);
    }

    private static void Load(string? folder)
    {
        _loadedFrom = folder;
        _raw = new();
        if (folder != null)
        {
            var file = Path.Combine(folder, FileName);
            try
            {
                if (File.Exists(file))
                {
                    var doc = JsonSerializer.Deserialize<FileDoc>(File.ReadAllText(file), Json);
                    if (doc?.Mods != null) _raw = doc.Mods;
                }
                CommonPlugin.Log.LogInfo($"save data: {_raw.Count} mod section(s) from {file}");
            }
            catch (Exception e) { CommonPlugin.Log.LogError($"save data: can't read {file}: {e.Message}"); }
        }
        foreach (var (key, e) in _mods) Deliver(key, e);
    }

    private static void Deliver(string key, Entry e)
    {
        object? value = null;
        try
        {
            if (_raw.TryGetValue(key, out var el)) value = el.Deserialize(e.Type, Json);
        }
        catch (Exception ex) { CommonPlugin.Log.LogError($"save data: '{key}' unreadable, using defaults: {ex.Message}"); }
        try { e.Load(value); }
        catch (Exception ex) { ModHost.ReportError($"save data load {key}", ex); }
    }

    private static void SaveGamePrefix()
    {
        try { Write(); }
        catch (Exception e) { ModHost.ReportError("save data", e); }
    }

    private static void Write()
    {
        var folder = GamePath();
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return; // e.g. a multiplayer client
        if (folder != _loadedFrom) Load(folder); // first save of a new game: start from what's there (nothing)

        var doc = new FileDoc { Mods = new Dictionary<string, JsonElement>(_raw) };
        foreach (var (key, e) in _mods)
        {
            try
            {
                var v = e.Save();
                if (v == null) doc.Mods.Remove(key);
                else doc.Mods[key] = JsonSerializer.SerializeToElement(v, e.Type, Json);
            }
            catch (Exception ex) { ModHost.ReportError($"save data save {key}", ex); }
        }
        _raw = doc.Mods;
        if (doc.Mods.Count == 0 && !File.Exists(Path.Combine(folder, FileName))) return;

        var file = Path.Combine(folder, FileName);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(doc, Json));
        File.Move(tmp, file, overwrite: true);
    }
}
