extern alias UnityCore;
using System;
using System.Collections.Generic;
using KeyCode = UnityCore::UnityEngine.KeyCode;
using MonoBehaviour = UnityCore::UnityEngine.MonoBehaviour;

namespace AstarioMods.Common;

/// <summary>What a mod gets called with. All calls are on the main thread; exceptions are caught and logged.</summary>
public interface IMod
{
    /// <summary>Short name for the log.</summary>
    string Name { get; }

    /// <summary>Every frame while in a game (after the UI took its input).</summary>
    void Update() { }

    /// <summary>Every repaint, under the windows and toolbar: draw over the 3D view (markers, banners). Don't add clickable widgets.</summary>
    void Draw(Ui ui) { }

    /// <summary>Back to the main menu (the world is gone or going).</summary>
    void OnLeaveGame() { }

    /// <summary>The application is quitting.</summary>
    void OnQuit() { }
}

/// <summary>
/// The one injected MonoBehaviour: runs the mods, the toolbar, the windows and the input gate.
/// Mods register from their plugin's Load() with <see cref="Register"/>.
/// </summary>
public class ModHost : MonoBehaviour
{
    public ModHost(IntPtr ptr) : base(ptr) { }

    private static readonly List<IMod> _mods = new();
    private static readonly Dictionary<string, int> _errors = new();

    /// <summary>The shared UI (one focus / hit-test for all windows).</summary>
    public static Ui Ui { get; } = new();

    /// <summary>In a game world (not the main menu).</summary>
    public static bool InGame { get; private set; }

    private float _savePollAt;

    public static void Register(IMod mod)
    {
        if (!_mods.Contains(mod)) _mods.Add(mod);
        CommonPlugin.Log.LogInfo($"mod registered: {mod.Name}");
    }

    private void Update()
    {
        bool was = InGame;
        try { InGame = Core.Game.IsActive && Core.Game.World != null; }
        catch { InGame = false; }
        if (was && !InGame) LeaveGame();
        if (!InGame) { ClearGate(); return; }

        // the save's mod data, before the mods run: on entering a game, then now and then in case the save changes
        float now = UnityCore::UnityEngine.Time.unscaledTime;
        if (!was || now >= _savePollAt)
        {
            _savePollAt = now + 1f;
            try { SaveData.Poll(); }
            catch (Exception e) { ReportError("save data", e); }
        }

        try
        {
            HandleKeys();
            var m = Ui.Mouse;
            bool free = Ui.MouseFree;
            if (free && RawInput.GetMouseButtonDown(0)) Windows.RaiseAt(m);
            Ui.HandleInput();
            InputGate.KeyboardCaptured = Ui.FocusOwner != null;
            InputGate.MouseCaptured = Ui.Dragging;
            InputGate.PointerOverUi = free && (Ui.Contains(Toolbar.Bounds, m) || Windows.AnyContains(m));
        }
        catch (Exception e) { ReportError("ui", e); }

        InputGate.ClaimWorldClicks = false; // mods claim again in Update, each frame
        foreach (var mod in _mods)
        {
            try { mod.Update(); }
            catch (Exception e) { ReportError(mod.Name, e); }
        }
    }

    private void HandleKeys()
    {
        if (!RawInput.GetKey(KeyCode.Escape)) InputGate.EscapeLatched = false;
        if (!UnityCore::UnityEngine.Application.isFocused) return;

        // Escape is the game's, except that it ends typing
        if (Ui.FocusOwner != null && RawInput.GetKeyDown(KeyCode.Escape))
        {
            Ui.CancelFocus();
            InputGate.EscapeLatched = true;
        }
    }

    private void OnGUI()
    {
        if (!InGame) return;
        try
        {
            if (!Ui.BeginRepaint()) return;
            try
            {
                foreach (var mod in _mods)
                {
                    try { mod.Draw(Ui); }
                    catch (Exception e) { ReportError(mod.Name, e); }
                }
                Windows.DrawAll(Ui);
                Toolbar.Draw(Ui);
            }
            finally { Ui.EndRepaint(); }
        }
        catch (Exception e) { ReportError("draw", e); }
    }

    private void OnApplicationQuit()
    {
        foreach (var mod in _mods)
        {
            try { mod.OnQuit(); }
            catch (Exception e) { ReportError(mod.Name, e); }
        }
    }

    private void LeaveGame()
    {
        Ui.CancelFocus();
        ClearGate();
        foreach (var mod in _mods)
        {
            try { mod.OnLeaveGame(); }
            catch (Exception e) { ReportError(mod.Name, e); }
        }
        try { SaveData.Clear(); }
        catch (Exception e) { ReportError("save data", e); }
    }

    private static void ClearGate()
    {
        InputGate.PointerOverUi = false;
        InputGate.MouseCaptured = false;
        InputGate.KeyboardCaptured = false;
        InputGate.ClaimWorldClicks = false;
    }

    /// <summary>Log the first few errors from each source, then go quiet. Never let a mod break the game loop.</summary>
    public static void ReportError(string source, Exception e)
    {
        _errors.TryGetValue(source, out int n);
        _errors[source] = ++n;
        if (n <= 5) CommonPlugin.Log.LogError($"{source}: {e}");
        if (n == 5) CommonPlugin.Log.LogError($"{source}: suppressing further errors");
    }
}
