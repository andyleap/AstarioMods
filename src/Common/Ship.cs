using System;
using System.Collections.Generic;
using Content.BlockComponents;
using Engine;
using Entities;
using Entities.Constructs;
using Math = System.Math;

namespace AstarioMods.Common;

/// <summary>
/// A thruster, the craft-frame direction it pushes (see <see cref="Ship.DirVec"/>), and its kind: the component type
/// without "Thruster" ("Ion", "Plasma", "Combustion", "Monopropellant").
/// </summary>
public readonly struct ShipThruster
{
    public readonly Thruster T;
    public readonly int Dir;
    public readonly string Kind;
    public ShipThruster(Thruster t, int dir, string kind) { T = t; Dir = dir; Kind = kind; }
}

/// <summary>
/// Reading the player's ship. MAIN THREAD ONLY.
///
/// Facts (as of the 2026-12-15 build):
/// - A thruster's block orientation gives the push direction in the construct frame:
///   <c>dir = Axis*2 + (IsNegative ? 1 : 0)</c>, i.e. 0..5 = +X,-X,+Y,-Y,+Z,-Z.
/// - Docked constructs stay separate physics bodies joined by ContactBlock clamps; the stack moves together, so its
///   mass is the sum of theirs.
/// - The pilot's seat frame: craft vector = seat orientation × seat vector (CommandSystem.Update); seat +Z forward,
///   +Y up, +X right.
/// </summary>
public static class Ship
{
    /// <summary>Directions relative to the pilot's seat, in the order of <see cref="SeatDirNames"/>.</summary>
    public const int Forward = 0, Back = 1, Up = 2, Down = 3, Right = 4, Left = 5;
    public static readonly string[] SeatDirNames = { "Forward", "Back", "Up", "Down", "Right", "Left" };
    public static readonly string[] CraftDirNames = { "+X", "-X", "+Y", "-Y", "+Z", "-Z" };

    private static readonly Dictionary<ulong, (DateTime at, int blocks, List<ShipThruster> list)> _thrusters = new();
    private static readonly Dictionary<ulong, (DateTime at, List<Modules.Docking.ContactBlock> list)> _contacts = new();

    /// <summary>The construct the local player is sitting in, if any.</summary>
    public static Construct? Focus()
    {
        try { return Player.Local?.Occupying?.construct; }
        catch { return null; }
    }

    /// <summary>The block the local player occupies (the pilot seat when flying).</summary>
    public static Block? Seat()
    {
        try { return Player.Local?.Occupying?.block; }
        catch { return null; }
    }

    public static string NameOf(Construct c)
    {
        try { return string.IsNullOrEmpty(c.Name) ? $"#{c.UID}" : c.Name; }
        catch { return "?"; }
    }

    /// <summary>Unit vector of craft direction 0..5 (+X,-X,+Y,-Y,+Z,-Z).</summary>
    public static double[] DirVec(int dir)
    {
        var v = new double[3];
        v[dir >> 1] = (dir & 1) == 0 ? 1 : -1;
        return v;
    }

    /// <summary>The construct's thrusters with their push direction (cached ~2 s or until its block count changes).</summary>
    public static List<ShipThruster> Thrusters(Construct c)
    {
        var blocks = c._blocks;
        if (_thrusters.TryGetValue(c.UID, out var e) && e.blocks == blocks.Count && (DateTime.UtcNow - e.at).TotalSeconds < 2) return e.list;
        var list = new List<ShipThruster>();
        for (int i = 0; i < blocks.Count; i++)
        {
            var blk = blocks[i];
            var t = blk?.component?.TryCast<Thruster>();
            if (t == null) continue;
            var o = blk!.orientation;
            string kind;
            try { kind = t.GetIl2CppType().Name; } catch { kind = "Thruster"; }
            if (kind.StartsWith("Thruster") && kind.Length > 8) kind = kind.Substring(8);
            list.Add(new ShipThruster(t, o.Axis * 2 + (o.IsNegative ? 1 : 0), kind));
        }
        _thrusters[c.UID] = (DateTime.UtcNow, blocks.Count, list);
        return list;
    }

    /// <summary>The construct's docking clamps (cached ~2 s).</summary>
    private static List<Modules.Docking.ContactBlock> Contacts(Construct c)
    {
        if (_contacts.TryGetValue(c.UID, out var e) && (DateTime.UtcNow - e.at).TotalSeconds < 2) return e.list;
        var list = new List<Modules.Docking.ContactBlock>();
        var blocks = c._blocks;
        for (int i = 0; i < blocks.Count; i++)
        {
            var cb = blocks[i]?.component?.TryCast<Modules.Docking.ContactBlock>();
            if (cb != null) list.Add(cb);
        }
        _contacts[c.UID] = (DateTime.UtcNow, list);
        return list;
    }

    /// <summary>Constructs docked to <paramref name="root"/>, directly or through a chain (not root itself).</summary>
    public static List<Construct> Docked(Construct root)
    {
        var result = new List<Construct>();
        var seen = new HashSet<ulong> { root.UID };
        var queue = new Queue<Construct>();
        queue.Enqueue(root);
        while (queue.Count > 0 && result.Count < 32)
        {
            var c = queue.Dequeue();
            foreach (var cb in Contacts(c))
            {
                if (cb == null || cb.WasCollected) continue;
                var other = cb.LinkedTo?.construct;
                if (other == null || !other.Exists || !seen.Add(other.UID)) continue;
                result.Add(other);
                queue.Enqueue(other);
            }
        }
        return result;
    }

    /// <summary>Wet mass (kg) of the construct plus everything docked to it, and how many constructs that is.</summary>
    public static (double kg, int count) StackMass(Construct c)
    {
        double kg = c.Mass.grams / 1000.0;
        var docked = Docked(c);
        foreach (var d in docked) kg += d.Mass.grams / 1000.0;
        return (kg, docked.Count + 1);
    }

    /// <summary>
    /// For each craft direction 0..5, the seat-relative direction (<see cref="Forward"/>…<see cref="Left"/>) it points
    /// along, or null with no seat (then use the craft directions).
    /// </summary>
    public static int[]? SeatMap()
    {
        var seat = Seat();
        if (seat == null) return null;
        Quaternion q;
        try { q = seat.orientation.Quaternion; }
        catch { return null; }
        var map = new int[6];
        for (int d = 0; d < 6; d++)
        {
            var v = Q.InvRotate(q, DirVec(d)); // craft → seat frame
            int axis = 0;
            for (int k = 1; k < 3; k++) if (Math.Abs(v[k]) > Math.Abs(v[axis])) axis = k;
            bool pos = v[axis] > 0;
            map[d] = axis switch
            {
                2 => pos ? Forward : Back,
                1 => pos ? Up : Down,
                _ => pos ? Right : Left,
            };
        }
        return map;
    }
}

/// <summary>Quaternion helpers on Engine.Quaternion (Unity convention, x,y,z,w).</summary>
public static class Q
{
    public static double[] Rotate(Quaternion q, double[] v)
    {
        double x = q.x, y = q.y, z = q.z, w = q.w;
        double tx = 2 * (y * v[2] - z * v[1]), ty = 2 * (z * v[0] - x * v[2]), tz = 2 * (x * v[1] - y * v[0]);
        return new[] { v[0] + w * tx + (y * tz - z * ty), v[1] + w * ty + (z * tx - x * tz), v[2] + w * tz + (x * ty - y * tx) };
    }

    public static double[] InvRotate(Quaternion q, double[] v) =>
        Rotate(new Quaternion { x = -q.x, y = -q.y, z = -q.z, w = q.w }, v);
}
