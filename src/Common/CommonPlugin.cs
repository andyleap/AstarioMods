using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;

namespace AstarioMods.Common;

/// <summary>
/// Shared infrastructure for the Astario mods: the toolbar, windows, input gate, per-save mod data and ship helpers. It changes nothing
/// in the game by itself. Mods depend on it with <c>[BepInDependency(CommonPlugin.Guid)]</c>.
/// </summary>
[BepInPlugin(Guid, "Astario Mods Common", Version)]
public class CommonPlugin : BasePlugin
{
    public const string Guid = "astariomods.common";
    public const string Version = "0.1.0";

    internal static new ManualLogSource Log = null!;
    internal static ConfigFile Cfg = null!;
    internal static ConfigEntry<float> ToolbarX = null!, ToolbarY = null!;

    public override void Load()
    {
        Log = base.Log;
        Cfg = Config;

        ToolbarX = Config.Bind("Toolbar", "AnchorX", 1f, "Toolbar position across the screen: 0 = left edge, 1 = right edge.");
        ToolbarY = Config.Bind("Toolbar", "AnchorY", 0f, "Toolbar position down the screen: 0 = top edge, 1 = bottom edge.");
        var raw = Config.Bind("Input", "GateRawInput", true,
            "Patch UnityEngine.Input so the game doesn't see clicks, scrolls and typing that land on the mods' UI. " +
            "If off, only the game's key bindings are blocked while typing.");

        var harmony = new HarmonyLib.Harmony(Guid);
        InputGate.Install(harmony, raw.Value);
        SaveData.Install(harmony);
        BlockData.Install(harmony);
        WorldPick.Install(harmony);
        BlockEvents.Install(harmony);
        Log.LogInfo($"input gate: {string.Join(", ", InputGate.Installed)}");

        ClassInjector.RegisterTypeInIl2Cpp<ModHost>();
        AddComponent<ModHost>();
    }
}
