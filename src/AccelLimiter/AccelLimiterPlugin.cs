using AstarioMods.Common;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;

namespace AstarioMods.AccelLimiter;

/// <summary>
/// Acceleration limiter: pick a target acceleration per direction (in presets, per ship) and the mod keeps the thrust
/// limiters set so that full input gives that acceleration, whatever the ship and its docked stack weigh, using the
/// engine kinds in the preset's priority order.
/// </summary>
[BepInPlugin(Guid, "Astario Accel Limiter", Version)]
[BepInDependency(CommonPlugin.Guid)]
public class AccelLimiterPlugin : BasePlugin
{
    public const string Guid = "astariomods.accellimiter";
    public const string Version = "0.1.0";

    internal static new ManualLogSource Log = null!;

    // two chevrons (accelerating) held under a bar (the limit)
    private static readonly Icon ToolbarIcon = new(
        new float[] { 5, 4, 19, 4 },
        new float[] { 5, 14, 12, 8.5f, 19, 14 },
        new float[] { 5, 21, 12, 15.5f, 19, 21 });

    internal ConfigEntry<bool> Enabled = null!;
    internal ConfigEntry<bool> UseG = null!;
    internal ConfigEntry<bool> Compact = null!;
    internal ConfigEntry<bool> ShowCraftAxes = null!;
    internal ConfigEntry<ThrustBasis> Basis = null!;
    internal PresetStore Presets = null!;
    internal Limiter Limiter = null!;

    public override void Load()
    {
        Log = base.Log;

        Enabled = Config.Bind("General", "Enabled", false, "Limit acceleration to the active preset.");
        UseG = Config.Bind("Display", "UseG", false, "Show and enter accelerations in g instead of m/s².");
        Compact = Config.Bind("Display", "Compact", false, "Show the window as a small preset picker.");
        ShowCraftAxes = Config.Bind("Display", "ShowCraftAxes", false, "Show the construct axes (+X…-Z) behind each seat direction.");
        Basis = Config.Bind("Control", "ThrustBasis", ThrustBasis.Available,
            "Available: thrust the engines can give now (fuel/power supply). Nominal: the engines' rated thrust.");

        Presets = new PresetStore();

        Limiter = new Limiter(this);
        Enabled.SettingChanged += (_, _) => Limiter.Poke();
        Basis.SettingChanged += (_, _) => Limiter.Poke();
        Presets.Reloaded += Limiter.Poke;

        var harmony = new HarmonyLib.Harmony(Guid);
        SavePatch.Install(harmony);

        ModHost.Register(Limiter);
        var window = new LimiterWindow(this).Window;
        Toolbar.AddWindow(window, "Accel", "Acceleration limiter", ToolbarIcon);
    }
}
