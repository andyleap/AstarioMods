extern alias UnityCore;
using System;
using System.Collections.Generic;
using AstarioMods.Common;
using Content.BlockComponents;
using Entities.Constructs;
using HarmonyLib;

namespace AstarioMods.AccelLimiter;

internal enum ThrustBasis { Available, Nominal }

/// <summary>Per seat direction, for the panel.</summary>
internal sealed class DirState
{
    public int Thrusters, On;
    /// <summary>Thrust (N) of the switched-on thrusters at full input with the limiters they had before we touched them.</summary>
    public double MaxN;
    /// <summary>Target (m/s²) of the active preset, if the limiter is on and the preset sets one.</summary>
    public double? Target;
    /// <summary>Thrust (N) per engine kind, by its place in the order (<see cref="Limiter.Order"/>), as <see cref="MaxN"/>.</summary>
    public double[] RankN = Array.Empty<double>();
    /// <summary>Factor applied to the original limiters, per engine kind by rank (null = direction left alone).</summary>
    public double[]? RankRatio;
    /// <summary>Full-input thrust (N) with the mod's limiters.</summary>
    public double GivesN;
    /// <summary>Per thruster kind: (Σ ThrustLimiter now, count).</summary>
    public readonly SortedDictionary<string, (double sum, int n)> KindLimiter = new();
    /// <summary>Σ OutputThrust (N): what the game applied on the last tick.</summary>
    public double NowN;
    /// <summary>Craft directions (+X…) that make up this seat direction.</summary>
    public string Craft = "";
}

/// <summary>
/// Sets thrust limiters so that full input in each direction gives the preset's target acceleration.
///
/// Model (as of the 2026-12-15 build):
/// - force of a thruster = AvailableThrust × ThrustLimiter × input, where AvailableThrust = thrust × a supply factor
///   (combustion _capacityThrust, ion _satisfaction, plasma IgnitionCapacity, monoprop 0 when dry), not including the limiter.
/// - For a seat direction the thrust needed is target × stack mass. It is taken from the engine kinds in the preset's
///   order: kind k has F_k = Σ AvailableThrust × original limiter over its switched-on thrusters pushing that way, and
///   each of them gets original × r_k, r_k = min(1, still needed / F_k). Kinds that aren't needed get 0. Ratios the
///   pilot set between thrusters (e.g. for balance) are kept; the mod only ever lowers.
///
/// The originals are put back when a direction is freed, the limiter is switched off, the pilot leaves the ship or
/// the game, and are what saves and blueprints record (<see cref="SavePatch"/>). A thruster whose limiter is changed
/// by someone else (the game's own slider) is let go.
/// MAIN THREAD ONLY.
/// </summary>
internal sealed class Limiter : IMod
{
    public string Name => "AccelLimiter";

    private sealed class Hold
    {
        public Thruster T = null!;
        public float Original, Written;
    }

    private const double Interval = 0.2, MinRatio = 0.001, WriteEps = 1e-3, ForeignEps = 2e-3, FactorBlend = 0.4;

    public static Limiter? Instance { get; private set; }

    private readonly AccelLimiterPlugin _plugin;
    private readonly Dictionary<IntPtr, Hold> _held = new();
    private readonly object _heldLock = new();
    private readonly Dictionary<IntPtr, double> _factor = new();
    private ulong _uid;
    private bool _hasShip;
    private double _next;

    public readonly DirState[] Dirs = new DirState[6];
    public bool HasShip => _hasShip;
    public bool HasSeat { get; private set; }
    public string ShipName { get; private set; } = "";
    public double MassKg { get; private set; }
    public int StackCount { get; private set; }
    public int HeldCount { get { lock (_heldLock) return _held.Count; } }
    /// <summary>Thruster kinds on the ship.</summary>
    public readonly SortedSet<string> Kinds = new();
    /// <summary>The ship's thruster kinds in the active preset's priority order (first used first).</summary>
    public List<string> Order { get; private set; } = new();
    /// <summary>The pilot seat's presets (null when not in a seat).</summary>
    public SeatPresets? Presets { get; private set; }

    public Limiter(AccelLimiterPlugin plugin)
    {
        _plugin = plugin;
        for (int i = 0; i < 6; i++) Dirs[i] = new DirState();
        Instance = this;
    }

    /// <summary>Recompute on the next frame (after a preset or setting change).</summary>
    public void Poke() => _next = 0;

    public void Update()
    {
        double now = UnityCore::UnityEngine.Time.unscaledTimeAsDouble;
        if (now < _next) return;
        _next = now + Interval;
        Tick();
    }

    public void OnLeaveGame() => RestoreAll("left the game");

    public void OnQuit() => RestoreAll("quitting");

    // ------------------------------------------------------------------ control

