# Astario mods

Small BepInEx (IL2CPP) mods for Astario. Not affiliated with the developers of the game.

**Just want to play with them?** Follow [INSTALL.md](INSTALL.md). You don't need to build anything.

## Mods
| Mod | What it does |
|---|---|
| [Accel Limiter](src/AccelLimiter/README.md) | Holds the thrust limiters at the values that give a target acceleration in each direction. |
| [Control Groups](src/ControlGroups/README.md) | Named sets of blocks on a ship, picked by clicking them in the world and switched on or off together. |
| [Common](src/Common/README.md) | Required by the other mods: the toolbar, windows, input handling and per-save mod data. |

## Layout
Each mod is its own BepInEx plugin, with its own project and README under `src/`. They all depend on Common.

```
src/Common/             the shared plugin
src/AccelLimiter/       the acceleration limiter
src/ControlGroups/      control groups
site/                   builds the player-facing web page from the READMEs
tools/release.ps1       builds the release zip and publishes it
Directory.Build.props   shared build settings, game references (GameDir)
Directory.Build.targets deploy to BepInEx/plugins/AstarioMods
```

## Build from source
Requirements: BepInEx 6 (IL2CPP) installed in the game and run once, and the .NET SDK (6 or later). The build
references assemblies that BepInEx generates from your copy of the game.

1. Copy `Local.props.example` to `Local.props` and set `GameDir` to your Astario folder. You can also set the
   `ASTARIO_DIR` environment variable or pass `-p:GameDir=...` instead.
2. Run `dotnet build -c Release`. It builds every mod and copies the dlls into
   `BepInEx/plugins/AstarioMods/`. The copy only warns while the game is running, because the game locks the dlls.

To write a new mod, see [Adding a mod](src/Common/README.md#adding-a-mod).

## Releasing
`tools/release.ps1 -Version 0.1.0` builds, packs `AstarioMods.zip` and creates the GitHub release `v0.1.0` with `gh`.
Commit and push first. `-NoPublish` only makes the zip, in `bin/release/`. INSTALL.md and the web page link to the
latest release's `AstarioMods.zip`, so keep that file name.

## Web page
The [Pages workflow](.github/workflows/pages.yml) builds the page from [INSTALL.md](INSTALL.md) and each
`src/*/README.md` on every push to `main`, so edit those files, not HTML. A README's "For mod developers" section is
left out. Enable it once with **Settings → Pages → Source: GitHub Actions**.

To preview it, run `pip install -r site/requirements.txt`, then `python site/build.py`, and open `_site/index.html`.
