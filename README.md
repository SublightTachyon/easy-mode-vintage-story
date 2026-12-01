# Easy Mode for Vintage Story

Mods for an easier survival start, more generous loot, and control over an existing world's settings. Install the packages individually to pick the changes you want.

## Downloads

| Mod | What it does | Multiplayer | Download |
| --- | --- | --- | --- |
| [Easy Mode Drops](easy-mode-drops/) | Triples eligible drops and harvests, improves mob loot, doubles player damage to animals, and makes trader prices more favorable. | Server only | [1.8.0 ZIP](easy-mode-drops/easymodedrops_1.8.0.zip) |
| [Easy Mode Start](easy-mode-start/standalone/) | Automatically grants a tin bronze pickaxe, prospecting pick, hammer, and knife once per new character. | Server only | [1.0.0 ZIP](easy-mode-start/standalone/easymodestart_1.0.0.zip) |
| [Easy Mode Start for StartingKits](easy-mode-start/addon/) | Adds the same four tools as a selectable **Easy Mode** kit in character creation. Requires [Starting Kits 1.1.0](https://mods.vintagestory.at/startingkits) and its dependencies. | Client and server | [1.0.0 ZIP](easy-mode-start/addon/easymodestartkits_1.0.0.zip) |
| [Pristine Starting Clothes](pristine-starting-clothes/) | Gives new characters their class's starting clothes at 100% condition, including modded classes that use the standard outfit system. | Server only | [1.0.0 ZIP](pristine-starting-clothes/pristinestartingclothes_1.0.0.zip) |
| [World Tuning](world-tuning/) | Opens a menu for editing the current world's gameplay settings and live multipliers. | Client and server | [1.2.0 ZIP](world-tuning/worldtuning_1.2.0.zip) |

These packages are intended for Vintage Story 1.22.7. Choose one Easy Mode Start edition per world. The standalone grant applies to characters created while the mod is enabled.

## Install and play

1. In the game's Mod Manager, choose **Open Mods Folder**.
2. Copy the desired ZIP into that folder without extracting it. For multiplayer, install each package on the side listed above.
3. Reload mods or restart the game. Restart a dedicated server after installing server mods. [Vintage Story installation guide](https://wiki.vintagestory.at/Special:MyLanguage/Adding_mods)

For the StartingKits edition, select **Easy Mode** in the Starting Kits tab during character creation. To edit settings with World Tuning, run `/worldtuning menu` in chat with server administrator privileges. Some changes take effect after reloading the world.

## Build from source

The code projects use the .NET 10 SDK and reference DLLs from a local Vintage Story install. From the repo root, point `GamePath` at the directory containing `VintagestoryAPI.dll`.

```sh
VS_INSTALL="/path/to/vintagestory"
dotnet build easy-mode-drops/EasyModeDrops.csproj -c Release -p:GamePath="$VS_INSTALL"
dotnet build easy-mode-start/standalone/EasyModeStart.csproj -c Release -p:GamePath="$VS_INSTALL"
dotnet build pristine-starting-clothes/PristineStartingClothes.csproj -c Release -p:GamePath="$VS_INSTALL"
dotnet build world-tuning/WorldTuning.csproj -c Release -p:GamePath="$VS_INSTALL"
```

The StartingKits add-on is a content mod. Both starter editions use its kit JSON as the item list, so keep the `addon` and `standalone` source folders together when building.

See the [ModDB publishing guide](PUBLISHING.md) for the release checklist and upload steps.
