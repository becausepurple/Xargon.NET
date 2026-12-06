# Xargon.NET

A port of **Xargon**, the 1993 DOS platform game, to .NET 10 and SDL3. All three episodes run from a single executable.

## Credits and ownership

**Xargon and everything that comes with it (the game, its graphics, levels, text, sound and music) is the intellectual property of Allen Pilgrim.** This project is an unofficial fan port.

The port was written from the original DOS source code, published at <https://github.com/dos-games/vanilla-xargon>.

## Game data is not included

This repository contains only the port's code. The game's data files are proprietary, so you supply your own: copy the original `.XR1` / `.XR2` / `.XR3` files (`GRAPHICS.XR1`, `BOARD_01.XR1`, `MAP.XR1`, `AUDIO.XR1` and the rest) into:

```
XargonNET/Assets/
```

At minimum `GRAPHICS.XR1` must be present.

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). SDL3 comes from the `SDL3-CS` NuGet packages.

```bash
git clone https://github.com/becausepurple/Xargon.NET.git
cd Xargon.NET
# put the game data in XargonNET/Assets/ (see above)
dotnet build XargonNET
```

## Running

```bash
dotnet run --project XargonNET
```

### Options

| Option | Effect |
|---|---|
| `--assets <folder>` | Use the game files in `<folder>` instead of the `Assets` folder next to the program. The folder may hold any of the three episodes; if it holds only one, the episode selection screen is skipped. File names are matched case-insensitively. |
| `--episode N` | Start episode N (1-3) and skip the selection screen; EXIT then quits. |
| `--board NAME\|N` | Start a new game in that level. Needs an episode (`--episode`, or a folder with a single episode). `5` means `board_05`. Leaving the level returns to the map. |
| `--help`, `-h` | Print the usage text. |

```bash
dotnet run --project XargonNET -- --episode 2 --board 5
dotnet run --project XargonNET -- --assets "/home/me/xargon files" --episode 1
```

On Windows, quote paths with spaces the same way: `--assets "D:\Games\My Xargon"`. Do not end a quoted path with a backslash (`"D:\Games\My Xargon\"`): the shell treats `\"` as an escaped quote. A folder name starting with `--` needs the `--assets=NAME` form.

A non-default assets folder keeps its own saves and high scores, separate from the default folder's.

Invalid arguments print an error, then the usage text, and exit with code 1.

### Controls

| Key | Action |
|---|---|
| Arrow keys | Move; Up/Down climb vines and ride lifts; Up uses doors and reads signs |
| Space or Shift | Fire |
| Ctrl or Alt | Jump |
| G | Toggle "granny mode" (half speed) while playing |
| N | Toggle sound effects |
| S / L | Save / load a game |
| B | Buy menu |
| P | Pause |
| F1 | Instructions |
| Esc or Q | Open the in-game menu (save, load, instructions, inventory, buy, granny, noise, music, quit) |
| Enter | Show the inventory while playing; choose in menus |
| Enter or Space | Choose in menus, dismiss message boxes |

### Status

Working: the three episodes' levels and map, enemies, pickups, platforms and doors, the bird and fish forms, death and checkpoints, text messages, the story and credits pages, the status bar, sound effects, saving and loading, high scores, the in-game menu, game-over screens, and the boss and episode endings.

Music is in the game: the intro song plays on the main menu and each level has its own song, switched at the same points as in the original (the map song is not restarted when you walk the map; song markers beginning `&`, the end-of-volume macro, are ignored). Songs start and loop with no fades; a missing or broken song file means silence. The in-game menu has a MUSIC on/off row (default on, not remembered between runs). Not yet done: the demo preview (the menu entry does nothing). The songs can also be played or rendered on their own with `--music` and `--music-wav` (see below).

## Tests and tools

```bash
dotnet test XargonNET.Tests
```

The tests need the game data files in `XargonNET/Assets/`.

`dotnet run --project XargonNET -- <command>` runs headless inspection commands used during development, for example `--verify` (checks that the data files decode), `--census <episode>` (lists which object kinds are implemented), `--objlist` / `--findobj` (inspect level contents) and `--page`, `--popup`, `--banner` (render screens to PNG files in the current folder). Two commands work with the music files (`SONG_<NAME>.XR<episode>`; NAME is the song id, e.g. `1`, `32`, `D`; the episode is 1-3 and defaults to 1): `--music NAME [EP] [--seconds S]` plays one song through the audio output, once, or for S seconds (looping if the song is shorter), and `--music-wav NAME [EP] FILE` renders one song to a 16-bit stereo 48 kHz WAV file. Neither opens a window.

## Layout

```
XargonNET/          the game
  Assets/           data file loaders
  Engine/           main loop, page viewer, popups, level transitions
  Objects/          object logic, player, collision
  Text/             in-game messages and strings
  Ui/               windows, menus, status bar, fonts
  Video/            software VGA screen and SDL presentation
XargonNET.Tests/    unit and integration tests
```

## License

No license has been chosen yet for the port's code. Xargon itself, including all game data, remains the property of Allen Pilgrim, and this port is derived from the source code he published under his own terms. See [NOTICE.md](NOTICE.md) for the ownership notice and those terms.
