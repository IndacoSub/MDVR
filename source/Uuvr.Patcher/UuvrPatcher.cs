using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using BepInEx;
using BepInEx.Configuration;
using Uuvr;
#if CPP
using BepInEx.Preloader.Core.Patching;
#elif MONO
using Mono.Cecil;
#endif

#if CPP
[PatcherPluginInfo("com.raicuparta.uuvr", "UUVR", "0.1.0")]
#endif
public class Patcher
#if CPP
    : BasePatcher
#endif
{
    private static readonly List<string> GlobalSettingsFileNames =
        new()
        {
            "globalgamemanagers", "mainData", "data.unity3d"
        };

    public static IEnumerable<string> TargetDLLs { get; } = new[] { "Assembly-CSharp.dll" };

#if MONO
    public static void Patch(AssemblyDefinition assembly)
    {
    }
#endif

#if CPP
    public override void Initialize()
#elif MONO
    public static void Initialize()
#endif
    {
        var stage = "read VR Mode";
        try
        {
            var mode = ReadVrMode();
            if (!VrStartupSettings.IsEnabled(mode))
            {
                Report("UUVR preloader: OFF. Skipping XR payload and device settings.");
                return;
            }

            stage = "locate the player and XR payload";
            using var process = Process.GetCurrentProcess();
            var gameExePath = process.MainModule.FileName;
            var gamePath = Path.GetDirectoryName(gameExePath);
            var gameName = Path.GetFileNameWithoutExtension(gameExePath);
            var dataPath = Path.Combine(gamePath, $"{gameName}_Data/");
            var patcherPath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var architecture = IntPtr.Size == 8 ? "x64" : "x86";
            var sourcePlugins = Path.Combine(Path.Combine(patcherPath, "CopyToGame/Plugins"), architecture);

            stage = "check the OpenVR runtime";
            if (!OpenVrPreflight.HasHeadset(sourcePlugins, out var reason))
            {
                Report($"UUVR preloader: {reason}. Skipping XR payload and device settings.");
                return;
            }

            stage = "stage XR payload";
            var staged = CopyFilesToGame(patcherPath, sourcePlugins, dataPath);
            Report($"UUVR preloader: XR payload checked ({architecture}, {staged} file(s) staged).");
#if LEGACY
            stage = "prepare built-in Unity VR device settings";
            TryPatchLegacyVrDevices(dataPath, patcherPath);
#endif
        }
        catch (Exception exception)
        {
            Report($"UUVR preloader: failed to {stage}: {exception}");
        }
    }

#if CPP
    private void Report(string message) => Log.LogInfo(message);
#else
    private static void Report(string message) => Console.WriteLine(message);
#endif

    private static VrMode ReadVrMode()
    {
        var path = Path.Combine(Paths.ConfigPath, VrStartupSettings.PluginGuid + ".cfg");
        if (!File.Exists(path)) return VrMode.Off;
        var config = new ConfigFile(path, false) { SaveOnConfigSet = false };
        return VrStartupSettings.BindMode(config).Value;
    }

    // Adding VR devices to the global settings file is only meaningful for Unity 2019 and older,
    // where the engine reads the enabled VR device list at startup. Unity 2020+ uses XR plugin
    // management instead, and stores its settings inside a compressed bundle we can't patch this way.
    // Either way a failure here must not abort the patcher: UUVR still enables VR at runtime.
    private static void TryPatchLegacyVrDevices(string dataPath, string patcherPath)
    {
        try
        {
            var globalSettingsFilePath = GetGlobalSettingsFilePath(dataPath);

            if (IsUnityBundle(globalSettingsFilePath))
            {
                Console.WriteLine(
                    $"'{Path.GetFileName(globalSettingsFilePath)}' is a compressed Unity bundle, which means this is most likely a Unity 2020 or newer game.");
                Console.WriteLine(
                    "Skipping the legacy VR device patch, since modern Unity enables VR via the XR plugin system instead.");
                return;
            }

            var globalSettingsBackupPath = CreateGlobalSettingsBackup(globalSettingsFilePath);
            var classDataPath = Path.Combine(patcherPath, "classdata.tpk");
            PatchVR(globalSettingsBackupPath, globalSettingsFilePath, classDataPath);
        }
        catch (Exception exception)
        {
            Console.WriteLine($"Failed to apply the legacy VR device patch: {exception.Message}");
            Console.WriteLine("Continuing anyway; UUVR will still try to enable VR at runtime.");
        }
    }

    // Bundles start with a "Unity*" signature string, plain serialized asset files don't.
    private static bool IsUnityBundle(string filePath)
    {
        try
        {
            using var stream = File.OpenRead(filePath);
            var header = new byte[12];
            var read = stream.Read(header, 0, header.Length);
            if (read <= 0) return false;

            var headerText = System.Text.Encoding.ASCII.GetString(header, 0, read);

            foreach (var signature in new[] { "UnityFS", "UnityWeb", "UnityRaw", "UnityArchive" })
            {
                if (headerText.StartsWith(signature, StringComparison.Ordinal)) return true;
            }

            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string GetGlobalSettingsFilePath(string dataPath)
    {
        foreach (var globalSettingsFielName in GlobalSettingsFileNames)
        {
            var path = Path.Combine(dataPath, globalSettingsFielName);
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new Exception("Failed to find global settings file path");
    }

    private static string CreateGlobalSettingsBackup(string globalSettingsFilePath)
    {
        var backupPath = globalSettingsFilePath + ".bak";
        if (XrPayloadStaging.CopyIfMissing(globalSettingsFilePath, backupPath))
            Console.WriteLine($"Created backup in '{backupPath}'");
        return backupPath;
    }

    private static void PatchVR(string globalSettingsBackupPath, string globalSettingsFilePath, string classDataPath)
    {
        Console.WriteLine($"Using classData file from path '{classDataPath}'");

        AssetsManager am = new();
        am.LoadClassPackage(classDataPath);
        var ggm = am.LoadAssetsFile(globalSettingsBackupPath, false);
        var ggmFile = ggm.file;
        var ggmTable = ggm.table;
        am.LoadClassDatabaseFromPackage(ggmFile.typeTree.unityVersion);

        List<AssetsReplacer> replacers = new();

        // TODO: Read inputs from globalgamemanagers, store map somewhere, patch in-game?
        // AssetFileInfoEx inputManager = ggmTable.GetAssetInfo(2);
        // AssetTypeValueField inputManagerBase = am.GetATI(ggmFile, inputManager).GetBaseField();
        // AssetTypeValueField axes = inputManagerBase.Get("m_Axes").Get("Array");
        // Console.WriteLine($"#### Found axes: {axes.children.Length}, looping...");
        //
        // foreach (AssetTypeValueField? child in axes.children)
        // {
        //     int axis = child.Get("axis").value.AsInt();
        //     int type = child.Get("type").value.AsInt();
        //     int joyNum = child.Get("joyNum").value.AsInt();
        //     string? name = child.Get("m_Name").value.AsString();
        //     string? positiveButton = child.Get("positiveButton").value.AsString();
        //     string? negativeButton = child.Get("negativeButton").value.AsString();
        //     string? altNegativeButton = child.Get("altNegativeButton").value.AsString();
        //     string? altPositiveButton = child.Get("altPositiveButton").value.AsString();
        //     float gravity = child.Get("gravity").value.AsFloat();
        //     float dead = child.Get("dead").value.AsFloat();
        //     float sensitivity = child.Get("sensitivity").value.AsFloat();
        //     bool snap = child.Get("snap").value.AsBool();
        //     bool invert = child.Get("invert").value.AsBool();
        //
        //     if (string.IsNullOrEmpty(positiveButton)) continue;
        //
        //     if (!positiveButton.StartsWith("joystick")) continue;
        //
        //     Console.WriteLine($"name:{name} | positiveButton:{positiveButton} ");
        // }

        var buildSettings = ggmTable.GetAssetInfo(11);
        #pragma warning disable CS0618 // Type or member is obsolete
        var buildSettingsBase = am.GetATI(ggmFile, buildSettings).GetBaseField();
        #pragma warning restore CS0618 // Type or member is obsolete
        var enabledVRDevices = buildSettingsBase.Get("enabledVRDevices").Get("Array");
        var stringTemplate = enabledVRDevices.templateField.children[1];

        // The player can read this list before the managed plugin. Leave it flat until
        // an explicit UUVR activation selects the built-in OpenVR device.
        AssetTypeValueField[] vrDevicesList = { StringField("None", stringTemplate), StringField("OpenVR", stringTemplate), StringField("Oculus", stringTemplate) };
        enabledVRDevices.SetChildrenList(vrDevicesList);

        replacers.Add(new AssetsReplacerFromMemory(0, buildSettings.index, (int)buildSettings.curFileType, 0xffff,
            buildSettingsBase.WriteToByteArray()));

        // Stage on the same volume so a serialization failure leaves the settings
        // the player already has, including any backup from the original installer.
        var stagingPath = globalSettingsFilePath + ".uuvr-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new AssetsFileWriter(File.Create(stagingPath)))
                ggmFile.Write(writer, 0, replacers, 0);
            File.Replace(stagingPath, globalSettingsFilePath, null);
        }
        finally
        {
            if (File.Exists(stagingPath)) File.Delete(stagingPath);
        }
    }

    private static AssetTypeValueField StringField(string str, AssetTypeTemplateField template)
    {
        return new AssetTypeValueField()
        {
            children = null,
            childrenCount = 0,
            templateField = template,
            value = new AssetTypeValue(EnumValueTypes.ValueType_String, str)
        };
    }

    private static int CopyFilesToGame(string patcherPath, string sourcePlugins, string dataPath)
    {
        var copyToGameFolderPath = Path.Combine(patcherPath, "CopyToGame");
        var sourceData = Path.Combine(copyToGameFolderPath, "Data");
        var gamePluginsPath = Path.Combine(dataPath, "Plugins");
        if (!Directory.Exists(sourceData))
            throw new DirectoryNotFoundException("The UUVR XR data payload is missing.");

        // Publish the libraries before the subsystem manifests pointing to them.
        return CopyDirectory(sourcePlugins, gamePluginsPath) + CopyDirectory(sourceData, dataPath);
    }

    private static int CopyDirectory(string sourceDir, string destinationDir)
    {
        DirectoryInfo dir = new(sourceDir);

        if (!dir.Exists)
            throw new DirectoryNotFoundException($"Source directory not found: {dir.FullName}");

        Directory.CreateDirectory(destinationDir);
        int staged = 0;
        foreach (var file in dir.GetFiles())
        {
            var targetFilePath = Path.Combine(destinationDir, file.Name);
            if (XrPayloadStaging.CopyIfMissing(file.FullName, targetFilePath)) staged++;
        }

        foreach (var subDir in dir.GetDirectories())
        {
            var newDestinationDir = Path.Combine(destinationDir, subDir.Name);
            staged += CopyDirectory(subDir.FullName, newDestinationDir);
        }

        return staged;
    }

#if CPP
    public override void Finalizer() { }
#endif
}
