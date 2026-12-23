extern alias UnityCore;
using System;
using System.Globalization;
using AstarioMods.Common;
using Rect = UnityCore::UnityEngine.Rect;
using TextAnchor = UnityEngine.TextAnchor;

namespace AstarioMods.AccelLimiter;

/// <summary>
/// The panel, in two layouts. Config: switch, ship and mass, presets, and per direction the target, what the ship can do
/// and what it does. Compact: just "Off" and the presets, small enough to leave open.
/// </summary>
internal sealed class LimiterWindow
{
    private const float Row = 22, Gap = 4;
    private const float FullWidth = 520, CompactWidth = 150;

    private readonly AccelLimiterPlugin _p;
    private readonly object[] _targetOwners = new object[6];
    private readonly object _nameOwner = new();
    public readonly ModWindow Window;

    public LimiterWindow(AccelLimiterPlugin p)
    {
        _p = p;
        for (int i = 0; i < 6; i++) _targetOwners[i] = new object();
        Window = new ModWindow("accellimiter", "", p.Compact.Value ? CompactWidth : FullWidth, Draw);
        ApplyLayout();
    }

    private void ApplyLayout()
    {
        bool compact = _p.Compact.Value;
        Window.Title = compact ? "Accel" : "Acceleration limiter";
        Window.TitleButton = compact
            ? ("≡", "Configure presets", () => SetCompact(false))
            : ("–", "Shrink to a preset picker", () => SetCompact(true));
    }

    private void SetCompact(bool compact)
    {
        ModHost.Ui.CancelFocus();
        _p.Compact.Value = compact;
        ApplyLayout();
        Window.Resize(compact ? CompactWidth : FullWidth);
    }

    private float DrawCompact(Ui ui, Rect r)
    {
        float y = r.y;
        bool on = _p.Enabled.Value;
        ui.Button(new Rect(r.x, y, r.width, Row), "Off", () => { _p.Enabled.Value = false; L.Poke(); }, !on);
        y += Row + 2;

        var ps = L.Presets;
        if (ps == null)
        {
            ui.Text(new Rect(r.x, y, r.width, Row), "not in a pilot seat", Ui.Dim, 11, TextAnchor.MiddleCenter);
            return y + Row - r.y;
        }

        var active = ps.ActivePreset;
        foreach (var pr in ps.Presets)
        {
            var preset = pr;
            ui.Button(new Rect(r.x, y, r.width, Row), pr.Name, () =>
            {
                ps.Active = preset.Name;
                _p.Enabled.Value = true;
                Changed();
            }, on && pr == active);
            y += Row + 2;
        }
        return y - 2 - r.y;
    }

    private Limiter L => _p.Limiter;
    private bool G => _p.UseG.Value;
    private string Unit => G ? "g" : "m/s²";

    private string Fmt(double a) => G ? (a / PresetStore.G).ToString("0.###", CultureInfo.InvariantCulture)
                                      : a.ToString(a < 10 ? "0.###" : "0.#", CultureInfo.InvariantCulture);

