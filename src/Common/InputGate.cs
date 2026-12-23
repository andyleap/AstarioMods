extern alias UnityCore;
using System;
using System.Collections.Generic;
using HarmonyLib;
using KeyCode = UnityCore::UnityEngine.KeyCode;
using Vector2 = UnityCore::UnityEngine.Vector2;
using UInput = UnityEngine.Input;

namespace AstarioMods.Common;

/// <summary>
/// Keeps the game from seeing input that belongs to the mods' UI: no click-through, no typing into the game.
///
/// The game reads input in two ways (as of the 2026-12-15 build):
/// - through <c>ClientSettings.Keybind.Down/Up/Held</c>, which ask <c>Keybind.AllowsInput()</c> first and then call
///   <c>UnityEngine.Input.GetKey*</c>;
/// - straight from <c>UnityEngine.Input</c>: GetMouseButton* (CameraController, Build, BlockPlacementScheme,
///   BlockRemover, PaintScheme, ManipulationScheme, Map, SubBlockMenu, MouseComm.Screen…), GetKey (CameraController
///   translation, BuildMenuCameraControlScheme), GetAxisRaw("Mouse X" / "Mouse Y" / "Mouse ScrollWheel"),
///   mouseScrollDelta (UI.Overlay), inputString (MouseComm.TextField).
/// So the gate patches <c>UnityEngine.Input</c> itself (plus <c>Keybind.AllowsInput</c> as a belt and braces).
/// Code in these mods reads input through <see cref="RawInput"/>, which bypasses the gate.
///
/// MAIN THREAD ONLY (Unity input is main-thread anyway).
/// </summary>
public static class InputGate
{
    private static int _bypass;

    /// <summary>The (free) cursor is over a toolbar or window drawn last frame.</summary>
    public static bool PointerOverUi { get; internal set; }

    /// <summary>A drag that started on the mods' UI is in progress.</summary>
    public static bool MouseCaptured { get; internal set; }

    /// <summary>A text field of the mods' UI has focus: the game gets no keys at all.</summary>
    public static bool KeyboardCaptured { get; internal set; }

    /// <summary>
    /// A mod wants left clicks for the 3D view (for example to pick blocks): the game gets no left button, but the other
    /// buttons, mouse movement and the scroll wheel still reach it, so the camera works. Set it in <see cref="IMod.Update"/>; it is
    /// cleared every frame before the mods run.
    /// </summary>
    public static bool ClaimWorldClicks { get; set; }

    /// <summary>Keep the Escape key being held from the game until it is released (the mod used it).</summary>
    public static void ConsumeEscape() => EscapeLatched = true;

    /// <summary>Escape was used by the mods' UI and is still held: keep it from the game until released.</summary>
    internal static bool EscapeLatched;

    /// <summary>Names of the patches that went in, for the log.</summary>
    public static readonly List<string> Installed = new();

    internal static Scope Bypass() { _bypass++; return new Scope(); }

    internal readonly struct Scope : IDisposable
    {
        public void Dispose() => _bypass--;
    }

    private static bool Gating => _bypass == 0;
    private static bool BlockMouse => Gating && (PointerOverUi || MouseCaptured);
    private static bool BlockButtons => BlockMouse;

    public static bool BlocksKey(KeyCode k)
    {
        if (!Gating) return false;
        if (k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6) return PointerOverUi || MouseCaptured || (ClaimWorldClicks && k == KeyCode.Mouse0);
        if (k == KeyCode.Escape && EscapeLatched) return true;
        return KeyboardCaptured;
    }

    // ------------------------------------------------------------------ patches

