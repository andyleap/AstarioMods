# Accel Limiter

Holds the thrust limiters at the values that give a target acceleration in each direction. Targets come in presets.

Plugin `astariomods.accellimiter`, `AstarioMods.AccelLimiter.dll`. It needs [Common](../Common/README.md), which
provides the [toolbar and windows](../Common/README.md#using-the-toolbar-and-windows). To install it, see
[INSTALL.md](../../INSTALL.md).

## Using it

![The acceleration limiter panel with the Docking preset active](images/panel.png)

Sit in the ship's pilot seat, pick a preset and switch on **Limit acceleration**. The panel shows one row per direction relative to the pilot seat
(Forward, Back, Up, Down, Right, Left), with these columns:
- **Target:** the acceleration you want at full input. Leave it blank (*free*) to leave that direction alone. You can
  type `0.5g` or `3` (in the panel's current units).
- **Max:** the acceleration full input gives with your own limiters, from the docked stack's mass and the thrust of
  the switched-on thrusters. It turns orange when it is below the target.
- **Limiter:** the mean thrust limiter of that direction's thrusters right now, per engine kind if there are
  several (`Ion 100 · Comb 12%`).
- **Gives:** full-input acceleration with the mod's limiters. **Now:** the thrust actually being applied.

**Compact mode:** the `–` button in the title bar shrinks the panel to **Off** and the seat's presets, small enough to
leave open. Clicking a preset selects it and switches limiting on. `≡` brings the full panel back.

![The compact preset picker](images/compact.png)

**Engine priority:** the panel has a row for each kind of thruster the ship has, in order. Use ▲/▼ to swap a kind
with its neighbour. In each direction, the thrust the target needs comes from the first kind. The next kind makes up
only what the first can't give, and so on. Kinds that aren't needed are set to 0. The default order is Ion, then
Combustion, then Monopropellant. So a gentle preset flies on ion alone, and the other engines only come in when the
target calls for more.

**Presets belong to a cockpit:** each pilot seat has its own presets, so a ship with a docking station and a main
cockpit can have different ones. A seat used for the first time gets the default presets (Gentle 0.5 g, Docking
0.2 m/s², Cruise 1 g fwd), and its active preset is remembered. The presets follow the cockpit if the ship breaks up
or merges, and they go when the cockpit does.

The mod recalculates five times a second, so it follows fuel burn, docking and undocking, and thrusters being
switched on or off. It only lowers limiters. Each thruster gets `your limiter × r`, so any ratios you set between
thrusters (for example to balance a stack) are kept.

Your own limiters are safe:
- **They come back** when a direction is freed, when the mod is switched off, when you leave the ship and when you
  leave the game.
- **Saves and blueprints keep them.** Saves and blueprints always record your limiter, never the mod's.
- **Manual changes win.** If you change a thruster's limiter in the game while the mod controls it, the mod lets that
  thruster go.

Presets are stored per cockpit, inside the save game (see [Mod data in saves](../Common/README.md#mod-data-in-saves)). The other settings are in
`astariomods.accellimiter.cfg`:
- `ThrustBasis`: `Available` (default) uses the thrust the engines can give now, which depends on fuel and power
  supply. `Nominal` uses their rated thrust.
- `ShowCraftAxes`: shows the construct axes behind each seat direction.

Limiting thrusters also limits their share of rotation torque.
