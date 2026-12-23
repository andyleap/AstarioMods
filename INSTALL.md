# Installing the Astario mods

You don't need to build anything. You install BepInEx (the mod loader) once, then unzip the mods into the game folder.

These steps are for Windows and Linux (64-bit). The mods are the same files on both; only BepInEx differs. They have
only been tested on Windows.

## 1. Find your game folder
In Steam, right-click **Astario** → **Manage** → **Browse local files**. The folder that opens, the one with
the game's program in it (`Astario.exe` on Windows), is the game folder.

## 2. Install BepInEx (once)
Use BepInEx 6 build 793, the one these mods were made with.

### Windows
1. Download [BepInEx 6 be.793 for Windows](https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip).
2. Unzip it into the game folder. Afterwards `winhttp.dll` and a `BepInEx` folder sit next to `Astario.exe`.
3. Start the game once and wait for the main menu, then quit. The first start can take a few minutes while BepInEx
   sets itself up, and it needs an internet connection.

### Linux
1. Download [BepInEx 6 be.793 for Linux](https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-linux-x64-6.0.0-be.793%2Bdbc82f0.zip).
2. Unzip it into the game folder. Afterwards `run_bepinex.sh` and a `BepInEx` folder sit next to the game.
3. Make the script runnable: in a terminal in the game folder, run `chmod u+x run_bepinex.sh`.
4. In Steam, right-click **Astario** → **Properties**, and set **Launch Options** to `./run_bepinex.sh %command%`.
5. Start the game once and wait for the main menu, then quit, as on Windows.

## 3. Install the mods
1. Download [**AstarioMods.zip**](https://github.com/andyleap/AstarioMods/releases/latest/download/AstarioMods.zip)
   from the [latest release](https://github.com/andyleap/AstarioMods/releases/latest).
2. Unzip it into the game folder. The files land in `BepInEx/plugins/AstarioMods/`.
3. Start the game and load a save. A small toolbar appears at the top right.

To click it while flying, free the cursor with the game's free mouse key (`Left Alt` by default). What each mod does is
described in its own page: [Accel Limiter](src/AccelLimiter/README.md). The toolbar and windows are described under
[Common](src/Common/README.md#using-the-toolbar-and-windows).

## Updating
Close the game, download the new zip and unzip it over the old one. Your presets and settings are kept.

## Uninstalling
Close the game and delete `BepInEx\plugins\AstarioMods`. To turn off BepInEx as well, delete `winhttp.dll` from the
game folder (Windows) or clear the launch options (Linux). Your saves still load without the mods, with your own thruster limiters.

## If something is wrong
- **No toolbar:** check that `BepInEx\plugins\AstarioMods\AstarioMods.Common.dll` exists (a common mistake is
  unzipping into an extra subfolder), then look in `BepInEx\LogOutput.log` for lines mentioning *Astario Mods*.
- **No `LogOutput.log`:** BepInEx isn't loading. On Windows, check that `winhttp.dll` is next to `Astario.exe`. On Linux,
  check the launch options and that `run_bepinex.sh` is runnable.
- **Broke after a game update:** delete `BepInEx\interop` and start the game again. If it still fails, the mods
  probably need an update. [Report it](https://github.com/andyleap/AstarioMods/issues) and attach `LogOutput.log`.
