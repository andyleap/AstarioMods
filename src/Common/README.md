# Common

The shared plugin (`astariomods.common`, `AstarioMods.Common.dll`) that the other mods depend on. It changes nothing in
the game by itself. It provides:
- one toolbar for every mod,
- draggable windows,
- an input gate, so clicks and typing on the mods' UI don't reach the game,
- mod data stored with each save game,
- helpers for reading the player's ship.

## Using the toolbar and windows
- The **toolbar** is always on screen, at the top right. Each mod has a button on it. Drag the grip on its left edge to
  move it.
- To click the mods' UI while flying, free the cursor with the game's **free mouse** key (`Left Alt` by default; the
  game offers hold and toggle). The mods never change the cursor themselves.
- **Windows:** the toolbar button opens and closes a window, and `✕` closes it. Drag a window by its title to move it,
  and click it to bring it to the front. Windows stop at the screen edges. Open windows stay open, including after a restart.
- The mouse belongs to a window or the toolbar while the cursor is over it: clicks, scrolls and drags there don't reach
  the game.
- The keyboard belongs to the game, except while you type in a field. **Enter** or a click elsewhere keeps the text,
  **Esc** cancels it. The field keeps focus if the cursor locks again, so with hold-mode free mouse you can click a
  field, let go of `Left Alt` and type.

Common's settings are in `BepInEx/config/astariomods.common.cfg`: the toolbar and window positions, and
`GateRawInput`.

## Mod data in saves
Common keeps each save's mod data in an `astariomods.json` file inside that save's folder, next to the game's own
files. So the data:
- loads with the save,
- is written every time the game saves (autosave, the Escape-menu save, and saving on exit),
- is copied, moved and deleted along with the save folder.

Per-construct data (`ConstructData`) and per-block data (`BlockData`) are cleaned up on each save. An entry is dropped
when its construct is no longer in the world, or, for block data, when its block was removed or replaced. That test is safe because the world holds every entity of the save, asleep or far away included, and
construct UIDs are never reused.

Like everything else in the world, changes made since the last save are lost if you leave without saving. A section
belonging to a mod that isn't installed is kept as it was.

# For mod developers

## Adding a mod
1. Create `src/<Name>/<Name>.csproj` (copy `AccelLimiter.csproj`, which references Common with `Private="false"`)
   and add it to `AstarioMods.sln`.
2. Write a `BasePlugin` with `[BepInDependency(CommonPlugin.Guid)]`.
3. In `Load()`:
   - `ModHost.Register(IMod)` for per-frame `Update` and the `OnLeaveGame` and `OnQuit` callbacks.
   - `Toolbar.AddWindow(new ModWindow(id, title, width, draw), label, tooltip)` for a panel. `draw(ui, rect)` draws
     with `Ui` and returns the height it used.
     Its button is a toggle, lit while the window is open.
   - `Toolbar.Add(id, label, tooltip, onClick)` for a one-shot button, or
     `Toolbar.AddToggle(id, label, tooltip, isOn, set)` for one that stays lit while on.
   - `SaveData.Register<T>(key, save, load)` for data that belongs to the save game:
     - Use the mod's guid as the key.
     - `load(T?)` runs when a save is loaded. It gets `null` for a new game or a save from before the mod, and also
       on leaving the game, so reset to defaults then.
     - `save()` runs on every game save and returns the current value. Returning `null` leaves the mod out of the
       file.
     - T goes through System.Text.Json (camelCase): use public get/set properties and `[JsonIgnore]` on computed
       ones.
   - `IMod.Draw(ui)` for drawing over the 3D view (markers, banners), under the windows.
   - `InputGate.ClaimWorldClicks = true` (from `Update`, each frame) to take the left mouse button for the 3D view: the game
     gets no left clicks, but the right button and the camera still work. `WorldPick.GameHover()` gives the block the game itself
     highlights under the pointer (blocks in the player's reach), `WorldPick.NearestOnScreen(blocks)` the one of your
     blocks nearest the pointer (for those out of reach), `WorldPick.Highlight(block, good)` draws the game's highlight
     (from the `WorldPick.GameDraw` event), `WorldPick.ScreenPos(block, ...)` a block's place on screen.
     (The game's own `Manipulator.MouseHit` crashes when read through the interop, so don't use it.)
   - `BlockEvents.Removed` when a block is removed for good (build mode, destruction), but not when it only changes
     construct in a split or merge.
   - `KeyBind.Capture()` reads the next key combination, for letting the player choose a binding.
   - `new ConstructData<T>(key)` for data per ship or construct:
     - `GetOrCreate(construct, create)`, `Get`, `Set`, `Remove`, `All()`.
     - It is stored through `SaveData` under that key.
     - On every game save, entries whose construct is no longer in the world (scrapped, destroyed, merged away) are
       dropped.
     - `Fixup` normalises loaded data, and `Reloaded` fires when a save is loaded or left.
   - `new BlockData<T>(key)` for data per block (for example, settings on a cockpit), with the same API taking a
     `Block`:
     - A block is identified by (construct UID, grid position), checked against its block type.
     - When a ship splits or merges, the game moves blocks with `Block.Migrate`. A patch on it moves the data along.
     - On save, entries are dropped when the construct is gone, or when that position no longer holds a block of the
       same type.
     - The data isn't carried into blueprints.
4. Read input through `RawInput`, never `UnityEngine.Input`, or the input gate will hide it from you too.

## How the input gate works
The game reads input in two ways (as of the 2026-12-15 build):
- **Through key bindings:** `ClientSettings.Keybind.Down/Up/Held` checks `Keybind.AllowsInput()` and then calls
  `UnityEngine.Input.GetKey*`.
- **Straight from `UnityEngine.Input`:**

  | Input | Read by |
  |---|---|
  | `GetMouseButton*` | CameraController, Build, BlockPlacementScheme, BlockRemover, PaintScheme, ManipulationScheme, Map, SubBlockMenu and MouseComm.Screen (the game's own UI) |
  | `GetKey` | CameraController and BuildMenuCameraControlScheme |
  | `GetAxisRaw("Mouse X" / "Mouse Y" / "Mouse ScrollWheel")` | CameraController and FreeCamera |
  | `mouseScrollDelta` | UI.Overlay |
  | `inputString` | MouseComm.TextField |

So Common patches those `UnityEngine.Input` calls themselves, plus `Keybind.AllowsInput`. While the cursor is over
the mods' UI, while one of its drags is in progress, or while one of its fields has focus, these calls return nothing
to the game. `RawInput` bypasses the gate. The log lists the patches that went in
(`input gate: Keybind.AllowsInput, Input.GetKey, …`).
