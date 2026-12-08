# Third-party notices

## Yu-Gi-Oh! MASTER DUEL

Konami Digital Entertainment develops and publishes Yu-Gi-Oh! MASTER DUEL. The game's official notice credits ©2020 Studio Dice/SHUEISHA, TV TOKYO, KONAMI and ©2026 Konami Digital Entertainment. The game, characters, artwork, audio, trademarks and other game content are the property of their respective rights holders. [Konami's Master Duel site](https://www.konami.com/yugioh/masterduel/) · [Official Steam copyright notice](https://store.steampowered.com/app/1449850/YuGiOh_Master_Duel/?l=english)

MDVR ships **zero Master Duel assets**. Your installed game supplies all game files and content. This project supplies the mod source, tooling and documentation for a separate offline YgoMaster copy.

Konami's game terms restrict modifications of the application. This project is intended for local offline play through YgoMaster. Keep the Steam installation unmodified for official play. [Konami's Master Duel terms](https://store.steampowered.com/eula/1449850_eula_0)

## Mod code and external components

Universal Unity VR is copyright ©2024 Raicuparta. The MDVR source overlay uses nikescar1's standalone fork of UUVR. The distributed UUVR modifications are covered by the GNU General Public License, version 3 or later (`GPL-3.0-or-later`). [Original UUVR project](https://github.com/Raicuparta/uuvr) · [Pinned UUVR standalone source](https://github.com/nikescar1/uuvr-standalone/tree/17e9198a3cb4c92969775f2d940cd748b14680f6) · [GNU GPLv3 license text](LICENSE) · [MDVR source and build profile](docs/SOURCE.md)

Users obtain these separate components from their respective authors.

| Component | Origin |
| --- | --- |
| Master Duel game and content | [Konami’s Steam release](https://store.steampowered.com/app/1449850/) |
| YgoMaster and its Mono runtime add-on | [YgoMaster releases](https://github.com/pixeltris/YgoMaster/releases) |
| BepInEx, Doorstop and bundled dependencies | [BepInEx bleeding-edge build 793](https://builds.bepinex.dev/projects/bepinex_be/793) |
| Il2CppInterop runtime packages | [BepInEx Il2CppInterop](https://github.com/BepInEx/Il2CppInterop/tree/d4535df0840963916a6bd2df2d935453e035b9eb) |
| TerraFX.Interop.Windows | [NuGet](https://www.nuget.org/packages/TerraFX.Interop.Windows/10.0.22621.2) |
| OpenVR provider and controller profiles | [UUVR standalone archive](https://github.com/nikescar1/uuvr-standalone/tree/v0.5.14) and [Valve OpenVR](https://github.com/ValveSoftware/openvr) |
| URP shader used as local build input | [Unity Graphics and its Unity Companion License](https://github.com/Unity-Technologies/Graphics) |

The game, upstream binaries, Unity package source, generated interop assemblies and generated shader bundle are local inputs and outputs. This source repository contains the mod source changes and the tooling to obtain or build those files locally. The license of each external package governs that package.
