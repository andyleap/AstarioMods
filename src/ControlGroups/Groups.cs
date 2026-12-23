using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using AstarioMods.Common;
using Entities.Constructs;
using Entities.Constructs.Components;

namespace AstarioMods.ControlGroups;

/// <summary>One block of a group: its grid position in the cockpit's construct and its block type id (so a replaced block drops out).</summary>
internal sealed class Member
{
    public int[] Pos { get; set; } = new int[3];
    public string Block { get; set; } = "";

    public bool At(int[] p) => Pos[0] == p[0] && Pos[1] == p[1] && Pos[2] == p[2];
}

/// <summary>A named set of switchable blocks, toggled together, with an optional key.</summary>
internal sealed class Group
{
    public string Name { get; set; } = "Group";
    /// <summary>Key bind text ("Ctrl+Alpha1", "F7"); "" = none.</summary>
    public string Key { get; set; } = "";
    public List<Member> Members { get; set; } = new();

    [JsonIgnore] public KeyBind Bind => KeyBind.Parse(Key);

    public Member? Find(int[] p) => Members.Find(m => m.At(p));
}

/// <summary>The groups of one cockpit.</summary>
internal sealed class CockpitGroups
{
    public List<Group> Groups { get; set; } = new();

    public string UniqueName(string wanted, Group? except = null)
    {
        wanted = string.IsNullOrWhiteSpace(wanted) ? "Group" : wanted.Trim();
        string name = wanted;
        for (int n = 2; Groups.Exists(g => g != except && g.Name == name); n++) name = $"{wanted} {n}";
        return name;
    }
}

/// <summary>A switchable block on the construct (anything with the on/off button in its menu).</summary>
internal sealed class SwitchBlock
{
    public Block Block = null!;
    public ISwitchable Switch = null!;
    public int[] Pos = null!;
    public string Kind = "", Id = "";

    public bool On
    {
        get { try { return Switch.IsSwitchedOn; } catch { return false; } }
    }

    public string Label => $"{Kind} ({Pos[0]}, {Pos[1]}, {Pos[2]})";
}

/// <summary>
/// Groups per cockpit, kept with the save game (Common.BlockData, key <see cref="Key"/>): they load with the save,
/// are written when the game saves, follow the cockpit if the ship splits or docks for good, and go when it does.
/// </summary>
internal sealed class GroupStore
{
    public const string Key = ControlGroupsPlugin.Guid;

    private readonly BlockData<CockpitGroups> _data = new(Key) { Fixup = Fix };

    public event Action? Reloaded
    {
        add => _data.Reloaded += value;
        remove => _data.Reloaded -= value;
    }

    public GroupStore()
    {
        BlockEvents.Removed += Forget;
    }

    /// <summary>A block was removed from its ship (build mode, destruction): take it out of every group of that ship's cockpits.</summary>
    private void Forget(Block b)
    {
        ulong uid = b.construct.UID;
        var p = b.position;
        string id;
        try { id = b.id?.id ?? ""; } catch { id = ""; }
        int n = 0;
        foreach (var (construct, _, _, data) in _data.All())
        {
            if (construct != uid) continue;
            foreach (var g in data.Groups)
                n += g.Members.RemoveAll(m => m.Pos[0] == p.x && m.Pos[1] == p.y && m.Pos[2] == p.z && m.Block == id);
        }
        if (n > 0) ControlGroupsPlugin.Log.LogInfo($"{id} at ({p.x}, {p.y}, {p.z}) was removed: out of {n} group(s)");
    }

    public CockpitGroups? Get(Block seat) => _data.Get(seat);

    public CockpitGroups GetOrCreate(Block seat) => _data.GetOrCreate(seat, () => new CockpitGroups());

    private static void Fix(CockpitGroups c)
    {
        c.Groups ??= new();
        foreach (var g in c.Groups)
        {
            g.Name ??= "Group";
            g.Key ??= "";
            g.Members ??= new();
            g.Members.RemoveAll(m => m == null || m.Pos == null || m.Pos.Length != 3);
        }
    }
}