    private void Tick()
    {
        var c = Ship.Focus();
        if (c == null || !c.Exists)
        {
            if (_hasShip) RestoreAll("left the ship");
            _hasShip = false;
            Presets = null;
            return;
        }
        if (!_hasShip || c.UID != _uid)
        {
            if (_hasShip) RestoreAll("changed ship");
            _uid = c.UID;
            _factor.Clear();
        }
        _hasShip = true;
        ShipName = Ship.NameOf(c);
        (MassKg, StackCount) = Ship.StackMass(c);

        var map = Ship.SeatMap();
        HasSeat = map != null;
        map ??= new[] { 0, 1, 2, 3, 4, 5 }; // no seat: show craft directions in place of seat ones
        var list = Ship.Thrusters(c);

        DropForeign(list);

        var seat = Ship.Seat();
        Presets = seat != null ? _plugin.Presets.ForSeat(seat) : null;
        var active = Presets?.ActivePreset;
        var preset = _plugin.Enabled.Value ? active : null;

        Kinds.Clear();
        foreach (var st in list) if (!st.T.WasCollected) Kinds.Add(st.Kind);
        var order = active?.OrderFor(Kinds) ?? new List<string>(Kinds);
        order.RemoveAll(k => !Kinds.Contains(k));
        Order = order;

        foreach (var d in Dirs)
        {
            d.Thrusters = d.On = 0;
            d.MaxN = d.NowN = d.GivesN = 0;
            d.RankN = new double[order.Count];
            d.RankRatio = null;
            d.Target = null;
            d.Craft = "";
            d.KindLimiter.Clear();
        }
        for (int k = 0; k < 6; k++)
        {
            var d = Dirs[map[k]];
            d.Craft = d.Craft.Length == 0 ? Ship.CraftDirNames[k] : d.Craft + " " + Ship.CraftDirNames[k];
        }

        foreach (var st in list)
        {
            var t = st.T;
            if (t.WasCollected) continue;
            var d = Dirs[map[st.Dir]];
            d.Thrusters++;
            try
            {
                d.NowN += t.OutputThrust;
                if (!t.IsSwitchedOn) continue;
                d.On++;
                double f = Available(t) * Original(t);
                d.MaxN += f;
                d.RankN[order.IndexOf(st.Kind)] += f;
            }
            catch { }
        }

        for (int i = 0; i < 6; i++)
        {
            var d = Dirs[i];
            var target = preset?.Targets[i];
            if (target is not > 0) continue;
            d.Target = target;
            d.RankRatio = new double[order.Count];
            double need = target.Value * MassKg;
            for (int k = 0; k < order.Count; k++)
            {
                double f = d.RankN[k], r;
                if (need <= 0) r = 0;
                else if (f <= 0) r = 1; // none of this kind on: leave it at full in case it comes on
                else r = Math.Clamp(need / f, MinRatio, 1);
                d.RankRatio[k] = r;
                if (f > 0) { d.GivesN += r * f; need -= r * f; }
            }
        }

        var seen = new HashSet<IntPtr>();
        foreach (var st in list)
        {
            var t = st.T;
            if (t.WasCollected) continue;
            seen.Add(t.Pointer);
            var d = Dirs[map[st.Dir]];
            try
            {
                if (d.RankRatio is { } r) Apply(t, r[order.IndexOf(st.Kind)]);
                else Release(t, restore: true);
                d.KindLimiter.TryGetValue(st.Kind, out var kl);
                d.KindLimiter[st.Kind] = (kl.sum + t.ThrustLimiter, kl.n + 1);
            }
            catch (Exception e) { ModHost.ReportError("AccelLimiter thruster", e); }
        }

        // thrusters no longer on this ship (removed, undocked with another construct): give them back
        List<Hold>? gone = null;
        lock (_heldLock)
            foreach (var h in _held.Values)
                if (!seen.Contains(h.T.Pointer)) (gone ??= new()).Add(h);
        if (gone != null) foreach (var h in gone) Release(h.T, restore: true);
    }

    /// <summary>The limiter a thruster had before the mod touched it.</summary>
    private float Original(Thruster t)
    {
        lock (_heldLock) return _held.TryGetValue(t.Pointer, out var h) ? h.Original : t.ThrustLimiter;
    }

    /// <summary>
    /// Thrust (N) at full limiter and input. The supply factor of AvailableThrust can read 0 while the engine is idle
    /// (nothing flowing yet), so the last factor seen is remembered, smoothed.
    /// </summary>
    private double Available(Thruster t)
    {
        double nominal = t.thrust;
        if (_plugin.Basis.Value == ThrustBasis.Nominal || nominal <= 0) return nominal > 0 ? nominal : t.AvailableThrust;
        double av = t.AvailableThrust;
        var p = t.Pointer;
        if (av > 0)
        {
            double f = av / nominal;
            _factor[p] = _factor.TryGetValue(p, out var prev) ? prev + FactorBlend * (f - prev) : f;
        }
        return nominal * (_factor.TryGetValue(p, out var k) ? k : 1);
    }