    private float Draw(Ui ui, Rect r)
    {
        if (_p.Compact.Value) return DrawCompact(ui, r);

        float y = r.y, x = r.x, w = r.width;

        // switch + ship
        ui.Check(new Rect(x, y, 190, Row), _p.Enabled.Value, "Limit acceleration", v => { _p.Enabled.Value = v; L.Poke(); }, 13);
        string ship = !L.HasShip ? "not in a ship"
            : $"{L.ShipName} · {L.MassKg / 1000:0.##} t" + (L.StackCount > 1 ? $" ({L.StackCount} docked)" : "");
        ui.Text(new Rect(x + 196, y, w - 196, Row), ship, L.HasShip ? Ui.Dim : Ui.Warn, 12, TextAnchor.MiddleRight);
        y += Row + Gap + 2;

        var ps = L.Presets;
        if (ps == null)
        {
            ui.Text(new Rect(x, y, w, Row), "Presets belong to a cockpit: sit in a pilot seat to see them.", Ui.Dim, 12);
            return y + Row - r.y;
        }

        // presets of this seat
        var active = ps.ActivePreset;
        float bx = x;
        foreach (var pr in ps.Presets)
        {
            float bw = 16 + pr.Name.Length * 6.8f;
            if (bx + bw > x + w && bx > x) { bx = x; y += Row + Gap; }
            var preset = pr;
            ui.Button(new Rect(bx, y, bw, Row), pr.Name, () => { ps.Active = preset.Name; Changed(); }, pr == active);
            bx += bw + Gap;
        }
        y += Row + Gap;

        ui.Text(new Rect(x, y, 44, Row), "Name", Ui.Dim, 12);
        if (active != null)
            ui.Field(new Rect(x + 44, y, 170, Row), _nameOwner, active.Name, s =>
            {
                active.Name = ps.UniqueName(s, active);
                ps.Active = active.Name;
                Changed();
            });
        float bx2 = x + 220;
        ui.Button(new Rect(bx2, y, 56, Row), "+ New", () =>
        {
            var name = ps.UniqueName(active?.Name ?? "Preset");
            var copy = active?.Copy(name) ?? new Preset { Name = name };
            ps.Presets.Add(copy);
            ps.Active = copy.Name;
            Changed();
        }, tooltip: "Copy the active preset");
        if (active != null && ps.Presets.Count > 1)
            ui.Button(new Rect(bx2 + 60, y, 56, Row), "Delete", () =>
            {
                int i = ps.Presets.IndexOf(active);
                ps.Presets.Remove(active);
                ps.Active = ps.Presets[Math.Clamp(i, 0, ps.Presets.Count - 1)].Name;
                Changed();
            });
        ui.Button(new Rect(x + w - 64, y, 64, Row), G ? "in g" : "in m/s²", () => _p.UseG.Value = !_p.UseG.Value,
            tooltip: "Units for targets and read-outs");
        y += Row + Gap + 6;

        // engine priority: the ship's kinds, first used first
        var order = L.Order;
        if (order.Count > 1 && active != null)
        {
            ui.Text(new Rect(x, y, w, Row), "Engine priority: thrust comes from the first; the next only makes up what it can't give",
                Ui.Dim, 12);
            y += Row;
            for (int i = 0; i < order.Count; i++)
            {
                ui.Text(new Rect(x + 8, y, 160, Row), $"{i + 1}.  {Short(order[i])}", 12);
                if (i > 0)
                {
                    string a = order[i], b = order[i - 1];
                    ui.Button(new Rect(x + 170, y + 1, 26, Row - 2), "▲", () => { active.Swap(a, b); Changed(); }, tooltip: $"Use {Short(a)} before {Short(b)}");
                }
                if (i < order.Count - 1)
                {
                    string a = order[i], b = order[i + 1];
                    ui.Button(new Rect(x + 200, y + 1, 26, Row - 2), "▼", () => { active.Swap(a, b); Changed(); }, tooltip: $"Use {Short(a)} after {Short(b)}");
                }
                y += Row;
            }
            y += Gap + 4;
        }

        // table
        float c0 = x, c1 = x + 92, c2 = x + 178, c3 = x + 246, c4 = x + 386, c5 = x + 452;
        ui.Text(new Rect(c0, y, 90, Row), "Direction", Ui.Dim, 12);
        ui.Text(new Rect(c1, y, 86, Row), $"Target {Unit}", Ui.Dim, 12);
        ui.Text(new Rect(c2, y, 76, Row), "Max", Ui.Dim, 12, TextAnchor.MiddleRight);
        ui.Text(new Rect(c3, y, 136, Row), "Limiter", Ui.Dim, 12, TextAnchor.MiddleRight);
        ui.Text(new Rect(c4, y, 66, Row), "Gives", Ui.Dim, 12, TextAnchor.MiddleRight);
        ui.Text(new Rect(c5, y, w - (c5 - x), Row), "Now", Ui.Dim, 12, TextAnchor.MiddleRight);
        y += Row;

        double m = L.MassKg;
        for (int i = 0; i < 6; i++)
        {
            var d = L.Dirs[i];
            string label = L.HasSeat ? Ship.SeatDirNames[i] : Ship.CraftDirNames[i];
            if (_p.ShowCraftAxes.Value && L.HasSeat && d.Craft.Length > 0) label += $" <size=10>({d.Craft})</size>";
            ui.Text(new Rect(c0, y, 90, Row), label, 12);

            var target = active?.Targets[i];
            int idx = i;
            if (active != null)
                ui.Field(new Rect(c1, y + 1, 80, Row - 2), _targetOwners[i], target is { } t ? Fmt(t) : "", s => SetTarget(active, idx, s),
                    placeholder: "free");

            if (!L.HasShip || d.Thrusters == 0)
            {
                ui.Text(new Rect(c2, y, 76, Row), d.Thrusters == 0 && L.HasShip ? "no thrusters" : "—", Ui.Dim, 11, TextAnchor.MiddleRight);
            }
            else
            {
                double max = m > 0 ? d.MaxN / m : 0;
                bool shortOf = d.Target is { } tg && tg > max * 1.001;
                ui.Text(new Rect(c2, y, 76, Row), Fmt(max), shortOf ? Ui.Warn : Ui.Dim, 12, TextAnchor.MiddleRight);
                ui.Text(new Rect(c3, y, 136, Row), LimiterText(d), d.RankRatio != null ? Ui.Good : Ui.Dim, 12, TextAnchor.MiddleRight);
                double gives = m > 0 ? (d.RankRatio != null ? d.GivesN : d.MaxN) / m : 0;
                ui.Text(new Rect(c4, y, 66, Row), Fmt(gives), 12, TextAnchor.MiddleRight);
                ui.Text(new Rect(c5, y, w - (c5 - x), Row), m > 0 ? Fmt(d.NowN / m) : "—", Ui.Dim, 12, TextAnchor.MiddleRight);
                if (shortOf) ui.Tooltip(new Rect(c0, y, w, Row), $"Short: the {d.On} thruster(s) on can only give {Fmt(max)} {Unit}");
                else if (d.On < d.Thrusters) ui.Tooltip(new Rect(c0, y, w, Row), $"{d.Thrusters - d.On} of {d.Thrusters} thrusters switched off");
            }
            y += Row;
        }

        y += Gap + 2;
        ui.Text(new Rect(x, y, w, 34),
            "Max: full input with your limiters. Gives: full input with the mod's. Now: thrust applied this tick. " +
            "Limiting thrusters also scales their share of rotation.", Ui.Dim, 11, TextAnchor.UpperLeft, wrap: true);
        y += 36;
        return y - r.y;
    }

