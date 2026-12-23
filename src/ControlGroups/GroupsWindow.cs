extern alias UnityCore;
using System;
using AstarioMods.Common;
using Rect = UnityCore::UnityEngine.Rect;
using TextAnchor = UnityEngine.TextAnchor;

namespace AstarioMods.ControlGroups;

/// <summary>The panel: the cockpit's groups with switch, key, block count and selection; or just the switch buttons when compact.</summary>
internal sealed class GroupsWindow
{
    private const float Row = 22, Gap = 4;
    private const float FullWidth = 560, CompactWidth = 170;

    private readonly ControlGroupsPlugin _p;
    private readonly GroupsMod _m;
    private readonly System.Collections.Generic.Dictionary<Group, object> _owners = new();
    public readonly ModWindow Window;

    public GroupsWindow(ControlGroupsPlugin p, GroupsMod m)
    {
        _p = p;
        _m = m;
        Window = new ModWindow("controlgroups", "", p.Compact.Value ? CompactWidth : FullWidth, Draw);
        ApplyLayout();
    }

    private void ApplyLayout()
    {
        bool compact = _p.Compact.Value;
        Window.Title = compact ? "Groups" : "Control groups";
        Window.TitleButton = compact
            ? ("≡", "Edit groups", () => SetCompact(false))
            : ("–", "Shrink to the group buttons", () => SetCompact(true));
    }

    private void SetCompact(bool compact)
    {
        ModHost.Ui.CancelFocus();
        _m.StopSelecting();
        _p.Compact.Value = compact;
        ApplyLayout();
        Window.Resize(compact ? CompactWidth : FullWidth);
    }

    private object Owner(Group g)
    {
        if (!_owners.TryGetValue(g, out var o)) _owners[g] = o = new object();
        return o;
    }

    private static string StateText(int on, int present) =>
        present == 0 ? "empty" : on == present ? "ON" : on == 0 ? "OFF" : $"{on}/{present} on";

    private float Draw(Ui ui, Rect r)
    {
        if (_m.Seat == null)
        {
            ui.Text(new Rect(r.x, r.y, r.width, Row * (_p.Compact.Value ? 2 : 1)),
                "Groups belong to a cockpit: sit in a pilot seat.", Ui.Dim, 12, TextAnchor.UpperLeft, wrap: true);
            return _p.Compact.Value ? Row * 2 : Row;
        }
        return _p.Compact.Value ? DrawCompact(ui, r) : DrawFull(ui, r);
    }

    private float DrawCompact(Ui ui, Rect r)
    {
        float y = r.y;
        var groups = _m.Data?.Groups;
        if (groups == null || groups.Count == 0)
        {
            ui.Text(new Rect(r.x, y, r.width, Row), "no groups yet", Ui.Dim, 11, TextAnchor.MiddleCenter);
            return Row;
        }
        foreach (var g in groups)
        {
            var group = g;
            var (on, present, _) = _m.State(g);
            var kb = g.Bind;
            string label = $"{g.Name}{(kb.IsNone ? "" : $"  [{kb.Label}]")}";
            ui.Button(new Rect(r.x, y, r.width - 54, Row), label, () => _m.ToggleAndSay(group), present > 0 && on == present, 12);
            ui.Text(new Rect(r.x + r.width - 52, y, 52, Row), StateText(on, present), Ui.Dim, 11, TextAnchor.MiddleRight);
            y += Row + 2;
        }
        return y - 2 - r.y;
    }

    private float DrawFull(Ui ui, Rect r)
    {
        float x = r.x, y = r.y, w = r.width;
        ui.Text(new Rect(x, y, w, Row), $"Ship: {Common.Ship.NameOf(_m.Ship!)}", Ui.Dim, 12);
        y += Row + Gap;

        var groups = _m.Data?.Groups;
        if (groups != null)
        {
            foreach (var g in groups.ToArray())
            {
                var group = g;
                var (on, present, total) = _m.State(g);
                float cx = x;
                ui.Field(new Rect(cx, y, 140, Row), Owner(g), g.Name, s => group.Name = _m.Data!.UniqueName(s, group));
                cx += 144;
                bool capturing = _m.Capturing == g;
                var kb = g.Bind;
                ui.Button(new Rect(cx, y, 90, Row), capturing ? "press a key…" : kb.IsNone ? "set key" : kb.Label,
                    () => _m.SetCapturing(capturing ? null : group), capturing, 12,
                    capturing ? "Esc cancels, Backspace clears" : "Key that switches the group");
                cx += 94;
                ui.Button(new Rect(cx, y, 110, Row), $"Switch ({StateText(on, present)})", () => _m.ToggleAndSay(group), present > 0 && on == present, 12,
                    "Any block on: all off. Otherwise all on.");
                cx += 114;
                ui.Text(new Rect(cx, y, 44, Row), present == total ? $"{total}" : $"{present}/{total}", Ui.Dim, 12, TextAnchor.MiddleCenter);
                cx += 46;
                bool selecting = _m.Selecting == g;
                ui.Button(new Rect(cx, y, 74, Row), selecting ? "Done" : "Select", () =>
                {
                    if (selecting) _m.StopSelecting(); else _m.StartSelecting(group);
                }, selecting, 12, "Click blocks in the world to add or remove them");
                cx += 78;
                ui.Button(new Rect(x + w - 24, y, 24, Row), "−", () => _m.Delete(group), false, 12, "Delete the group");
                y += Row + Gap;
            }
        }
        ui.Button(new Rect(x, y, 100, Row), "+ New group", () => _m.StartSelecting(_m.NewGroup()));
        ui.Text(new Rect(x + 108, y, w - 108, Row),
            _m.Selecting != null ? "Selecting: click blocks in the world, Esc to finish" : "Make a group, then Select its blocks in the world",
            Ui.Dim, 11);
        y += Row + Gap;
        if (_m.Status.Length > 0)
        {
            ui.Text(new Rect(x, y, w, Row), _m.Status, Ui.Good, 12);
            y += Row + Gap;
        }
        return y - Gap - r.y;
    }
}