    private void Apply(Thruster t, double ratio)
    {
        Hold? h;
        lock (_heldLock)
        {
            if (!_held.TryGetValue(t.Pointer, out h))
            {
                h = new Hold { T = t, Original = t.ThrustLimiter };
                h.Written = h.Original;
                _held[t.Pointer] = h;
            }
        }
        float want = (float)(h.Original * ratio);
        if (Math.Abs(t.ThrustLimiter - want) > WriteEps) t.ThrustLimiter = want;
        h.Written = t.ThrustLimiter; // read back: the setter may round
    }

    private void Release(Thruster t, bool restore)
    {
        Hold? h;
        lock (_heldLock)
        {
            if (!_held.TryGetValue(t.Pointer, out h)) return;
            _held.Remove(t.Pointer);
        }
        if (!restore) return;
        try { if (!t.WasCollected) t.ThrustLimiter = h.Original; }
        catch (Exception e) { AccelLimiterPlugin.Log.LogWarning($"restoring a thrust limiter: {e.Message}"); }
    }

    /// <summary>Let go of thrusters that are gone, or whose limiter someone else changed (their value wins).</summary>
    private void DropForeign(List<ShipThruster> list)
    {
        List<(Thruster t, bool restore)>? drop = null;
        lock (_heldLock)
            foreach (var h in _held.Values)
            {
                bool collected;
                try { collected = h.T.WasCollected; } catch { collected = true; }
                if (collected) (drop ??= new()).Add((h.T, false));
                else if (Math.Abs(h.T.ThrustLimiter - h.Written) > ForeignEps) (drop ??= new()).Add((h.T, false));
            }
        if (drop == null) return;
        foreach (var (t, restore) in drop) Release(t, restore);
        AccelLimiterPlugin.Log.LogInfo($"let go of {drop.Count} thruster(s): removed, or their limiter was changed in game");
    }

    /// <summary>Put every limiter the mod changed back.</summary>
    public void RestoreAll(string why)
    {
        List<Thruster> all;
        lock (_heldLock) { all = new List<Thruster>(); foreach (var h in _held.Values) all.Add(h.T); }
        foreach (var t in all) Release(t, restore: true);
        if (all.Count > 0) AccelLimiterPlugin.Log.LogInfo($"restored {all.Count} thrust limiter(s) ({why})");
    }

    /// <summary>For <see cref="SavePatch"/>: the original limiter of a thruster the mod holds.</summary>
    public bool TryOriginal(IntPtr thruster, out float original)
    {
        lock (_heldLock)
        {
            if (_held.TryGetValue(thruster, out var h)) { original = h.Original; return true; }
        }
        original = 0;
        return false;
    }
}

/// <summary>
/// Saves and blueprints record the limiter the pilot set, not the mod's: while a thruster's state or blueprint data
/// is written, its limiter field holds the original. (Thruster subclasses implement ISerialized.GetStateData; the
/// base class IBlueprintData.GetBlueprintData. The field is set directly: no setter side effects.)
/// </summary>
internal static class SavePatch
{
    public static void Install(Harmony h)
    {
        var targets = new List<(Type type, string method)>
        {
            (typeof(ThrusterCombustion), "Serialization_ISerialized_GetStateData"),
            (typeof(ThrusterIon), "Serialization_ISerialized_GetStateData"),
            (typeof(ThrusterMonopropellant), "Serialization_ISerialized_GetStateData"),
            (typeof(ThrusterPlasma), "Serialization_ISerialized_GetStateData"),
            (typeof(Thruster), "Modules_Blueprints_IBlueprintData_GetBlueprintData"),
        };
        int n = 0;
        foreach (var (type, name) in targets)
        {
            try
            {
                var m = AccessTools.Method(type, name);
                if (m == null) { AccelLimiterPlugin.Log.LogWarning($"save patch: {type.Name}.{name} not found"); continue; }
                h.Patch(m, prefix: new HarmonyMethod(typeof(SavePatch), nameof(Prefix)), postfix: new HarmonyMethod(typeof(SavePatch), nameof(Postfix)));
                n++;
            }
            catch (Exception e) { AccelLimiterPlugin.Log.LogWarning($"save patch: {type.Name}.{name}: {e.Message}"); }
        }
        AccelLimiterPlugin.Log.LogInfo($"save patch: {n}/{targets.Count} methods patched (saves keep the pilot's limiters)");
    }

    private static void Prefix(Thruster __instance, out float __state)
    {
        __state = float.NaN;
        try
        {
            var lim = Limiter.Instance;
            if (lim == null || !lim.TryOriginal(__instance.Pointer, out var original)) return;
            __state = __instance._thrustLimiter;
            __instance._thrustLimiter = original;
        }
        catch { }
    }

    private static void Postfix(Thruster __instance, float __state)
    {
        if (float.IsNaN(__state)) return;
        try { __instance._thrustLimiter = __state; }
        catch { }
    }
}
