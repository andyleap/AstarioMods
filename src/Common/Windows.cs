extern alias UnityCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using Color = UnityCore::UnityEngine.Color;
using Rect = UnityCore::UnityEngine.Rect;
using Screen = UnityCore::UnityEngine.Screen;
using TextAnchor = UnityEngine.TextAnchor;

namespace AstarioMods.Common;

/// <summary>
/// A draggable window. Create one, register it with <see cref="Windows.Register"/>, and give it a button with
/// <see cref="Toolbar.AddWindow"/>. <see cref="Draw"/> draws the content into the rect it is given and returns the
/// height it used; the window sizes itself to that on the next frame.
///
/// An open window stays on screen until it is closed. It takes the mouse while the cursor is free and over it (in
/// flight, the game's free-mouse key frees the cursor).
/// </summary>
public sealed class ModWindow
{
    public const float TitleHeight = 22, Pad = 8;

    public string Id { get; }
    public string Title { get; set; }
    public float Width { get; set; }
    public Func<Ui, Rect, float> Draw { get; }

    public bool Visible { get; set; }

    /// <summary>An extra title-bar button, left of ✕ (for example to switch the window's layout).</summary>
    public (string Label, string Tooltip, Action OnClick)? TitleButton { get; set; }

    internal float X = float.NaN, Y, ContentHeight; // 0 until first drawn
    internal ConfigEntry<string>? Saved;

    public ModWindow(string id, string title, float width, Func<Ui, Rect, float> draw)
    {
        Id = id;
        Title = title;
        Width = width;
        Draw = draw;
    }

    public Rect Rect => new(X, Y, Width, TitleHeight + ContentHeight + 2 * Pad);

    public void Toggle() => Visible = !Visible;

    /// <summary>Keep the whole window on the screen (its top left corner, if it is bigger than the screen).</summary>
    internal void KeepOnScreen()
    {
        X = Math.Clamp(X, 0, Math.Max(0, Screen.width - Width));
        Y = Math.Clamp(Y, 0, Math.Max(0, Screen.height - Rect.height));
    }

    /// <summary>
    /// Change the width. A window in the right half of the screen keeps its right edge where it is, so it grows and
    /// shrinks away from the screen edge.
    /// </summary>
    public void Resize(float width)
    {
        if (!float.IsNaN(X) && X + Width / 2 > Screen.width / 2f) X += Width - width;
        Width = width;
        Windows.Save(this);
    }
}

/// <summary>All registered windows, drawn in z-order (last = on top).</summary>
public static class Windows
{
    private static readonly List<ModWindow> _all = new();
    private static readonly List<ModWindow> _z = new();

    public static void Register(ModWindow w)
    {
        if (_all.Contains(w)) return;
        _all.Add(w);
        _z.Add(w);
        w.Saved = CommonPlugin.Cfg.Bind("Windows", w.Id, "", $"Saved position and state of the '{w.Title}' window (x,y,open).");
        var p = w.Saved.Value.Split(',');
        if (p.Length >= 2 && float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                          && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
        {
            w.X = x;
            w.Y = y;
            w.Visible = p.Length >= 3 && p[2] == "1";
        }
    }

    internal static void Save(ModWindow w)
    {
        if (w.Saved == null || float.IsNaN(w.X)) return;
        w.Saved.Value = string.Create(CultureInfo.InvariantCulture, $"{w.X:F0},{w.Y:F0},{(w.Visible ? 1 : 0)}");
    }

    internal static IEnumerable<ModWindow> Shown()
    {
        foreach (var w in _z)
            if (w.Visible) yield return w;
    }

    internal static bool AnyContains((float x, float y) m)
    {
        foreach (var w in Shown())
            if (!float.IsNaN(w.X) && Ui.Contains(w.Rect, m)) return true;
        return false;
    }

    /// <summary>On mouse down: bring the window under the cursor to the front.</summary>
    internal static void RaiseAt((float x, float y) m)
    {
        for (int i = _z.Count - 1; i >= 0; i--)
        {
            var w = _z[i];
            if (!w.Visible || float.IsNaN(w.X) || !Ui.Contains(w.Rect, m)) continue;
            _z.RemoveAt(i);
            _z.Add(w);
            return;
        }
    }

    /// <summary>Open or close a window and remember it.</summary>
    internal static void SetVisible(ModWindow w, bool visible)
    {
        w.Visible = visible;
        Save(w);
    }

    internal static void DrawAll(Ui ui)
    {
        int i = 0;
        foreach (var w in Shown())
        {
            if (float.IsNaN(w.X)) { w.X = 80 + 30 * i; w.Y = 120 + 30 * i; Save(w); }
            i++;
            w.KeepOnScreen();
            DrawWindow(ui, w);
        }
    }

    private static void DrawWindow(Ui ui, ModWindow w)
    {
        var r = w.Rect;
        ui.Panel(r);
        ui.Block(r);
        var title = new Rect(r.x, r.y, r.width, ModWindow.TitleHeight);
        ui.Fill(title, Ui.TitleBg);
        ui.DragHandle(title, (dx, dy) => { w.X += dx; w.Y += dy; w.KeepOnScreen(); }, () => Save(w));
        ui.Text(new Rect(title.x + 8, title.y, title.width - (w.TitleButton == null ? 40 : 64), title.height), w.Title, 13);
        ui.Button(new Rect(r.xMax - 24, r.y + 2, 22, ModWindow.TitleHeight - 4), "✕", () => SetVisible(w, false), size: 11);
        if (w.TitleButton is { } tb)
            ui.Button(new Rect(r.xMax - 48, r.y + 2, 22, ModWindow.TitleHeight - 4), tb.Label, tb.OnClick, size: 11, tooltip: tb.Tooltip);

        var content = new Rect(r.x + ModWindow.Pad, r.y + ModWindow.TitleHeight + ModWindow.Pad, r.width - 2 * ModWindow.Pad, w.ContentHeight);
        float used;
        try { used = w.Draw(ui, content); }
        catch (Exception e)
        {
            used = 40;
            ui.Text(content, $"error: {e.Message}", Ui.Warn, 12, TextAnchor.UpperLeft);
            ModHost.ReportError($"window {w.Id}", e);
        }
        if (used > 0 && used != w.ContentHeight)
        {
            // like the width: a window in the bottom half of the screen keeps its bottom edge
            bool bottom = w.ContentHeight > 0 && w.Y + w.Rect.height / 2 > Screen.height / 2f;
            if (bottom) w.Y += w.ContentHeight - used;
            w.ContentHeight = used;
            if (bottom) Save(w);
        }
    }
}

/// <summary>
/// The shared toolbar: one strip of buttons for every mod, always on screen in a game. It starts at the top right and
/// can be dragged by its grip.
/// </summary>
public static class Toolbar
{
    private sealed class Item
    {
        public string Id = "", Label = "", Tooltip = "";
        public Action OnClick = () => { };
        public Func<bool>? IsOn;
        public Icon? Icon;
    }

