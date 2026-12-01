# Pappy-TacticalSelector

![Tactical Selector](docs/banner.png)

A BepInEx client mod for SPT 4.1.x. Hold your tactical device key to pick **one** light, laser or combo device on your weapon from a radial menu, instead of toggling all of them at once.

## Features

- **Tap T**: vanilla behavior, toggles all devices.
- **Hold T** (0.25 s by default): a radial menu opens with a card for each device on the current weapon (item icon, type, name, ON/OFF state and mode pips). Camera look freezes while the menu is open; move the mouse toward a card.
  - **Release T on a card**: toggles only that device.
  - **Release T in the center**: cancels.
  - **Left click**: toggles the hovered device and keeps the menu open.
  - **Right click**: cycles the hovered device to its next mode (for example visible / IR on combo units).
- Only opens when the weapon has 2 or more devices (configurable). With fewer, T works like vanilla.
- Stays out of the way if your in-game tactical setting is "Hold", or if your Tactical device key binding differs from the mod's key.

## Screenshots

![Demo: hold T, pick a device](docs/demo.gif)

![Hold T: the menu shows each device on your weapon](docs/menu-light-on.jpg)

![Hover a device to pick just that one](docs/menu-pick-laser.jpg)

## Fika

Works with Fika. Every change goes through the game's own `SetLightsState` call, which Fika already syncs, so other players see your lights and lasers change. The mod only acts on your own player. Each player who wants the menu installs it; players without it are not affected.

## Requirements

- SPT 4.1.x (built and tested on 4.1.6)
- BepInEx (included with SPT)

## Install

1. Download `Pappy-TacticalSelector-1.2.1.zip` from the [Releases](../../releases) page.
2. Open your SPT folder (the one with `EscapeFromTarkov.exe`).
3. Extract the zip straight into that folder. You should end up with `BepInEx\plugins\Pappy-TacticalSelector\Pappy.TacticalSelector.dll`.
4. **Updating from 1.1.0 or older?** Delete the old `BepInEx\plugins\TacticalSelector` folder so the mod doesn't load twice. You can also delete the old `BepInEx\config\com.cheddarridge.tacticalselector.cfg`.
5. Start the game.

## Uninstall

Delete `BepInEx\plugins\Pappy-TacticalSelector` and `BepInEx\config\com.pappysmokepole.tacticalselector.cfg`.

## Configuration

Settings are in `BepInEx\config\com.pappysmokepole.tacticalselector.cfg`, or in-game with the BepInEx Configuration Manager (F12).

| Setting | Default | What it does |
|---|---|---|
| Enabled | true | Turns the selector on or off. |
| Tactical Key | T | Must match your in-game "Tactical device" binding. |
| Hold Time | 0.25 | Seconds to hold before the menu opens. Shorter is a vanilla tap. |
| Minimum Devices | 2 | Only open the menu when the weapon has at least this many devices. |
| Mouse Sensitivity | 12 | How fast the mouse moves the selector cursor. |
| Center Deadzone | 0.3 | Part of the ring treated as "nothing selected". |
| Menu Scale | 1 | Size of the menu. |
| Debug Logging | false | Logs selector actions to LogOutput.log. |

## Building from source

1. Install the [.NET SDK](https://dotnet.microsoft.com/download) (8.0 or newer).
2. Clone this repository.
3. Build, pointing `SPTPath` at your SPT install (defaults to `C:\SPT`):

   ```
   dotnet build src/Pappy.TacticalSelector.csproj -c Release -p:SPTPath="C:\SPT"
   ```

4. The DLL is written to `src/bin/Release/net472/Pappy.TacticalSelector.dll`.

The project references game and BepInEx DLLs straight from your SPT install (`EscapeFromTarkov_Data\Managed` and `BepInEx\core`). Those files are not included in this repository.

### How it works

- Prefix on `FirearmHandsInputTranslator.TranslateCommand` catches the ToggleTacticalDevice command and decides tap vs hold.
- Prefix on `MoveInputTranslator.TranslateAxes` zeroes look input while the menu is open.
- The menu is drawn with IMGUI and uses the game's item icons.
- Device changes are applied with `IFirearmHandsController.SetLightsState`.

## Changelog

- **1.2.1**: Performance. The mod now does no per-frame work at all unless you're holding T or the menu is open (Update/OnGUI run on a component that's only enabled then). While the menu is open, device state is read from cached components instead of rebuilding the list every frame (no per-frame allocations or localization lookups). Debug messages are only built when debug logging is on. No gameplay changes.
- **1.2.0**: Renamed to PappySmokePole-TacticalSelector (by Pappy). New plugin GUID `com.pappysmokepole.tacticalselector` (settings reset once; see Install step 4). No gameplay changes.
- **1.1.0**: Polished radial cards with item icons, ON/OFF pills, mode pips, fade-in and hover glow.
- **1.0.0**: First release.

## License

MIT. See [LICENSE](LICENSE).
