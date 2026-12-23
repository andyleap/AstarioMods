extern alias UnityCore;
using System;
using System.Collections.Generic;
using UnityEngine;
using Color = UnityCore::UnityEngine.Color;
using Rect = UnityCore::UnityEngine.Rect;
using Texture2D = UnityCore::UnityEngine.Texture2D;
using TextAnchor = UnityEngine.TextAnchor;
using Screen = UnityCore::UnityEngine.Screen;
using Cursor = UnityCore::UnityEngine.Cursor;
using CursorLockMode = UnityCore::UnityEngine.CursorLockMode;

namespace AstarioMods.Common;

/// <summary>
/// A tiny immediate-mode UI that only uses the IMGUI calls the game itself makes, so they survive IL2CPP stripping:
/// GUIStyle.Draw(rect, content, hover, active, on, focus), GUI.DrawTexture, GUI.color, Event.current.type.
/// (GUI.Box/Button/Label are stripped in this game.)
///
/// Drawing happens on Repaint (OnGUI) and records clickable rects; input is read in Update through
/// <see cref="RawInput"/> and applied to the rects recorded on the previous repaint. One instance, shared by all mods
/// (<see cref="ModHost.Ui"/>), so hit-testing and text focus work across every window.
/// </summary>
public sealed class Ui
{
    private Texture2D? _white;
    private GUIContent? _content;
    private readonly Dictionary<(int size, TextAnchor align, bool wrap), GUIStyle> _styles = new();
    private GUIStyle? _baseLabel;

    // clicks and drag handles share one list, so whatever was drawn last is on top
    private List<(Rect r, Action? click, Action<float, float>? drag, Action? end)> _hot = new(), _hotNext = new();
    private List<(Rect r, Action<float> a)> _wheel = new(), _wheelNext = new();
    private Action<float, float>? _dragActive;
    private Action? _dragEnd;
    private float _dragLastX, _dragLastY;
    private string? _tooltip;

    /// <summary>Text field being edited (owner object) and its current text.</summary>
    public object? FocusOwner { get; private set; }
    public string FocusText = "";
    private Action<string>? _focusCommit;

    public bool Dragging { get; private set; }

    public static readonly Color Bg = new(0.06f, 0.07f, 0.09f, 0.88f);
    public static readonly Color BtnBg = new(0.22f, 0.25f, 0.30f, 0.95f);
    public static readonly Color BtnHover = new(0.32f, 0.37f, 0.45f, 0.95f);
    public static readonly Color BtnOn = new(0.20f, 0.45f, 0.30f, 0.95f);
    public static readonly Color FieldBg = new(0.12f, 0.13f, 0.16f, 1f);
    public static readonly Color TitleBg = new(0.15f, 0.18f, 0.24f, 1f);
    public static readonly Color Dim = new(0.65f, 0.68f, 0.72f, 1f);
    public static readonly Color Warn = new(1f, 0.75f, 0.35f, 1f);
    public static readonly Color Good = new(0.5f, 1f, 0.65f, 1f);

    public static bool MouseFree => Cursor.visible && Cursor.lockState != CursorLockMode.Locked;

    /// <summary>Mouse in GUI coordinates (origin top-left).</summary>
    public static (float x, float y) Mouse
    {
        get
        {
            var (x, y) = RawInput.MousePosition;
            return (x, Screen.height - y);
        }
    }

    public static bool Contains(Rect r, (float x, float y) p) => p.x >= r.x && p.x < r.x + r.width && p.y >= r.y && p.y < r.y + r.height;

    public bool Hover(Rect r) => MouseFree && Contains(r, Mouse);

    // ---------------------------------------------------------------- frame

