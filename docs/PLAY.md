# Use MDVR and report an issue

## Play on the headset and monitor

Use the **Play offline in YgoMaster** button in `LAUNCH-MDVR.cmd`. In **Auto**, the mod checks for a running OpenVR session and a usable tracked headset. **Manual** waits for **F3**. **Off** starts the offline game without starting XR through the mod.

| Control | Action |
| --- | --- |
| Right-hand trigger | Point at and activate the native control. Hold it on a scrollbar to drag. |
| Right stick | Scroll a supported list or description under the pointer. |
| F3 | Request a VR start in Manual mode, or stop the active VR session. |
| F8 | Record the current cameras and the inventory of controls under the active view. |
| F10 | Recenter the pointer. |

## Show the headset view on the monitor

**Pin VR or OBS view…** keeps an existing spectator window above the game and prevents a click on that preview from taking focus. Master Duel needs Windows focus for the VR pointer. SteamVR supplies the headset image, and OBS handles any recording or streaming you configure.

1. With the headset connected, choose **Display VR View** from the SteamVR status window on the PC. If Master Duel and the preview share a monitor, use windowed or borderless mode in the game.
2. To use OBS, add a **Window Capture** source for **VR View**. Right-click that source and choose **Windowed Projector (Source)**. Position and resize the projector before pinning it. You can also use the SteamVR **VR View** window directly. [OBS projector guide](https://obsproject.com/kb/power-of-projectors)
3. In `LAUNCH-MDVR.cmd`, choose **Pin VR or OBS view…**, select the **projector window** or **VR View**, and click **Pin above game**. The launcher tries to return focus to Master Duel. If its status tells you to use **Alt+Tab**, select Master Duel with it.
4. To edit or move a pinned preview, choose it again in the launcher and click **Unpin**. If you close and reopen the preview, pin the new window again.

If the monitor speakers go quiet when VR starts, check the selected output under **Windows Settings → System → Sound**. To keep sound in the headset and send it to the room speakers, use **Audio Mirroring** in SteamVR's audio settings when available.

## Common questions

- **The build window says `Press any key to continue`. Did it work?** Check the lines above the prompt. `Plugin and patcher built` means the DLL build succeeded. If you see an error, keep the first complete error message and the name of the `.cmd` you ran.
- **Can I play Ranked in VR or select Off for official play?** MDVR is for local YgoMaster play. **Off** disables VR startup in that offline session. For Ranked and official play, close YgoMaster and launch your clean original installation from Steam.
- **Why does the installer reject the game version after I installed the right Editor?** The installer checks `UnityPlayer.dll` inside the offline copy, which comes from Master Duel. The Unity Editor is the separate tool that builds the shader. Steam updates affect the Steam installation. Keep your compatible offline copy and check the supported game profile before replacing it. [Supported build profile](SOURCE.md)
- **Why are the other Solo gates locked?** On a fresh YgoMaster save with default settings, finish all three chapters in **Solo → Tutorial** to unlock the next gates. This is normal YgoMaster progression.
- **Can I get unlimited gems?** YgoMaster lets you set a large gem balance for your local offline profile. You can spend those gems in that copy of YgoMaster. Your official Master Duel account has its own balance and progress. [YgoMaster settings](https://github.com/pixeltris/YgoMaster/blob/v1.81/Docs/Settings.md)
- **Can I move the offline copy, and where are my decks?** Close the game and move the whole offline folder. Choose its new location in `LAUNCH-MDVR.cmd`. YgoMaster keeps decks and local progress in `YgoMaster\Data`, unless you configured a custom data folder. If you move the MDVR sources, include their `.local` folder to keep your DLL builds. The shader is cached in Local AppData. [Shader cache](SHADER.md#reuse-a-working-bundle)
- **Can I install MDVR directly on a standalone headset?** The game and mod run on the Windows PC. A compatible headset connects to that PC through SteamVR. The reference Pico 4 setup uses Virtual Desktop for the connection.
- **What can I remove to free disk space?** Close Unity and the MDVR tools. Unity recreates `shader-builder\Library` when you open the project again, and the scripts can download `.local\downloads` again. To reuse your builds, keep the bundle and receipt in Local AppData, `.local\active-build.txt`, and the `.local\builds` subfolder named in that file. Keep the offline copy's `YgoMaster\Data` for saves and `MDVR\Installations` for rollback. [Shader cache](SHADER.md#reuse-a-working-bundle)

## Windows PowerShell permissions

In File Explorer, double-click `SETUP-MDVR.cmd` in the extracted source folder. The `.cmd` files open Windows PowerShell 5.1 with `-ExecutionPolicy Bypass` for that process only. Use your normal Windows account and leave Developer Mode off if it is already off. [Microsoft's PowerShell execution policy guide](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_execution_policies?view=powershell-5.1)

- **`Running scripts is disabled on this system` or `PSSecurityException`.** If you opened a `.ps1` directly, use the matching `.cmd`. If that still fails, open **Windows PowerShell** and run `Get-ExecutionPolicy -List`. The command only displays settings. If `MachinePolicy` or `UserPolicy` shows a value other than `Undefined`, that policy takes precedence over the `.cmd` process setting. On a managed PC, ask the administrator if they can approve the scripts.
- **Windows marks the ZIP as downloaded from another computer.** If the ZIP came from the MDVR repository you intended to use, right-click the ZIP in **Downloads**, open **Properties → General**, and select **Unblock → Apply** if the option appears. Then use **Extract All…** into a new folder. Unblocking the ZIP before extraction avoids carrying the download marker over to extracted files. Keep any existing `.local` build folder for reuse.
- **`Access is denied` while creating or copying a file.** Look at the path in the error. Keep the sources and the offline game copy in separate local folders you can write to, and close the game and YgoMaster before using the installer. If Windows Security reports a block, check **Protection history** for the reason.
- **Windows reports a long path or files are still syncing.** Move the complete sources to a short, writable folder on a local drive outside OneDrive or another sync folder. Select the offline game again in the launcher if you moved it too.

## First checks

| Symptom | Check |
| --- | --- |
| The launcher cannot find YgoMaster | Choose the offline folder containing `masterduel.exe` and `masterduel_Data`. Extract into that folder so there is exactly one `YgoMaster` level before `YgoMasterClient.exe`. |
| The launcher rejects the client settings | Check the `ClientSettings.json` path in the message. An existing `DataDirClient.txt` or `DataDir.txt` can redirect the client to a different folder. Restore the v1.81 local settings and use `Detours`. |
| Install or restore was interrupted | Close the game and YgoMaster and reopen `INSTALL-MDVR.cmd` on the same offline folder. If recovery reports a changed file, keep the backup path printed by the installer and review that file before retrying. |
| The first launch takes a while | Open `BepInEx/LogOutput.log` in the offline folder and wait for `Chainloader startup complete`. BepInEx generates `BepInEx/interop` from your local game. |
| The first launch cannot generate interop | Check the game’s Unity version and the runtime in [the build notes](SOURCE.md). Keep the first error from `BepInEx/LogOutput.log`. If rebuilding an existing cache, close all game processes and rename `BepInEx/interop` to a backup name before trying again. |
| The offline game shows file load errors | Check that the copied game has the content downloaded during the tutorial. Follow the [YgoMaster file load guide](https://github.com/pixeltris/YgoMaster/blob/v1.81/Docs/FileLoadError.md) for stale local data. |
| The offline copy uses ReShade or another graphics injector | Remove the injector from the offline copy with its own uninstall procedure, or recreate the offline copy from a clean Steam installation. Keep `.local` in the MDVR source folder to reuse your builds. |
| Auto stays in desktop mode | In the launcher confirm **Auto**, then check that SteamVR sees the headset and the dashboard is closed in the headset. Look for `XR startup preflight`, `XR session ready` and `AUTO START COMPLETE` in `BepInEx/plugins/UUVR/uuvr-trace.log`. If the first VR launch staged the XR files but reports no display descriptors, restart the offline game once with the headset already connected. |
| The headset works and the game window is gray | Use SteamVR’s **Display VR View** for the monitor image. |
| The pointer disappears | Return to the game window on Windows and close the SteamVR dashboard in the headset. The trace distinguishes `game not foreground` from `OpenVR input unavailable`. |
| Effects are opaque or the trace reports a shader error | Check the local bundle build in [the shader guide](SHADER.md) and open the current trace. If a failed run left `mdvr-uberpost-alpha.testing`, save the logs, close the game and verify the replacement bundle in the Unity Editor before removing the marker for a retry. |

## Collect a report

Open **`COLLECT-MDVR-LOGS.cmd`**, confirm the offline folder and choose a scenario. For a missed button or scroll gesture, choose **Input**, reproduce it and press **F8** while the view is open. Return to the collector and press Enter. It saves a summary and numbered text parts of up to 20 MiB in Documents, or in your temporary folder if Documents is unavailable. The path appears at the end of the run. The summary associates the F8 markers with their part files. To collect an event that already happened, run the following from the source folder before launching the game again.

```powershell
.\COLLECT-MDVR-LOGS.cmd -Scenario Input -SnapshotOnly
```

Use the **Mirror** scenario for the spectator view or **Crash** after a process exit. Share the summary and the relevant detail files after reviewing them. Keep generated interop, game assets and personal configuration in the offline copy.
