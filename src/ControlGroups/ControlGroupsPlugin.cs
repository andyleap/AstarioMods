using AstarioMods.Common;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;

namespace AstarioMods.ControlGroups;

/// <summary>
/// Control groups: named sets of switchable blocks (thrusters, lights, trackers…) on a ship, kept with the cockpit
/// and switched on or off together from a window button or a key. Blocks are picked by clicking them in the world.
/// </summary>
[BepInPlugin(Guid, "Astario Control Groups", Version)]
[BepInDependency(CommonPlugin.Guid)]
public class ControlGroupsPlugin : BasePlugin
{
    public const string Guid = "astariomods.controlgroups";
    public const string Version = "0.1.0";

    internal static new ManualLogSource Log = null!;

    // three switches in a column
    private static readonly Icon ToolbarIcon = new(
        new float[] { 4, 6, 20, 6 },
        new float[] { 4, 12, 20, 12 },
        new float[] { 4, 18, 20, 18 },
        new float[] { 15, 4, 15, 8 },
        new float[] { 8, 10, 8, 14 },
        new float[] { 13, 16, 13, 20 });

    internal ConfigEntry<bool> Compact = null!;

    public override void Load()
    {
        Log = base.Log;
        Compact = Config.Bind("Display", "Compact", false, "Show the window as a small list of group buttons.");

        var store = new GroupStore();
        var mod = new GroupsMod(store);
        ModHost.Register(mod);
        var window = new GroupsWindow(this, mod).Window;
        Toolbar.AddWindow(window, "Groups", "Control groups", ToolbarIcon);
    }
}