    /// <summary>Call at the start of OnGUI; returns false unless this is the Repaint event.</summary>
    internal bool BeginRepaint()
    {
        var ev = Event.current;
        if (ev == null || ev.type != EventType.Repaint) return false;
        if (_white == null)
        {
            _white = new Texture2D(1, 1);
            _white.SetPixel(0, 0, new Color(1, 1, 1, 1));
            _white.Apply();
            _content = new GUIContent();
        }
        _hotNext.Clear();
        _wheelNext.Clear();
        _tooltip = null;
        return true;
    }

    internal void EndRepaint()
    {
        if (_tooltip != null)
        {
            var (mx, my) = Mouse;
            float w = Math.Min(360, 12 + _tooltip.Length * 6.6f);
            var r = new Rect(Math.Min(mx + 14, Screen.width - w - 4), my + 18, w, 22);
            Fill(r, new Color(0, 0, 0, 0.9f));
            Text(new Rect(r.x + 6, r.y, r.width - 12, r.height), _tooltip, 12);
        }
        (_hot, _hotNext) = (_hotNext, _hot);
        (_wheel, _wheelNext) = (_wheelNext, _wheel);
        GUI.color = new Color(1, 1, 1, 1);
    }

    /// <summary>Apply mouse and typing to last frame's widgets. True if the mouse was used by the UI this frame.</summary>
    internal bool HandleInput()
    {
        if (FocusOwner != null)
        {
            foreach (var ch in RawInput.InputString)
            {
                if (ch == '\b') { if (FocusText.Length > 0) FocusText = FocusText.Substring(0, FocusText.Length - 1); }
                else if (ch == '\n' || ch == '\r') { CommitFocus(); break; }
                else if (!char.IsControl(ch) && FocusText.Length < 40) FocusText += ch;
            }
        }

        if (!MouseFree) { EndDrag(); return false; }
        var m = Mouse;
        bool used = false;

        if (Dragging)
        {
            if (RawInput.GetMouseButton(0)) { _dragActive?.Invoke(m.x - _dragLastX, m.y - _dragLastY); _dragLastX = m.x; _dragLastY = m.y; }
            else EndDrag();
            used = true;
        }

        var wheel = RawInput.ScrollY;
        if (wheel != 0)
            for (int i = _wheel.Count - 1; i >= 0; i--)
                if (Contains(_wheel[i].r, m)) { _wheel[i].a(wheel); used = true; break; }

        if (RawInput.GetMouseButtonDown(0))
        {
            (Rect r, Action? click, Action<float, float>? drag, Action? end) hit = default;
            for (int i = _hot.Count - 1; i >= 0; i--) // last drawn = on top
                if (Contains(_hot[i].r, m)) { hit = _hot[i]; break; }
            if (FocusOwner != null) CommitFocus(); // clicking anywhere ends editing
            if (hit.click != null) { hit.click(); used = true; }
            else if (hit.drag != null)
            {
                Dragging = true; _dragActive = hit.drag; _dragEnd = hit.end; _dragLastX = m.x; _dragLastY = m.y; used = true;
            }
        }
        return used;
    }

    private void EndDrag()
    {
        if (!Dragging) return;
        Dragging = false;
        var end = _dragEnd;
        _dragActive = null;
        _dragEnd = null;
        end?.Invoke();
    }

    private void CommitFocus()
    {
        var commit = _focusCommit;
        var text = FocusText;
        FocusOwner = null;
        _focusCommit = null;
        commit?.Invoke(text);
    }

    /// <summary>Drop the text field focus without committing.</summary>
    public void CancelFocus()
    {
        FocusOwner = null;
        _focusCommit = null;
    }

    // ---------------------------------------------------------------- primitives

    public void Fill(Rect r, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(r, _white);
        GUI.color = new Color(1, 1, 1, 1);
    }

    private GUIStyle Style(int size, TextAnchor align, bool wrap)
    {
        if (_styles.TryGetValue((size, align, wrap), out var st)) return st;
        _baseLabel ??= GUI.skin.label;
        st = new GUIStyle(_baseLabel) { fontSize = size, alignment = align, wordWrap = wrap };
        try { st.richText = true; } catch { /* stripped: tags show as text */ }
        try { st.normal.textColor = new Color(1, 1, 1, 1); } catch { }
        try { st.padding = new UnityCore::UnityEngine.RectOffset(0, 0, 0, 0); } catch { }
        _styles[(size, align, wrap)] = st;
        return st;
    }

