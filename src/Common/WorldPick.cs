extern alias UnityCore;
using System;
using System.Collections.Generic;
using Entities.Constructs;
using HarmonyLib;
using UI.Camera;
using Screen = UnityCore::UnityEngine.Screen;
using Time = UnityCore::UnityEngine.Time;
using Style = UI.Camera.Manipulator.InteractionScheme.HighlightStyle;

namespace AstarioMods.Common;

/// <summary>
/// Pointing at blocks in the 3D view. MAIN THREAD ONLY.
///
/// Facts (2026-12-15 build): <c>CameraController.ToScreen</c> returns GUI pixels (origin top-left) and false when the
/// point is off screen; its z is the distance in front of the camera. The game's own pick (<c>Manipulator.MouseHit</c>,
/// a <c>RayHit</c> struct with object references) crashes the process when read through the interop, so don't read it.
/// Instead <see cref="GameHover"/> watches the blocks the game passes to <c>InteractionScheme.DrawHighlight</c> (its
/// manipulation tool highlights the block under the cursor, within the player's reach), and <see cref="NearestOnScreen"/>
/// projects candidate blocks to the screen for those out of reach.
/// </summary>
public static class WorldPick
{
    // ---- the game's own hover: every block the game highlights (InteractionScheme.DrawHighlight(Block, …)) this frame.
    // Its manipulation tool highlights the block under the cursor with it each frame, so a Harmony prefix sees the
    // hovered block as a plain object, without reading the RayHit struct.
    private static List<Block> _cur = new(), _prev = new();
    private static int _curFrame = -10, _prevFrame = -10;
    private static bool _inHook;
    private static System.Reflection.MethodBase? _drawHighlight;

    /// <summary>Raised once per frame, in the game's draw pass: the right moment to highlight your own blocks with <see cref="Highlight"/>.</summary>
    public static event Action? GameDraw;

    internal static void Install(Harmony h)
    {
        try
        {
            _drawHighlight = AccessTools.Method(typeof(Manipulator.InteractionScheme), "DrawHighlight",
                new[] { typeof(Block), typeof(Style), typeof(bool), typeof(bool) });
            if (_drawHighlight == null) { CommonPlugin.Log.LogWarning("world pick: DrawHighlight(Block) not found; only on-screen picking"); return; }
            h.Patch(_drawHighlight, prefix: new HarmonyMethod(typeof(WorldPick), nameof(HighlightPrefix)));
            // the game's per-frame interaction update (it draws the scheme's highlights from there; Manipulator.DoDraw is the
            // OnGUI pass for socket icons, where mesh highlights don't render): members get highlighted even when it highlights nothing
            var upd = AccessTools.Method(typeof(Manipulator), "UpdateInterface");
            if (upd != null) h.Patch(upd, postfix: new HarmonyMethod(typeof(WorldPick), nameof(DrawPrefix)));
            else CommonPlugin.Log.LogWarning("world pick: Manipulator.UpdateInterface not found; highlights only while the game highlights too");
            CommonPlugin.Log.LogInfo("world pick: watching the game's block highlight");
        }
        catch (Exception e) { CommonPlugin.Log.LogWarning($"world pick: couldn't patch DrawHighlight: {e.Message}"); }
    }

    private static void HighlightPrefix(Block __0)
    {
        if (_inHook || __0 == null) return;
        try
        {
            int f = Time.frameCount;
            if (f != _curFrame)
            {
                (_prev, _cur) = (_cur, _prev);
                _prevFrame = _curFrame;
                _curFrame = f;
                _cur.Clear();
                _cur.Add(__0);
                RaiseGameDraw(f);
            }
            else _cur.Add(__0);
        }
        catch (Exception e) { ModHost.ReportError("world pick hook", e); }
    }

    private static int _drawFrame = -10;

    private static void DrawPrefix()
    {
        if (_inHook) return;
        try { RaiseGameDraw(Time.frameCount); }
        catch (Exception e) { ModHost.ReportError("world pick draw", e); }
    }

    /// <summary>Once per frame, from whichever of the game's draw calls comes first.</summary>
    private static void RaiseGameDraw(int frame)
    {
        if (frame == _drawFrame) return;
        _drawFrame = frame;
        bool was = _inHook;
        _inHook = true;
        try { GameDraw?.Invoke(); } finally { _inHook = was; }
    }

    /// <summary>The blocks the game highlighted in the latest frame it did (within the last 3 frames).</summary>
    public static IReadOnlyList<Block> GameHighlighted
    {
        get
        {
            int f = Time.frameCount;
            if (_curFrame >= f - 2) return _cur;
            return Array.Empty<Block>();
        }
    }

    /// <summary>Highlight a block the way the game does (call from <see cref="GameDraw"/>). <paramref name="good"/> = green, else the normal style.</summary>
    public static void Highlight(Block b, bool good)
    {
        if (_drawHighlight == null) return;
        bool was = _inHook;
        _inHook = true;
        try { Manipulator.InteractionScheme.DrawHighlight(b, good ? Style.Good : Style.Normal, true, false); }
        catch (Exception e) { ModHost.ReportError("world pick highlight", e); }
        finally { _inHook = was; }
    }

    /// <summary>The block's centre in GUI pixels and its depth in front of the camera, or false if off screen or behind it.</summary>
    public static bool ScreenPos(Block b, out float x, out float y, out float depth)
    {
        x = y = depth = 0;
        try
        {
            if (!CameraController.ToScreen(b.GetWorldCenter(), out var sp, false) || sp.z <= 0) return false;
            x = sp.x;
            y = sp.y;
            depth = sp.z;
            return true;
        }
        catch { return false; }
    }

    public static bool ScreenPos(Block b, out float x, out float y) => ScreenPos(b, out x, out y, out _);

    /// <summary>
    /// The block the game itself is highlighting under the pointer (its manipulation tool does this for blocks in reach):
    /// of the blocks it highlighted last frame, the one whose centre is nearest the pointer. Null if it highlights none.
    /// </summary>
    public static Block? GameHover()
    {
        var (px, py) = Ui.MouseFree ? Ui.Mouse : (Screen.width / 2f, Screen.height / 2f);
        Block? best = null;
        float bestD = float.MaxValue;
        foreach (var b in GameHighlighted)
        {
            if (!ScreenPos(b, out var x, out var y)) continue;
            float d = (x - px) * (x - px) + (y - py) * (y - py);
            if (d < bestD) { best = b; bestD = d; }
        }
        return best;
    }

    /// <summary>
    /// Of <paramref name="candidates"/>, the block within <paramref name="radius"/> pixels of the pointer (the mouse when
    /// the cursor is free, the view centre when locked) that is nearest the camera, or null.
    /// </summary>
    public static Block? NearestOnScreen(IEnumerable<Block> candidates, float radius = 26)
    {
        var (px, py) = Ui.MouseFree ? Ui.Mouse : (Screen.width / 2f, Screen.height / 2f);
        Block? best = null;
        float bestDepth = float.MaxValue, bestDist = float.MaxValue;
        foreach (var b in candidates)
        {
            if (!ScreenPos(b, out var x, out var y, out var depth)) continue;
            float dx = x - px, dy = y - py, d = dx * dx + dy * dy;
            if (d > radius * radius) continue;
            if (depth < bestDepth - 0.05f || (Math.Abs(depth - bestDepth) <= 0.05f && d < bestDist))
            {
                best = b; bestDepth = depth; bestDist = d;
            }
        }
        return best;
    }
}
