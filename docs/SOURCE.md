# Source and build profile

The `source/` directory contains the MDVR additions and modified C# and project files. `BUILD-MDVR.cmd` downloads the exact UUVR standalone source at `17e9198a3cb4c92969775f2d940cd748b14680f6`, overlays these files, and builds `Uuvr.dll` and `Uuvr.Patcher.dll` with the `legacy-il2cpp` configuration. The configuration name identifies the reference assemblies used for the build. The target game uses Unity 6 and the OpenVR provider through the engine’s XR subsystem API.

The prepared source tree and DLLs are in `.local/builds/<build-id>/`. `.local/active-build.txt` points to the latest successful build. Setup compares the saved input and output checksums before reusing a build. Edit the files in `source/` for subsequent builds. The complete base source, references, OpenVR action profiles and native plugins are obtained locally from the pinned upstream archive. [UUVR standalone source](https://github.com/nikescar1/uuvr-standalone/tree/17e9198a3cb4c92969775f2d940cd748b14680f6) · [Original UUVR project](https://github.com/Raicuparta/uuvr)

## How the offline build fits together

Master Duel uses **Unity IL2CPP**. Unity compiles the game's managed code to native code in `GameAssembly.dll`. BepInEx and Il2CppInterop use the local game and its `global-metadata.dat` to generate managed wrappers in `BepInEx/interop`, which the C# mod uses to call game and engine types. An interop cache belongs to the game and runtime versions that generated it.

| Area | Where to start |
| --- | --- |
| Offline game | The launcher checks YgoMaster's local settings and opens `YgoMasterClient.exe` from the separate game copy. YgoMaster handles the local server, save data and progression. [Launcher](../tools/Launch-Mdvr.ps1) |
| VR startup and shutdown | The BepInEx patcher checks **VR Mode** and headset availability before staging the OpenVR provider. The plugin binds the mode and starts the Unity-side lifecycle. The core coordinates readiness, activation and restoration when VR stops. [Patcher](../source/Uuvr.Patcher/UuvrPatcher.cs) · [Plugin](../source/Uuvr/UuvrPlugin.cs) · [VR lifecycle](../source/Uuvr/UuvrCore.cs) |
| Rendering | The Master Duel compositor places the game's captured UI and effect layers in VR. The local URP shader preserves alpha through post-processing so those layers compose correctly. [Compositor](../source/Uuvr/MasterDuelUiTest.cs) · [Shader build](SHADER.md) |
| Controller input | The right-hand OpenVR pose drives the pointer. The input code resolves the hit against Master Duel's UI and dispatches pointer and scroll events to its controls. [Controller input](../source/Uuvr/MasterDuelAirMouse.cs) · [UI dispatch](../source/Uuvr/MasterDuelUiInput.cs) |
| Spectator view | SteamVR supplies the headset image. The launcher can keep its preview or an OBS projector visible while Windows focus stays with the game. [Window helper](../tools/MdvrMonitor.ps1) · [Spectator setup](PLAY.md#show-the-headset-view-on-the-monitor) |

`SETUP-MDVR.cmd` installs the UUVR components through `Install-Mdvr.ps1`. At game startup, the preloader stages the OpenVR payload after the VR mode and headset checks. The `legacy-il2cpp` build still includes the older device-list patch for Unity settings files such as `globalgamemanagers`. If the selected settings file is a compressed Unity bundle, the preloader skips that patch. The Unity 6 VR path uses XR subsystems at runtime. [Installer](../tools/Install-Mdvr.ps1) · [Patcher](../source/Uuvr.Patcher/UuvrPatcher.cs)

Reproduce changes in the offline YgoMaster copy. Check `BepInEx/LogOutput.log` for loader and interop failures, and `BepInEx/plugins/UUVR/uuvr-trace.log` for XR, compositor and focus messages. For a missed UI target, press **F8** with that screen open. When touching the XR lifecycle, keep the early Off and no-headset checks and verify that shutdown restores the original camera and input state. [Collect a report](PLAY.md#collect-a-report)

## Tested dependency profile

| Layer | Version or source |
| --- | --- |
| Game | Windows x64, Unity `6000.3.18f1`, URP `17.3.0`, Direct3D11 |
| Local game runner | YgoMaster `v1.81` plus its Mono add-on |
| Build | .NET 8 SDK, `legacy-il2cpp`, BepInEx Unity IL2CPP `6.0.0-be.692` compile references |
| Game runtime | BepInEx Unity IL2CPP Windows x64 `6.0.0-be.793` with its bundled Cpp2IL, AsmResolver and Il2CppInterop.Generator `1.5.3` |
| Runtime overlays | Il2CppInterop Common, Runtime and HarmonySupport `1.6.0-ci.1183` and TerraFX.Interop.Windows `10.0.22621.2` from its `net6.0` assembly |
| Offline interop generation | BepInEx Unity base library archive `6000.3.18.zip` and the installed game’s own IL2CPP metadata |
| VR runtime | Windows SteamVR, OpenVR x64 from the pinned UUVR standalone source |
| Shader | Unity Editor `6000.3.18f1`, URP `17.3.0`, Windows x64 AssetBundle |

The profiles in `tools/Profile.psd1` record the download URLs and SHA-256 checksums. The local runtime overlays were compared byte for byte with the MD50 runtime. Preserve the BepInEx generator, Cpp2IL and AsmResolver versions in the base archive when diagnosing interop. NuGet restores build references from `api.nuget.org` and `nuget.bepinex.dev`. A `NU1603` warning for the older compile references’ Cpp2IL constraint can appear even when the build succeeds.

## Local release checks

The source build has been verified from a standalone copy of this folder using the public UUVR archive. Installation, repeat installation, update and rollback have been exercised against a fixture folder using the public runtime archives and locally built DLLs. The shader recipe reproduces the normalized shader text of the tested MD50 recipe. A new Unity Editor bundle build and the complete first run on a newly prepared Windows installation require local verification with the game and a headset.

The fork preserves the MD50 compositor, the OpenVR lifecycle and the native pointer dispatch. Follow-up fixes added the Off and no-headset gates, offline installer and launcher, SteamVR and OBS spectator window handling, and Duel Starter and Deck input support. The source snapshot includes the fixes through `476dbc1a05de913da7587621e4c9bd0f91e4f20d` in the development history. Packaged for a source-only handoff on 7 December 2026.
