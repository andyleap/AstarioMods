extern alias UnityCore;
using System;
using System.Collections.Generic;
using AstarioMods.Common;
using Entities.Constructs;
using Entities.Constructs.Components;
using Color = UnityCore::UnityEngine.Color;
using KeyCode = UnityCore::UnityEngine.KeyCode;
using Rect = UnityCore::UnityEngine.Rect;
using Screen = UnityCore::UnityEngine.Screen;
using Time = UnityCore::UnityEngine.Time;
using TextAnchor = UnityEngine.TextAnchor;

namespace AstarioMods.ControlGroups;

/// <summary>
/// Runs the groups of the cockpit the player sits in: switching, hotkeys, and the selection mode in which clicking a
/// block in the world adds it to a group or takes it out. Switching sets <c>ISwitchable.IsSwitchedOn</c>, which is
/// what the block menu's on/off button sets. MAIN THREAD ONLY.
/// </summary>
internal sealed class GroupsMod : IMod
{
    public string Name => "ControlGroups";

    private readonly GroupStore _store;
    private readonly Dictionary<(int, int, int), SwitchBlock> _switchables = new();
    private ulong _cacheUid;
    private int _cacheCount = -1;
    private double _cacheAt;
    private string _status = "";
    private double _statusAt;
    private Block? _hover;

    public GroupsMod(GroupStore store)
    {
        _store = store;
        WorldPick.GameDraw += DrawMembers;
    }

    /// <summary>In the game's own highlight pass: the group's blocks in the game's "good" highlight.</summary>
    private void DrawMembers()
    {
        var g = Selecting;
        if (g == null || Ship == null) return;
        foreach (var sb in Present(g))
        {
            try { if (sb.Block.construct != null) WorldPick.Highlight(sb.Block, true); }
            catch (Exception e) { ModHost.ReportError("highlight", e); }
        }
    }

    /// <summary>The construct and cockpit the player sits in, and its groups (null when not in a seat, or none made yet).</summary>
    public Construct? Ship { get; private set; }
    public Block? Seat { get; private set; }
    public CockpitGroups? Data { get; private set; }

    /// <summary>The group whose blocks are being picked in the world, if in selection mode.</summary>
    public Group? Selecting { get; private set; }
    /// <summary>The group waiting for a key to be pressed.</summary>
    public Group? Capturing { get; private set; }

    public string Status => Time.unscaledTimeAsDouble - _statusAt < 5 ? _status : "";

    private void Say(string s)
    {
        _status = s;
        _statusAt = Time.unscaledTimeAsDouble;
    }

    // ------------------------------------------------------------------ frame

    public void Update()
    {
        var c = Common.Ship.Focus();
        var seat = Common.Ship.Seat();
        if (c == null || seat == null || !c.Exists)
        {
            Ship = null; Seat = null; Data = null; Selecting = null; Capturing = null; _hover = null;
            return;
        }
        Ship = c;
        Seat = seat;
        Data = _store.Get(seat);
        Refresh(c);
        if (Data == null) { Selecting = null; Capturing = null; return; }
        if (Selecting != null && !Data.Groups.Contains(Selecting)) Selecting = null;
        if (Capturing != null && !Data.Groups.Contains(Capturing)) Capturing = null;

        if (Capturing != null) CaptureKey();
        else if (ModHost.Ui.FocusOwner == null) Hotkeys();

        if (Selecting != null) Select();
        else _hover = null;
    }

    public void OnLeaveGame()
    {
        Selecting = null;
        Capturing = null;
        _switchables.Clear();
        _cacheCount = -1;
    }

    private void Hotkeys()
    {
        foreach (var g in Data!.Groups)
        {
            var kb = g.Bind;
            if (!kb.IsNone && kb.Down()) Say(Toggle(g));
        }
    }

    private void CaptureKey()
    {
        var g = Capturing!;
        if (RawInput.GetKeyDown(KeyCode.Escape)) { InputGate.ConsumeEscape(); Capturing = null; return; }
        if (RawInput.GetKeyDown(KeyCode.Backspace)) { g.Key = ""; Capturing = null; return; }
        if (KeyBind.Capture() is { } kb) { g.Key = kb.ToString(); Capturing = null; }
    }

    // ------------------------------------------------------------------ selection

    public void StartSelecting(Group g)
    {
        Selecting = g;
        Capturing = null;
        ModHost.Ui.CancelFocus();
        Say("");
    }

    public void StopSelecting() => Selecting = null;

    public void SetCapturing(Group? g)
    {
        Capturing = g;
        if (g != null) { Selecting = null; ModHost.Ui.CancelFocus(); }
    }

