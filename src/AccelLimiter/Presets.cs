using System;
using System.Collections.Generic;

namespace AstarioMods.AccelLimiter;

/// <summary>A named set of target accelerations (m/s²) per seat direction (Common.Ship.Forward…Left); null = free.</summary>
internal sealed class Preset
{
    public string Name { get; set; } = "Preset";
    public double?[] Targets { get; set; } = new double?[6];

    /// <summary>
    /// Engine priority, first used first: thruster kinds ("Ion", "Combustion", "Monopropellant"). A direction's thrust
    /// comes from the first kind, then the next makes up what it can't give, and so on. Kinds not listed come after,
    /// in <see cref="DefaultOrder"/>.
    /// </summary>
    public List<string> Order { get; set; } = new(DefaultOrder);

    public static readonly string[] DefaultOrder = { "Ion", "Combustion", "Monopropellant" };

    /// <summary>The order with every kind in <paramref name="kinds"/> placed (unlisted ones appended).</summary>
    public List<string> OrderFor(IEnumerable<string> kinds)
    {
        var order = new List<string>(Order);
        foreach (var k in DefaultOrder) if (!order.Contains(k)) order.Add(k);
        var extra = new List<string>();
        foreach (var k in kinds) if (!order.Contains(k)) extra.Add(k);
        extra.Sort(StringComparer.Ordinal);
        order.AddRange(extra);
        return order;
    }

    /// <summary>Swap two kinds in the order (adding any that weren't listed yet).</summary>
    public void Swap(string a, string b)
    {
        var order = OrderFor(new[] { a, b });
        int i = order.IndexOf(a), j = order.IndexOf(b);
        (order[i], order[j]) = (order[j], order[i]);
        Order = order;
    }

    public Preset Copy(string name) => new()
    {
        Name = name,
        Targets = (double?[])Targets.Clone(),
        Order = new List<string>(Order),
    };
}

/// <summary>The presets of one pilot seat (cockpit).</summary>
internal sealed class SeatPresets
{
    public string Active { get; set; } = "";
    public List<Preset> Presets { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public Preset? ActivePreset => Presets.Find(p => p.Name == Active) ?? (Presets.Count > 0 ? Presets[0] : null);

    public string UniqueName(string wanted, Preset? except = null)
    {
        wanted = string.IsNullOrWhiteSpace(wanted) ? "Preset" : wanted.Trim();
        string name = wanted;
        for (int n = 2; Presets.Exists(p => p != except && p.Name == name); n++) name = $"{wanted} {n}";
        return name;
    }
}

/// <summary>
/// Presets per pilot seat, kept with the save game (Common.BlockData, key <see cref="Key"/>): they load with the save,
/// are written when the game saves, follow the cockpit if the ship splits or docks for good, and go when it does.
/// </summary>
internal sealed class PresetStore
{
    public const double G = 9.80665;
    public const string Key = AccelLimiterPlugin.Guid;

    private readonly Common.BlockData<SeatPresets> _data = new(Key) { Fixup = Fix };

    /// <summary>Called when a save is loaded (or left) with a new set of presets.</summary>
    public event Action? Reloaded
    {
        add => _data.Reloaded += value;
        remove => _data.Reloaded -= value;
    }

    /// <summary>The seat's presets; a seat used for the first time gets the defaults.</summary>
    public SeatPresets ForSeat(Entities.Constructs.Block seat) => _data.GetOrCreate(seat, () =>
    {
        var s = new SeatPresets { Presets = Defaults() };
        s.Active = s.Presets[0].Name;
        return s;
    });

    private static List<Preset> Defaults()
    {
        var cruise = new Preset { Name = "Cruise 1 g fwd" };
        cruise.Targets[Common.Ship.Forward] = G;
        return new List<Preset> { Uniform("Gentle 0.5 g", 0.5 * G), Uniform("Docking 0.2 m/s²", 0.2), cruise };
    }

    private static Preset Uniform(string name, double a)
    {
        var p = new Preset { Name = name };
        for (int i = 0; i < 6; i++) p.Targets[i] = a;
        return p;
    }

    private static void Fix(SeatPresets s)
    {
        s.Presets ??= new();
        foreach (var p in s.Presets)
        {
            var t = p.Targets ?? new double?[6];
            if (t.Length != 6) Array.Resize(ref t, 6);
            p.Targets = t;
            p.Order ??= new List<string>(Preset.DefaultOrder);
        }
        if (s.Presets.Count == 0) s.Presets = Defaults();
    }
}
