# Build the local post-processing shader

The shader preserves alpha in the URP post-processing pass used by the VR compositor. The Unity project in `shader-builder/` derives the shader from the URP package installed through Unity Package Manager. Generated shader source, Unity assets and AssetBundles belong in your local build.

## Reuse a working bundle

The cache is shared by MDVR source checkouts under your Windows account. Paste this path into File Explorer to find the bundle and its `.sha256` receipt.

```text
%LOCALAPPDATA%\MDVR\shader\6000.3.18f1-urp17.3.0\win64
```

Run `BUILD-MDVR-SHADER.cmd` to verify the pair. If you have an older source folder with a verified bundle in `.local\shader\win64`, the script copies it to Local AppData automatically. Wait for `Shader bundle already built and verified` before removing an old source folder you intend to replace.

If the bundle is in an older offline installation, import the file you have already tested with the same Unity and URP profile. Open PowerShell in the new source folder and use the path to your existing bundle.

```powershell
.\BUILD-MDVR-SHADER.cmd -ExistingBundle 'D:\Games\Master Duel Offline\BepInEx\plugins\UUVR\mdvr-uberpost-alpha.bundle'
```

This copies the known working bundle into the Local AppData cache and prepares its SHA-256 receipt. The checksum verifies the bytes that were copied. Use `SETUP-MDVR.cmd` with the same `-ExistingBundle` argument to import the bundle, prepare the DLLs, install the mod, and open the launcher in one run.

## Build a new bundle

1. Sign in to Unity Hub with a Unity account and check for an active license under **Settings → Licenses**. If you're eligible for **Unity Personal**, it is free. If sign-in did not activate it, choose **Add license → Get a free personal license** and follow the prompts. [Unity license activation](https://docs.unity.com/en-us/hub/manage-license)
2. On the Unity release page, verify that the install entry says **`6000.3.18f1`** before installing the **Windows x64 Editor**. Unity Hub has its own version number. If you have several Editors installed, check **Installs** in the Hub for the full number `6000.3.18f1`. [Exact Unity Editor release](https://unity.com/releases/editor/whats-new/6000.3.18f1) · [Install Unity Editors with the Hub](https://docs.unity.com/en-us/hub/install-editors)
3. Close the Unity Editor and double-click `BUILD-MDVR-SHADER.cmd`. For a new bundle, the script runs the included project, chooses the Windows x64 target, and streams Unity's log. Wait for `MDVR shader bundle verified` and a successful exit. The first compilation can take a while. Keep `shader-builder/Library` to reuse Unity's compiler cache.

## Build from Windows PowerShell

Open the source folder in File Explorer, type `powershell` in its address bar, and press Enter. If you installed Unity in a different folder, pass the path to the exact Editor executable.

```powershell
.\BUILD-MDVR-SHADER.cmd -UnityEditor 'C:\Program Files\Unity 6000.3.18f1\Editor\Unity.exe'
```

During a new build, the script displays Unity's log and saves it to `mdvr-shader-build.log`. The builder logs its current phase and elapsed time at each phase change. Unity exposes no reliable estimate for the remaining shader-compilation time. [Unity Editor command-line arguments](https://docs.unity3d.com/6000.3/Documentation/Manual/EditorCommandLineArguments.html)

## Build from the Unity Editor

In Unity Hub, add the existing `shader-builder` folder and open it with Editor **`6000.3.18f1`**. Check for **Universal Render Pipeline 17.3.0** and the **AssetBundle** module in **Window → Package Manager**. Select **Windows, Intel 64-bit** in **File → Build Profiles**, then choose **MDVR → Build local shader bundle**. Wait for `MDVR shader bundle verified` in the Console.

## What the builder changes

It reads `Shaders/PostProcessing/UberPost.shader` from the locally installed URP package, renames the shader to `Hidden/MDVR/UberPostAlpha`, and makes the three `_ENABLE_ALPHA_OUTPUT` preprocessor guards always true. It keeps the original properties, passes and shader keyword declarations. The project disables unused-variant stripping for the bundle so the game can select its own effects at runtime.

The builder checks the normalized input and output source hashes for this exact recipe. It publishes only a bundle that the Editor can load and verify. The headset test verifies the game’s alpha output, effects and stability.

## If the build stops

- **There is no MDVR menu.** Open the `shader-builder` folder in Unity and wait for the import. Check the Console and Package Manager for package or compilation errors.
- **The package version or shader hash differs.** Use the exact Editor version above and restore `shader-builder/Packages/manifest.json` from the source download. Let Package Manager finish before retrying.
- **The installer reports a missing bundle or checksum mismatch.** Import your known working bundle again or run `BUILD-MDVR-SHADER.cmd` to build a new one. Reopen the installer after the script reports success.

Keep the generated source and bundle on your machine, along with the applicable Unity package notices. [Unity Companion License](https://unity.com/legal/licenses/unity-companion-license)