    internal static void Install(Harmony h, bool rawInput)
    {
        Patch(h, AccessTools.Method(typeof(ClientSettings.Keybind), nameof(ClientSettings.Keybind.AllowsInput)), nameof(AllowsInputPrefix), "Keybind.AllowsInput");
        if (!rawInput) return;
        var key = new[] { typeof(KeyCode) };
        Patch(h, AccessTools.Method(typeof(UInput), nameof(UInput.GetKey), key), nameof(KeyPrefix), "Input.GetKey");
        Patch(h, AccessTools.Method(typeof(UInput), nameof(UInput.GetKeyDown), key), nameof(KeyPrefix), "Input.GetKeyDown");
        Patch(h, AccessTools.Method(typeof(UInput), nameof(UInput.GetKeyUp), key), nameof(KeyPrefix), "Input.GetKeyUp");
        var btn = new[] { typeof(int) };
        Patch(h, AccessTools.Method(typeof(UInput), nameof(UInput.GetMouseButton), btn), nameof(MousePrefix), "Input.GetMouseButton");
        Patch(h, AccessTools.Method(typeof(UInput), nameof(UInput.GetMouseButtonDown), btn), nameof(MousePrefix), "Input.GetMouseButtonDown");
        Patch(h, AccessTools.Method(typeof(UInput), nameof(UInput.GetMouseButtonUp), btn), nameof(MousePrefix), "Input.GetMouseButtonUp");
        var axis = new[] { typeof(string) };
        Patch(h, AccessTools.Method(typeof(UInput), nameof(UInput.GetAxisRaw), axis), nameof(AxisPrefix), "Input.GetAxisRaw");
        Patch(h, AccessTools.Method(typeof(UInput), nameof(UInput.GetAxis), axis), nameof(AxisPrefix), "Input.GetAxis");
        Patch(h, AccessTools.PropertyGetter(typeof(UInput), nameof(UInput.mouseScrollDelta)), nameof(ScrollPostfix), "Input.mouseScrollDelta", postfix: true);
        Patch(h, AccessTools.PropertyGetter(typeof(UInput), nameof(UInput.inputString)), nameof(InputStringPostfix), "Input.inputString", postfix: true);
    }

    private static void Patch(Harmony h, System.Reflection.MethodBase? target, string patch, string name, bool postfix = false)
    {
        try
        {
            if (target == null) { CommonPlugin.Log.LogWarning($"input gate: {name} not found"); return; }
            var hm = new HarmonyMethod(typeof(InputGate), patch);
            if (postfix) h.Patch(target, postfix: hm);
            else h.Patch(target, prefix: hm);
            Installed.Add(name);
        }
        catch (Exception e) { CommonPlugin.Log.LogWarning($"input gate: couldn't patch {name}: {e.Message}"); }
    }

    private static bool AllowsInputPrefix(ref bool __result)
    {
        if (!Gating || !KeyboardCaptured) return true;
        __result = false;
        return false;
    }

    private static bool KeyPrefix(KeyCode __0, ref bool __result)
    {
        if (!BlocksKey(__0)) return true;
        __result = false;
        return false;
    }

    private static bool MousePrefix(int __0, ref bool __result)
    {
        // a claim takes the left button only: the right button still drags the camera
        if (!BlockButtons && !(Gating && ClaimWorldClicks && __0 == 0)) return true;
        __result = false;
        return false;
    }

    private static bool AxisPrefix(string __0, ref float __result)
    {
        if (!Gating || __0 == null || !__0.StartsWith("Mouse", StringComparison.Ordinal)) return true;
        if (!BlockMouse) return true;
        __result = 0f;
        return false;
    }

    private static void ScrollPostfix(ref Vector2 __result)
    {
        if (BlockMouse) __result = new Vector2(0, 0);
    }

    private static void InputStringPostfix(ref string __result)
    {
        if (Gating && KeyboardCaptured) __result = "";
    }
}

