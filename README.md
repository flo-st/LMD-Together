# LMD-Together

A multiplayer mod for Lonely Mountains: Downhill that lets you ride together with friends.

![Group jump](docs/group-jump.avif)

## Features

- Online multiplayer for up to 8 riders via Steamworks (no collisions)
- Ride selection synchronized with the host
- Live standings, results and win counts
- Chat with and spectate other riders

_Optional, enable in Lobby rules:_

- Kick and banana skills

## Supported Mods

- [LMD-Camera](https://github.com/flo-st/LMD-Camera)
- [LMD-Custom-Rides](https://github.com/visual-gh/LMD-Custom-Rides)
- [LMD-Drone](https://github.com/visual-gh/LMD-Drone)
- [LMD-Freestyler](https://github.com/visual-gh/LMD-Freestyler)
- [LMD-Mod-Menu](https://github.com/visual-gh/LMD-Mod-Menu)

## Installation

1. Extract the contents of `MelonLoader.x64.zip` from the latest [MelonLoader release](https://github.com/LavaGang/MelonLoader/releases) into your game folder
2. On Linux, add `WINEDLLOVERRIDES="winhttp=n,b" %command%` to the game's Steam launch options
3. Download the latest [Facepunch.Steamworks release](https://github.com/Facepunch/Facepunch.Steamworks/releases)
4. Place `Facepunch.Steamworks.Win64.dll` and `steam_api64.dll` from its `Release/net6.0` folder in your game's `UserLibs` folder
5. Download the latest [LMD-Together release](https://github.com/flo-st/LMD-Together/releases), everyone in a lobby needs the same version
6. Place `LMD-Together.dll` in your game's `Mods` folder
7. Launch the game

## Usage

### Lobby

Create or join a lobby in the Multiplayer menu. Ready up to follow the host, then pick a bike and ready up again. The ride starts once everyone is ready. Spectate others by finishing or setting your role to spectator.

| Action           | Key   | Controller |
| ---------------- | ----- | ---------- |
| Multiplayer menu | `Tab` | `Start`    |
| Ready up         | `R`   | `Y`        |
| Chat             | `T`   | `Back`     |
| Spectate         | `F`   | `LB`       |

### Skills

The host can enable skills in Multiplayer menu -> Lobby rules. Skills don't make anyone faster, so times still count towards leaderboards.

| Action            | Key       | Controller  |
| ----------------- | --------- | ----------- |
| Kick left / right | `Q` / `E` | `LS` / `RS` |
| Drop banana       | Tap `B`   | Tap `X`     |
| Throw banana      | Hold `B`  | Hold `X`    |

## Configuration

- Settings are in `UserData/LMD-Together.cfg`
- `Rule` settings apply to lobbies you host
- Hotkeys use Unity [KeyCode](https://docs.unity3d.com/ScriptReference/KeyCode.html#fields) names

## Building

1. Install the [.NET SDK](https://dotnet.microsoft.com/download) (6.0 or newer)
2. Set up MelonLoader and Facepunch.Steamworks as in Installation and launch the game once
3. Run `dotnet build -c Release` to build the mod into your `Mods` folder

If the game isn't in `..\..\SteamLibrary\steamapps\common\Lonely Mountains - Downhill`, add `-p:GameDir="<game folder>"`.

---

Unofficial mod, not affiliated with or endorsed by Megagon Industries.

Drone ported from [LMD-Drone](https://github.com/visual-gh/LMD-Drone).\
Icons from [Tabler Icons](https://github.com/tabler/tabler-icons) and [Iconoir](https://github.com/iconoir-icons/iconoir).\
Licensed under MIT, see [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
