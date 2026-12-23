using System;
using Entities.Constructs;
using HarmonyLib;

namespace AstarioMods.Common;

/// <summary>
/// Block events for mods. MAIN THREAD ONLY.
///
/// <see cref="Removed"/> fires when a block is taken out of its construct for good: the block remover in build mode,
/// destruction, a weld that replaces blocks. It is a patch on <c>Block.FireOnRemoved</c>, which <c>Construct.RemoveBlock</c>
/// calls. It does not fire for blocks that merely change construct (<c>Block.Migrate</c>, from a split or a merge), which
/// <see cref="BlockData{T}"/> follows instead; the game may remove and re-add blocks inside Migrate, so removals seen while
/// a Migrate is running are ignored.
/// </summary>
public static class BlockEvents
{
    private static int _migrating;

    /// <summary>A block was removed from its construct (the block, still readable: construct, position, id).</summary>
    public static event Action<Block>? Removed;

    internal static void Install(Harmony h)
    {
        try
        {
            var remove = AccessTools.Method(typeof(Block), nameof(Block.FireOnRemoved));
            if (remove != null) h.Patch(remove, prefix: new HarmonyMethod(typeof(BlockEvents), nameof(RemovePrefix)));
            else CommonPlugin.Log.LogWarning("block events: Block.FireOnRemoved not found; removed blocks won't be reported");
            var migrate = AccessTools.Method(typeof(Block), nameof(Block.Migrate));
            if (migrate != null)
                h.Patch(migrate, prefix: new HarmonyMethod(typeof(BlockEvents), nameof(MigrateStart)),
                    finalizer: new HarmonyMethod(typeof(BlockEvents), nameof(MigrateEnd)));
        }
        catch (Exception e) { CommonPlugin.Log.LogWarning($"block events: couldn't patch: {e.Message}"); }
    }

    private static void MigrateStart() => _migrating++;

    private static void MigrateEnd() => _migrating--;

    private static void RemovePrefix(Block __instance)
    {
        if (_migrating > 0 || __instance == null) return;
        try { Removed?.Invoke(__instance); }
        catch (Exception e) { ModHost.ReportError("block removed", e); }
    }
}