/// <summary>Unity input as it really is, past <see cref="InputGate"/>. Use this in mod UI code.</summary>
public static class RawInput
{
    public static bool GetKey(KeyCode k) { using var _ = InputGate.Bypass(); return UInput.GetKey(k); }
    public static bool GetKeyDown(KeyCode k) { using var _ = InputGate.Bypass(); return UInput.GetKeyDown(k); }
    public static bool GetMouseButton(int b) { using var _ = InputGate.Bypass(); return UInput.GetMouseButton(b); }
    public static bool GetMouseButtonDown(int b) { using var _ = InputGate.Bypass(); return UInput.GetMouseButtonDown(b); }
    public static float ScrollY { get { using var _ = InputGate.Bypass(); return UInput.mouseScrollDelta.y; } }
    public static string InputString { get { using var _ = InputGate.Bypass(); return UInput.inputString ?? ""; } }
    public static bool AnyKeyDown { get { using var _ = InputGate.Bypass(); return UInput.anyKeyDown; } }
    public static (float x, float y) MousePosition { get { var m = UInput.mousePosition; return (m.x, m.y); } }
}

/// <summary>A key with modifiers, written "[Ctrl+][Shift+][Alt+]&lt;Unity KeyCode&gt;" (e.g. "F6", "Ctrl+Alpha1").</summary>
public readonly struct KeyBind
{
    public readonly KeyCode Key;
    public readonly bool Ctrl, Shift, Alt;

    public KeyBind(KeyCode key, bool ctrl, bool shift, bool alt) { Key = key; Ctrl = ctrl; Shift = shift; Alt = alt; }

    public bool IsNone => Key == KeyCode.None;

    public static KeyBind Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return default;
        bool c = false, sh = false, a = false;
        var key = KeyCode.None;
        foreach (var raw in s.Split('+'))
        {
            var p = raw.Trim();
            if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || p.Equals("Control", StringComparison.OrdinalIgnoreCase)) c = true;
            else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) sh = true;
            else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) a = true;
            else if (Enum.TryParse<KeyCode>(p, true, out var k)) key = k;
            else if (p.Length == 1 && char.IsDigit(p[0])) key = KeyCode.Alpha0 + (p[0] - '0');
        }
        return new KeyBind(key, c, sh, a);
    }

    public override string ToString() =>
        IsNone ? "" : (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + Key;

    public static bool CtrlHeld => RawInput.GetKey(KeyCode.LeftControl) || RawInput.GetKey(KeyCode.RightControl);
    public static bool ShiftHeld => RawInput.GetKey(KeyCode.LeftShift) || RawInput.GetKey(KeyCode.RightShift);
    public static bool AltHeld => RawInput.GetKey(KeyCode.LeftAlt) || RawInput.GetKey(KeyCode.RightAlt);

    /// <summary>Pressed this frame with exactly these modifiers.</summary>
    public bool Down() => !IsNone && RawInput.GetKeyDown(Key) && Ctrl == CtrlHeld && Shift == ShiftHeld && Alt == AltHeld;

    /// <summary>Short label for buttons ("Ctrl+1"); "—" for none.</summary>
    public string Label
    {
        get
        {
            if (IsNone) return "—";
            var k = Key >= KeyCode.Alpha0 && Key <= KeyCode.Alpha9 ? ((int)(Key - KeyCode.Alpha0)).ToString() : Key.ToString();
            return (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + k;
        }
    }

    private static KeyCode[]? _all;

    private static bool IsModifierOrMouse(KeyCode k) =>
        k is KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftShift or KeyCode.RightShift
            or KeyCode.LeftAlt or KeyCode.RightAlt or KeyCode.LeftCommand or KeyCode.RightCommand
            or KeyCode.LeftWindows or KeyCode.RightWindows or KeyCode.AltGr or KeyCode.None
        || (k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6) || k >= KeyCode.JoystickButton0;

    /// <summary>The non-modifier key pressed this frame, with the modifiers held, or null. For letting the player pick a binding.</summary>
    public static KeyBind? Capture()
    {
        if (!RawInput.AnyKeyDown) return null;
        _all ??= Array.FindAll((KeyCode[])Enum.GetValues(typeof(KeyCode)), k => !IsModifierOrMouse(k));
        foreach (var k in _all)
            if (RawInput.GetKeyDown(k)) return new KeyBind(k, CtrlHeld, ShiftHeld, AltHeld);
        return null;
    }
}