    public void Text(Rect r, string s, int size = 13, TextAnchor align = TextAnchor.MiddleLeft, bool wrap = false)
    {
        _content!.text = s;
        Style(size, align, wrap).Draw(r, _content, false, false, false, false);
    }

    /// <summary>Text tinted with <paramref name="c"/>.</summary>
    public void Text(Rect r, string s, Color c, int size = 13, TextAnchor align = TextAnchor.MiddleLeft, bool wrap = false)
    {
        GUI.color = c;
        Text(r, s, size, align, wrap);
        GUI.color = new Color(1, 1, 1, 1);
    }

    public void Panel(Rect r) => Fill(r, Bg);

    /// <summary>Draw <paramref name="icon"/> filling the square r.</summary>
    public void Image(Rect r, Icon icon) => GUI.DrawTexture(r, icon.Texture((int)r.width));

    public void Button(Rect r, string label, Action onClick, bool on = false, int size = 12, string? tooltip = null)
    {
        bool hover = Hover(r);
        Fill(r, on ? BtnOn : hover ? BtnHover : BtnBg);
        Text(r, label, size, TextAnchor.MiddleCenter);
        _hotNext.Add((r, onClick, null, null));
        if (hover && tooltip != null) _tooltip = tooltip;
    }

    /// <summary>A checkbox followed by a label; the whole row is clickable.</summary>
    public void Check(Rect r, bool value, string label, Action<bool> onChange, int size = 12)
    {
        if (Hover(r)) Fill(r, new Color(1, 1, 1, 0.06f));
        var box = new Rect(r.x + 2, r.y + (r.height - 14) / 2, 14, 14);
        Fill(box, BtnBg);
        if (value) Fill(new Rect(box.x + 3, box.y + 3, 8, 8), Good);
        Text(new Rect(r.x + 22, r.y, r.width - 22, r.height), label, size);
        _hotNext.Add((r, () => onChange(!value), null, null));
    }

    /// <summary>Single-line text field: click to edit, Enter or clicking elsewhere commits, Esc cancels.</summary>
    public void Field(Rect r, object owner, string value, Action<string> commit, int size = 12, string placeholder = "")
    {
        bool focused = ReferenceEquals(FocusOwner, owner);
        Fill(r, focused ? new Color(0.18f, 0.2f, 0.26f, 1) : Hover(r) ? new Color(0.16f, 0.17f, 0.21f, 1) : FieldBg);
        var inner = new Rect(r.x + 4, r.y, r.width - 8, r.height);
        if (focused) Text(inner, FocusText + (DateTime.UtcNow.Millisecond < 500 ? "|" : " "), size);
        else if (value.Length > 0) Text(inner, value, size);
        else Text(inner, placeholder, Dim, size);
        if (!focused)
            _hotNext.Add((r, () => { FocusOwner = owner; FocusText = value; _focusCommit = commit; }, null, null));
    }

    /// <summary>Make clicks inside r land nowhere (panels on top of other widgets).</summary>
    public void Block(Rect r) => _hotNext.Add((r, () => { }, null, null));

    public void Wheel(Rect r, Action<float> onWheel) => _wheelNext.Add((r, onWheel));

    /// <summary>Drag r to move something; <paramref name="onEnd"/> runs when the button is released.</summary>
    public void DragHandle(Rect r, Action<float, float> onDrag, Action? onEnd = null) => _hotNext.Add((r, null, onDrag, onEnd));

    /// <summary>Show <paramref name="text"/> by the cursor while it is over r.</summary>
    public void Tooltip(Rect r, string text) { if (Hover(r)) _tooltip = text; }
}
