# Master Duel VR

MDVR adds spatial menus and duel controls, a right-hand pointer, and a desktop launcher to a local, offline YgoMaster copy of Master Duel.

**AI-assisted development.** AI helped write and review the MDVR source changes, tools, and documentation, including this README.

**VR headset required.** For desktop-only offline play, install YgoMaster on its own. [YgoMaster](https://github.com/pixeltris/YgoMaster)

> **Source-only distribution.** This repository contains **zero Master Duel assets**. It ships the mod source, build tools and documentation. Game executables, card art, models, textures, logos, audio and game data come from your own Steam copy. The shader bundle and interop assemblies are generated locally.

Keep the original Steam installation unmodified for official play. Use a separate folder for YgoMaster. [Konami's Master Duel terms](https://store.steampowered.com/eula/1449850_eula_0)

## Can I run it?

**Windows x64, the Steam version of Master Duel, and a PC VR headset with SteamVR are required.** The reference setup uses Pico 4 with Virtual Desktop. Get the headset and right-hand controller working in SteamVR before installing MDVR.

| Setup | MDVR compatibility |
| --- | --- |
| Steam Deck with SteamOS | Outside support. Steam's Deck compatibility label describes the original game. |
| Steam Deck with Windows | Untested. Windows meets the OS requirement. The headset, controller tracking and VR performance still need verification on the Deck. Valve describes the Deck as unoptimized for PC VR. [Steam Deck FAQ](https://www.steamdeck.com/en/faq) |
| Arch Linux or another Linux distribution, with Proton or Wine | Outside support. The tested setup uses a native Windows game process, Windows mod loader and Windows OpenVR provider. |
| ROG Ally or another Windows handheld | Untested. A handheld running Windows x64 can try the Windows instructions once its headset and right-hand controller work in SteamVR. VR performance depends on the hardware. |
| PlayStation 5 and a headset connected to the console | Outside support. The Steam version on a Windows PC is required. |
| PS VR2 connected to a Windows PC | Untested with MDVR. Sony documents a separate PC setup for this headset through SteamVR. [Sony's PS VR2 PC guide](https://www.playstation.com/en-us/support/hardware/pc-prepare-ps-vr2/) |
| Android or iOS version of Master Duel | Outside support. The mod uses the Windows game files from Steam. |
| Phone in a headset viewer | Outside support. Phone-based streaming would still require the Windows game on a PC, a tracked headset pose in SteamVR and a tracked controller for the pointer. |
| ReShade and other in-process graphics injectors | Outside support. These are untested and can interfere with the Direct3D rendering path used by UUVR and SteamVR. Remove them from the offline game copy before using MDVR. |

Support for setups marked **Outside support** is permanently off the roadmap. That includes the year 3000.

## Before you start

- Install [Master Duel from Steam](https://store.steampowered.com/app/1449850/), complete the tutorial and let Steam and the game finish downloading content. The supported game build uses Unity **6000.3.18f1**. The installer checks `UnityPlayer.dll` in the copy you choose.
- The .NET 8 SDK for the DLLs. [Download .NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)
- For a new shader build, install **exactly Unity Editor `6000.3.18f1` for Windows x64**. Check the full version on the download page and under **Installs** in Unity Hub. Sign in with a Unity account and check the active license in **Settings → Licenses**. **Unity Personal is free for eligible users.** [Exact Unity Editor release](https://unity.com/releases/editor/whats-new/6000.3.18f1) · [Unity license activation](https://docs.unity.com/en-us/hub/manage-license)
- On Windows 10, press **Win+R**, type `winver`, and press **Enter** to see your version and OS build. Unity lists **21H1 (build 19043)** as the minimum for the Unity 6.3 x64 Editor. **22H2 (build 19045)** is the final Windows 10 feature release. [Unity Editor requirements](https://docs.unity3d.com/6000.3/Documentation/Manual/system-requirements.html) · [Windows 10 release information](https://learn.microsoft.com/en-us/windows/release-health/release-information)
- The last Hub version reported to run on Windows 10 builds older than 21H1 is **Unity Hub 3.19.5 x64**. Those builds are outside Unity's documented Hub support.
- Space for a second copy of the game and a writable folder for MDVR on a local drive. In File Explorer, right-click the game folder and choose **Properties** to see its size. **This PC** shows the free space on each drive. Leave room for Unity and the build files too. The scripts use Windows PowerShell 5.1 for downloads and ZIP extraction.

## Download and extract MDVR

**Build MDVR yourself from source.** GitHub generates the ZIP from the repository's source files. The setup in step 2 builds the DLLs and shader on your PC, using verified local builds where available.

1. On the public MDVR repository page, click **Code → Download ZIP**.
2. Press **Win+E** to open File Explorer and select **Downloads**. If your browser saved the file elsewhere, press **Ctrl+J** in the browser and choose **Show in folder** on the download. Right-click the ZIP and choose **Extract All…**. Choose a destination you can write to, such as a folder in Documents, then click **Extract**. Use **Extract All…** for every ZIP in this guide.
3. Open the extracted folder until you see **`SETUP-MDVR.cmd`** and the **`shader-builder`** folder together. Run the scripts from there.

If File Explorer hides `.cmd`, turn on **File name extensions** under **View → Show** on Windows 11 or on the **View** tab on Windows 10.

Run the `.cmd` files as your regular Windows user. You can leave Windows Developer Mode off. If Windows blocks a script or reports **Access is denied**, follow the permission troubleshooting guide. [Windows PowerShell permissions](docs/PLAY.md#windows-powershell-permissions)

## 1. Set up the offline game

1. In Steam, open Master Duel’s **Manage → Browse local files** and close the game. In the File Explorer window, press **Alt+Up** to go up one level. Select the entire Master Duel folder and press **Ctrl+C**. Open a writable destination folder outside `steamapps`, such as `D:\Games`, and press **Ctrl+V**. In the copy window, **More details** shows Windows' progress and time estimate when available. Wait for the transfer to finish. The pasted folder is your offline copy.
2. Download `YgoMaster-v1.81.zip` from the release page and use **Extract All…**. Open the extracted folder and copy the **`YgoMaster`** folder inside it. Paste that folder next to `masterduel.exe` in the offline game copy. [YgoMaster v1.81 release](https://github.com/pixeltris/YgoMaster/releases/tag/v1.81)

Choose the top folder below when the installer or launcher asks for the offline copy.

```text
Master Duel Offline/
  masterduel.exe
  UnityPlayer.dll
  masterduel_Data/
  YgoMaster/
    YgoMasterClient.exe
    YgoMaster.exe
    YgoMasterLoader.dll
    Data/
```

When the installer asks for a folder path, open the offline folder shown above in File Explorer. Press **Alt+D** to select its address, then **Ctrl+C**. Return to the installer, paste the address with **Ctrl+V**, and press **Enter**.

Keep the v1.81 defaults in `YgoMaster\Data\ClientData\ClientSettings.json`, including `"LaunchMode": "Detours"` and an empty `MultiplayerToken`. Keep `masterduel.exe` in the top game folder. The launcher checks the launch mode and local server addresses before starting YgoMaster.

## 2. Build and install MDVR

**Use `SETUP-MDVR.cmd` for the entire installation.** This includes the UUVR installation step normally handled by the standalone `UUVR.exe`. Select the offline copy in MDVR setup.

1. Close the game and the YgoMaster server. Double-click **[SETUP-MDVR.cmd](SETUP-MDVR.cmd)** and select your offline copy.
2. The script reuses the DLLs if the build inputs and output hashes match. It checks the saved shader or lets you import a known working bundle. With no reusable shader, it builds one using the required Unity Editor. [Reuse an existing bundle](docs/SHADER.md#reuse-a-working-bundle) · [Shader build steps](docs/SHADER.md)
3. Setup downloads and verifies YgoMaster’s Mono add-on and installs its `mono` folder alongside `YgoMasterClient.exe`. This is the Windows runtime packaged in `YgoMaster-Linux-Data-v1.zip`. Setup installs the other mod files, records its changes for rollback, and opens the launcher. [YgoMaster’s BepInEx instructions](https://github.com/pixeltris/YgoMaster/blob/v1.81/Docs/BepInEx.md)

The shader and its SHA-256 receipt are saved in `%LOCALAPPDATA%\MDVR\shader\6000.3.18f1-urp17.3.0\win64`. They can be reused after deleting the sources or the offline game copy. To run the stages separately, use **[BUILD-MDVR.cmd](BUILD-MDVR.cmd)** for DLLs, **[BUILD-MDVR-SHADER.cmd](BUILD-MDVR-SHADER.cmd)** for the shader, then **[INSTALL-MDVR.cmd](INSTALL-MDVR.cmd)**.

## 3. Start the game

1. In the launcher, leave **VR Mode** on **Off** for the first test and click **Play offline in YgoMaster**. The first launch can take several minutes while BepInEx generates the interop assemblies. Close the game when the title screen is ready. Open **[LAUNCH-MDVR.cmd](LAUNCH-MDVR.cmd)** whenever you want to reopen the launcher.
2. Connect your headset and start SteamVR. On Pico with Virtual Desktop, start with SteamVR closed, connect the headset in Virtual Desktop, then start SteamVR. In the launcher select **Auto** and click **Play offline in YgoMaster**. VR starts after the title cameras and headset tracking are ready.

Point with the right controller and use the trigger to select. **F3** starts VR in Manual mode or stops the active VR session. **F10** recenters the pointer. To show the headset image on the monitor, use **Pin VR or OBS view…** to keep a SteamVR preview or OBS projector above Master Duel while the game keeps focus. [Set up the spectator view](docs/PLAY.md#show-the-headset-view-on-the-monitor) · [Common questions](docs/PLAY.md#common-questions)

## Update MDVR

For source updates, close the game and server and run **SETUP-MDVR.cmd** again. Setup looks up the saved shader in Local AppData for this Unity and URP profile.

## Uninstall MDVR and return to Steam

- **Return to official Master Duel.** Close the offline game and YgoMaster. Click **Play** in Steam from your Master Duel library entry. Steam uses the original installation you left in place during setup, so you can keep the offline copy for later.
- **Remove MDVR from the offline copy.** Close the game and YgoMaster, open **INSTALL-MDVR.cmd**, choose the offline folder and select **2 Restore last installation**. It restores the files recorded for that install or update. If you applied several updates, repeat this step for each recorded installation. YgoMaster data, logs and runtime-generated caches stay in the offline folder.
- **Remove the offline setup entirely.** Close the game and YgoMaster. Back up `YgoMaster\Data`, or the custom data folder you configured, to keep your decks and local data. Then delete the offline game folder. For a reinstall, recreate the offline copy in step 1 and run `SETUP-MDVR.cmd` again. The shader is reusable from Local AppData. The `.local` directory in the sources holds the DLL builds and downloaded dependencies.

After an interrupted install or restore, reopen **INSTALL-MDVR.cmd** and select the same offline folder. Let it recover the pending operation before launching the game. Keep `MDVR\Installations` in the offline folder until you finish restoring.

If an older mod was installed directly into Steam's game folder, back up anything from that folder you want to keep. Uninstall Master Duel through Steam and set aside any leftover files from the old installation before reinstalling into an empty game folder. Clear any custom Master Duel launch options under **Properties → General**. Steam's integrity check repairs files managed by Steam and can leave extra mod files in place. [Steam's file verification guide](https://help.steampowered.com/en/faqs/view/0C48-FCBD-DA71-93EB)

## Project status and contributions

MDVR is **good enough to play** on the reference setup. Expect some rough edges.

Contributions are welcome if you're familiar with the area you're changing. Keep pull requests focused and explain what you changed and how you checked it. For changes to VR behavior, include the headset and SteamVR setup you tested with and any relevant logs. [Technical overview and source map](docs/SOURCE.md#how-the-offline-build-fits-together) · [Collect a report](docs/PLAY.md#collect-a-report)

## Credits

- **Yu-Gi-Oh! MASTER DUEL.** Konami Digital Entertainment develops and publishes the game. The official copyright notice credits **©2020 Studio Dice/SHUEISHA, TV TOKYO, KONAMI** and **©2026 Konami Digital Entertainment**. The game and its assets belong to their respective rights holders. MDVR is an independent community project. [Official game credits](https://store.steampowered.com/app/1449850/YuGiOh_Master_Duel/?l=english)
- **Universal Unity VR.** Raicuparta created UUVR. MDVR builds on nikescar1's standalone fork. [Universal Unity VR](https://github.com/Raicuparta/uuvr) · [UUVR standalone](https://github.com/nikescar1/uuvr-standalone)
- **YgoMaster.** pixeltris and contributors develop the local game runner used by MDVR. [YgoMaster](https://github.com/pixeltris/YgoMaster)
- **MDVR.** Project direction and hands-on Pico 4 testing by Team DAIX.

See the pinned dependency versions and their origins. [Build profile](docs/SOURCE.md) · [Third-party notices](THIRD-PARTY-NOTICES.md)

## License

The UUVR-derived mod source is licensed under the **GNU General Public License, version 3 or later** (`GPL-3.0-or-later`), following UUVR's license. Separately obtained components are governed by their own licenses. [GNU GPLv3 license text](LICENSE) · [Upstream license notice](https://github.com/nikescar1/uuvr-standalone/blob/17e9198a3cb4c92969775f2d940cd748b14680f6/README.md#license)
