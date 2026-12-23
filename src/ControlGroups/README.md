# Control Groups

Named sets of blocks on your ship that you switch on or off together: a bank of thrusters, the lights, the trackers.
Any block with an on/off button in its menu can be in a group.

## Using it
Sit in a pilot seat and open **Groups** on the toolbar.
1. **+ New group** makes a group and starts selecting.
2. **Select** (or **Done**) turns block selection on or off for a group. While it is on, click a block in the 3D view
   to add it, and click it again to take it out. It uses the game's own hover, so only blocks within your reach can be picked. Free the cursor with the game's free-mouse key, or just aim the
   crosshair. Clicks don't reach the game's tools meanwhile. The group's blocks keep the game's green outline
   highlight while you select; the block under the cursor gets the game's own hover highlight. **Esc** finishes.

![Selecting blocks for a group: the group's docking clamps are outlined in green](images/selecting.png)

3. **Switch** turns the group off if any of its blocks is on, otherwise on. **set key** binds a key (Ctrl, Shift and Alt
   allowed; Esc cancels, Backspace clears). Pick keys the game doesn't use.
4. `–` in the title bar shrinks the window to just the group buttons.

![The compact window, with a group on and a group off](images/compact.png)

The count beside a group is how many of its blocks are on the ship now (`present/total` if some are gone, for example
a part that split off).

Removing a block (build mode, or it gets destroyed) takes it out of its groups.

## Where the groups live
Groups belong to a cockpit and are saved with the save game, so every seat has its own, and they follow the cockpit if
the ship splits. Blocks are remembered by their position in the ship: after docking-weld merges a group may need to be
picked again.

# For mod developers
`GroupsMod` is the logic (switching, hotkeys, selection mode), `GroupStore` the per-cockpit data (`BlockData<CockpitGroups>`),
`GroupsWindow` the UI. It reads input through `RawInput`, claims clicks with `InputGate.ClaimWorldClicks` while
selecting, and picks blocks with `WorldPick.NearestOnScreen()`. Switching sets `ISwitchable.IsSwitchedOn`, which is what the block menu button sets.