    private static string Short(string kind) => kind switch
    {
        "Monopropellant" => "Monoprop",
        _ => kind,
    };

    private static string Abbrev(string kind) => kind.Length <= 4 ? kind : kind.Substring(0, 4);

    /// <summary>Mean limiter now, per kind if the direction has several ("Ion 100 · Comb 12%").</summary>
    private static string LimiterText(DirState d)
    {
        if (d.KindLimiter.Count == 0) return "—";
        if (d.KindLimiter.Count == 1)
            foreach (var (_, v) in d.KindLimiter) return $"{v.sum / v.n * 100:0}%";
        var parts = new System.Collections.Generic.List<string>();
        foreach (var (k, v) in d.KindLimiter) parts.Add($"{Abbrev(k)} {v.sum / v.n * 100:0}");
        return string.Join(" · ", parts) + "%";
    }

    private void SetTarget(Preset p, int i, string s)
    {
        s = s.Trim();
        double? v = null;
        if (s.Length > 0)
        {
            bool inG = G;
            if (s.EndsWith("g", StringComparison.OrdinalIgnoreCase)) { inG = true; s = s[..^1].Trim(); }
            else if (s.EndsWith("m/s²") || s.EndsWith("m/s2")) { inG = false; s = s[..^4].Trim(); }
            if (!double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var a) || a < 0) return;
            if (a > 0) v = inG ? a * PresetStore.G : a;
        }
        p.Targets[i] = v;
        Changed();
    }

    /// <summary>A preset changed: apply it now (it is stored with the next game save).</summary>
    private void Changed() => L.Poke();
}
