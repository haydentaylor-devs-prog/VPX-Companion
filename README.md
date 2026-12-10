# VPX Companion

Stretches the World of Warcraft: Forever game window across two monitors, automatically, every time the game opens.

It is the companion app for the ViewPort Expanded addon, which keeps the 3D view on one monitor and puts the map, quest list and the rest of the UI on the other. The game can't stretch its own window that far, and addons aren't allowed to run programs, so VPX Companion does that one job from outside the game.

![VPX Companion window](docs/screenshot.png)

## Download

1. Download `VPXCompanion.exe` from the [latest release](../../releases/latest). There is nothing to install.
2. Run it. Windows may show "Windows protected your PC" because the app isn't code-signed. Click **More info**, then **Run anyway**. The exe on the releases page is built by GitHub from the source code in this repository.

## Setup

1. In the game, open **Options > Graphics** and set **Display Mode** to **Windowed**.
2. In VPX Companion, click the monitors the game should cover. Your main monitor and the one to its right are picked for you.
3. Leave **Stretch the game window automatically whenever it opens** ticked, and tick **Start with Windows** if you want it ready every time.

That's it. Start the game and its window stretches across your monitors a few seconds after it opens. Closing VPX Companion's window keeps it running in the notification area; right-click the icon there to exit.

## Good to know

- **What it changes:** only the game window's title bar, size and position, the same as dragging the window yourself. It doesn't read or change the game's memory or files, and it doesn't send any keys or clicks.
- **Login and character select** stay on the left monitor you picked, so they aren't split down the middle. The window stretches as you enter the world, and goes back about 3 seconds after you log out to character select. VPX Companion tells the two apart by how many connections the game has open to Blizzard's game servers (one at character select, two in the world), the same list Windows shows in Resource Monitor. To stretch before the game builds its interface (resizing afterwards leaves some text oversized until a reload), it also notices the game saving its settings file (`WTF\Config.wtf`) at the moment you click Enter World, and stretches during the loading screen. Untick **Keep login and character select on the left monitor** to keep the window stretched all the time.
- **Keep a window above the game:** press **Win+Ctrl+T** in any window, such as a small browser or a video, and it stays above the game, so clicking into the game doesn't hide it. Press it again to stop. You can also use **Add Window...** and **Remove**. By default the windows are only kept on top while the game is the active window, so they don't cover other programs after you tab out; untick **Only while the game is the active window** to keep them on top whenever the game is open. Only the chosen windows are changed, never the game. If PowerToys' Always On Top is on, it holds Win+Ctrl+T; turn it off in PowerToys and VPX Companion picks the shortcut up within a second.
- **Monitors of different sizes:** the window becomes a rectangle around the monitors you picked, so if they aren't the same height, part of the game is off-screen. VPX Companion warns you about this. Lining the monitors up in **Windows Settings > System > Display** helps.
- **Put Window Back** gives the game its title bar back at a normal size. It stays that way until you press **Stretch Now** or restart the game.
- **If the game runs as administrator,** VPX Companion has to run as administrator too, or Windows blocks the change.
- **Other installs or games:** VPX Companion looks for `Wow.exe` in a folder whose path contains `_forever_`. Change those two fields to use it with a different install or game.
- **Settings and log** are in `%APPDATA%\VPX Companion`.

## Build from source

- `build.cmd` builds `VPXCompanion.exe` with the C# compiler included with Windows (.NET Framework 4.8). Nothing else is needed.
- `tests\run.cmd` runs the tests. A small test window flashes on your main monitor. `tests\run.cmd live` also stretches the real game window if it's running.

## License

MIT, see [LICENSE](LICENSE).

World of Warcraft is a trademark of Blizzard Entertainment, Inc. VPX Companion is a fan-made tool and is not affiliated with or endorsed by Blizzard Entertainment.