    private static readonly List<Item> _items = new();
    private static float _x = float.NaN, _y;
    internal static Rect Bounds;

    /// <summary>
    /// Add a one-shot button: each click runs <paramref name="onClick"/>, and it never stays lit. With an
    /// <paramref name="icon"/> the button shows that instead of the label.
    /// </summary>
    public static void Add(string id, string label, string tooltip, Action onClick, Icon? icon = null) =>
        AddItem(new Item { Id = id, Label = label, Tooltip = tooltip, OnClick = onClick, Icon = icon });

    /// <summary>
    /// Add a toggle button: it is lit while <paramref name="isOn"/> is true, and a click passes the opposite state to
    /// <paramref name="set"/>. The state is read every frame, so changes made elsewhere show too.
    /// </summary>
    public static void AddToggle(string id, string label, string tooltip, Func<bool> isOn, Action<bool> set, Icon? icon = null) =>
        AddItem(new Item { Id = id, Label = label, Tooltip = tooltip, OnClick = () => set(!isOn()), IsOn = isOn, Icon = icon });

    /// <summary>Add a toggle button for <paramref name="w"/> (registering it too): lit while the window is open.</summary>
    public static void AddWindow(ModWindow w, string label, string tooltip, Icon? icon = null)
    {
        Windows.Register(w);
        AddToggle(w.Id, label, tooltip, () => w.Visible, v => Windows.SetVisible(w, v), icon);
    }

    private static void AddItem(Item item)
    {
        _items.RemoveAll(i => i.Id == item.Id);
        _items.Add(item);
    }

    internal static void Draw(Ui ui)
    {
        if (float.IsNaN(_x))
        {
            _x = CommonPlugin.ToolbarX.Value;
            _y = CommonPlugin.ToolbarY.Value;
        }
        const float h = 26, grip = 16, gap = 4;
        float w = grip + gap;
        foreach (var it in _items) w += ButtonWidth(it) + gap;
        if (_items.Count == 0) w += 150;
        // fractions of the free space, so the strip stays on screen (and at its edge) when the resolution changes
        float freeX = Math.Max(1, Screen.width - w), freeY = Math.Max(1, Screen.height - h);
        float x = Math.Clamp(_x, 0, 1) * freeX;
        float y = Math.Clamp(_y, 0, 1) * freeY;
        Bounds = new Rect(x, y, w, h);
        ui.Panel(Bounds);
        ui.Block(Bounds);

        var g = new Rect(x, y, grip, h);
        ui.Fill(new Rect(x + 5, y + 6, 2, h - 12), Ui.Dim);
        ui.Fill(new Rect(x + 9, y + 6, 2, h - 12), Ui.Dim);
        ui.DragHandle(g, (dx, dy) => { _x = Math.Clamp(_x + dx / freeX, 0, 1); _y = Math.Clamp(_y + dy / freeY, 0, 1); }, () =>
        {
            CommonPlugin.ToolbarX.Value = _x;
            CommonPlugin.ToolbarY.Value = _y;
        });
        ui.Tooltip(g, "Mods toolbar · drag to move");

        float bx = x + grip + gap;
        if (_items.Count == 0) ui.Text(new Rect(bx, y, 150, h), "no mods loaded", Ui.Dim, 12);
        foreach (var it in _items)
        {
            float bw = ButtonWidth(it);
            bool on = false;
            try { on = it.IsOn?.Invoke() ?? false; } catch { }
            var item = it;
            var r = new Rect(bx, y + 3, bw, h - 6);
            ui.Button(r, it.Icon == null ? it.Label : "", () =>
            {
                try { item.OnClick(); } catch (Exception e) { ModHost.ReportError($"toolbar {item.Id}", e); }
            }, on, 12, it.Tooltip);
            if (it.Icon != null) ui.Image(new Rect(MathF.Round(bx + (bw - IconSize) / 2), MathF.Round(y + (h - IconSize) / 2), IconSize, IconSize), it.Icon);
            bx += bw + gap;
        }
    }

    private const int IconSize = 18;

    private static float ButtonWidth(Item it) => it.Icon != null ? IconSize + 10 : 16 + it.Label.Length * 7.2f;
}