    private void Select()
    {
        var g = Selecting!;
        InputGate.ClaimWorldClicks = true;
        if (RawInput.GetKeyDown(KeyCode.Escape)) { InputGate.ConsumeEscape(); Selecting = null; return; }

        // the block the game is highlighting under the pointer
        _hover = null;
        if (!InputGate.PointerOverUi)
        {
            var game = WorldPick.GameHover();
            if (game != null && game.construct != null && game.construct.UID == Ship!.UID) _hover = game;
        }
        if (_hover == null || !RawInput.GetMouseButtonDown(0)) return;

        var p = _hover.position;
        var pos = new[] { p.x, p.y, p.z };
        if (!_switchables.TryGetValue((p.x, p.y, p.z), out var sb))
        {
            Say("That block has no on/off switch");
            return;
        }
        var existing = g.Find(pos);
        if (existing != null)
        {
            g.Members.Remove(existing);
            Say($"Removed {sb.Label}");
        }
        else
        {
            g.Members.Add(new Member { Pos = pos, Block = sb.Id });
            Say($"Added {sb.Label}");
        }
    }

    // ------------------------------------------------------------------ groups

    public Group NewGroup()
    {
        var data = _store.GetOrCreate(Seat!);
        var g = new Group { Name = data.UniqueName("Group") };
        data.Groups.Add(g);
        Data = data;
        return g;
    }

    public void Delete(Group g)
    {
        Data?.Groups.Remove(g);
        if (Selecting == g) Selecting = null;
        if (Capturing == g) Capturing = null;
    }

    /// <summary>The group's blocks that still exist on the ship.</summary>
    public List<SwitchBlock> Present(Group g)
    {
        var list = new List<SwitchBlock>();
        foreach (var m in g.Members)
            if (_switchables.TryGetValue((m.Pos[0], m.Pos[1], m.Pos[2]), out var sb) && sb.Id == m.Block) list.Add(sb);
        return list;
    }

    /// <summary>(switched on, present on the ship, in the group).</summary>
    public (int on, int present, int total) State(Group g)
    {
        var present = Present(g);
        int on = 0;
        foreach (var b in present) if (b.On) on++;
        return (on, present.Count, g.Members.Count);
    }

    /// <summary>Any block on → all off; otherwise all on. Returns a status line.</summary>
    public string Toggle(Group g)
    {
        var present = Present(g);
        if (present.Count == 0) return $"{g.Name}: no blocks on this ship";
        bool anyOn = present.Exists(b => b.On);
        foreach (var b in present)
        {
            try { if (b.Switch.IsSwitchedOn == anyOn) b.Switch.IsSwitchedOn = !anyOn; }
            catch (Exception e) { ModHost.ReportError("switching a block", e); }
        }
        return $"{g.Name}: {(anyOn ? "off" : "on")} ({present.Count} block{(present.Count == 1 ? "" : "s")})";
    }

    public void ToggleAndSay(Group g) => Say(Toggle(g));

    /// <summary>The ship's switchable blocks, rescanned about every second or when its block count changes.</summary>
    private void Refresh(Construct c)
    {
        var blocks = c._blocks;
        double now = Time.unscaledTimeAsDouble;
        if (c.UID == _cacheUid && blocks.Count == _cacheCount && now - _cacheAt < 1) return;
        _cacheUid = c.UID;
        _cacheCount = blocks.Count;
        _cacheAt = now;
        _switchables.Clear();
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            var comp = b?.component;
            if (comp == null) continue;
            var sw = comp.TryCast<ISwitchable>();
            if (sw == null) continue;
            var p = b!.position;
            string kind;
            try { kind = comp.GetIl2CppType().Name; } catch { kind = "Block"; }
            string id;
            try { id = b.id?.id ?? ""; } catch { id = ""; }
            _switchables[(p.x, p.y, p.z)] = new SwitchBlock { Block = b, Switch = sw, Pos = new[] { p.x, p.y, p.z }, Kind = kind, Id = id };
        }
    }

    // ------------------------------------------------------------------ drawing

    public void Draw(Ui ui)
    {
        var g = Selecting;
        if (g == null || Ship == null) return;

        var banner = new Rect(Screen.width / 2f - 260, 70, 520, 24);
        ui.Fill(banner, Ui.Bg);
        ui.Text(banner, $"Selecting blocks for “{g.Name}”: click a block to add or remove it · Esc to finish", Ui.Good, 12, TextAnchor.MiddleCenter);
        if (Status.Length > 0)
        {
            var line = new Rect(banner.x, banner.y + 26, banner.width, 22);
            ui.Fill(line, Ui.Bg);
            ui.Text(line, Status, 12, TextAnchor.MiddleCenter);
        }
    }
}
