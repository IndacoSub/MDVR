using System;
using System.IO;
using BepInEx;
using Uuvr.ModUi;
using Uuvr.VrCamera;
using Uuvr.VrUi;
using Uuvr.VrUi.PatchModes;

#if CPP
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
#endif

namespace Uuvr;

[BepInPlugin(VrStartupSettings.PluginGuid, "UUVR", PluginVersion)]
public class UuvrPlugin
#if CPP
: BasePlugin
#elif MONO
: BaseUnityPlugin
#endif
{
    public const string PluginVersion = "0.5.14";

    public static string ModFolderPath { get; private set; } = "";

#if CPP
    public override void Load()
#elif MONO
    private void Awake()
#endif
    {
#if CPP
        UuvrTrace.Source = Log;
#else
        UuvrTrace.Source = Logger;
#endif
        var stage = "bind VR Mode";
        try
        {
            var mode = VrStartupSettings.BindMode(Config);
            if (!VrStartupSettings.IsEnabled(mode.Value))
            {
                UuvrTrace.Log("UUVR OFF: no XR startup, hooks, or VR objects.");
                return;
            }

            stage = "load configuration";
            ModFolderPath = Path.GetDirectoryName(typeof(UuvrPlugin).Assembly.Location) ?? "";
            UuvrTrace.Open(ModFolderPath, PluginVersion);
            new ModConfiguration(Config, mode);
#if CPP
            stage = "register Unity core";
            ClassInjector.RegisterTypeInIl2Cpp<UuvrCore>();
#endif
            stage = "create Unity core";
            UuvrCore.Create();
        }
        catch (Exception exception)
        {
            UuvrTrace.LogError($"UUVR initialization failed while attempting to {stage}", exception);
        }
    }

    internal static void RegisterVrComponents()
    {
#if CPP
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp<VrCameraManager>())
            ClassInjector.RegisterTypeInIl2Cpp<VrCameraManager>();
        if (UuvrCore.CameraDiagnosticsOnly || ClassInjector.IsTypeRegisteredInIl2Cpp<UuvrBehaviour>()) return;

        ClassInjector.RegisterTypeInIl2Cpp<UuvrBehaviour>();
        ClassInjector.RegisterTypeInIl2Cpp<VrCamera.VrCamera>();
        ClassInjector.RegisterTypeInIl2Cpp<VrCameraOffset>();
        ClassInjector.RegisterTypeInIl2Cpp<CanvasRedirect>();
        ClassInjector.RegisterTypeInIl2Cpp<UiOverlayRenderMode>();
        ClassInjector.RegisterTypeInIl2Cpp<VrUiCursor>();
        ClassInjector.RegisterTypeInIl2Cpp<VrUiManager>();
        ClassInjector.RegisterTypeInIl2Cpp<FollowTarget>();
        ClassInjector.RegisterTypeInIl2Cpp<UuvrPoseDriver>();
        ClassInjector.RegisterTypeInIl2Cpp<UuvrIgnoredCamera>();
        ClassInjector.RegisterTypeInIl2Cpp<CanvasRedirectPatchMode>();
        ClassInjector.RegisterTypeInIl2Cpp<ScreenMirrorPatchMode>();
        ClassInjector.RegisterTypeInIl2Cpp<UuvrMenu>();
        ClassInjector.RegisterTypeInIl2Cpp<ThingDisabler>();
#endif
    }
}
