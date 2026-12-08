using System;
using System.IO;
using UnityEngine;

namespace Uuvr.VrTogglers;

public class VrTogglerManager
{
    private VrToggler? _toggler;

    public bool IsVrEnabled => _toggler is { IsVrEnabled: true };
    internal bool RequiresRestart => _toggler is { RequiresRestart: true };
    internal bool? IsRunning => _toggler?.IsRunning;

    internal static bool UsesOpenVr
    {
        get
        {
#if MODERN
            return ModConfiguration.Instance.PreferredVrApi.Value == ModConfiguration.VrApi.OpenVr;
#else
            return true;
#endif
        }
    }

    internal static bool CheckPreflight(VrMode mode, out string reason)
    {
        if (!VrStartupSettings.IsEnabled(mode))
        {
            reason = "VR Mode is Off";
            return false;
        }

        if (!UsesOpenVr)
        {
            reason = "OpenXR headset availability cannot be checked passively";
            return !UuvrCore.CameraDiagnosticsOnly && mode == VrMode.Manual;
        }

        return OpenVrPreflight.HasHeadset(Path.Combine(Application.dataPath, "Plugins"), out reason);
    }

    internal bool TryStart()
    {
        if (IsVrEnabled) return true;
        if (RequiresRestart) return false;
        if (!CheckPreflight(ModConfiguration.Instance.Mode.Value, out var reason))
        {
            UuvrTrace.Log($"XR startup skipped: {reason}.");
            return false;
        }

        if (SubsystemXrToggler.HasExistingXrSubsystem())
        {
            UuvrTrace.LogWarning("XR startup skipped: an XR subsystem already belongs to the game or another plugin.");
            return false;
        }

        _toggler = SelectToggler();
        UuvrTrace.Log($"XR opening {(_toggler.GetType().Name)} after preflight: {reason}.");
        return _toggler.TryStart();
    }

    private static VrToggler SelectToggler()
    {
#if MODERN
        // TODO: should never pick OpenXR on x86, since it no worky.
        return ModConfiguration.Instance.PreferredVrApi.Value switch
        {
            ModConfiguration.VrApi.OpenVr => new XrPluginOpenVrToggler(),
            ModConfiguration.VrApi.OpenXr => new XrPluginOpenXrToggler(),
            _ => throw new ArgumentOutOfRangeException(),
        };
#else
        // The legacy build also gets used for modern IL2CPP games, where Unity's built-in VR path
        // no longer exists. Those games need XR plugin management, which we can only reach by reflection.
        XrCapabilityReport.Log();

        switch (ModConfiguration.Instance.StartupMethod.Value)
        {
            case ModConfiguration.VrStartupMethod.XrPluginManagement:
                UuvrTrace.Log("VR startup method forced to XR Plugin Management");
                return new ReflectionXrPluginToggler();
            case ModConfiguration.VrStartupMethod.Subsystems:
                UuvrTrace.Log("VR startup method forced to XR subsystems");
                return new SubsystemXrToggler();
            case ModConfiguration.VrStartupMethod.Legacy:
                UuvrTrace.Log("VR startup method forced to legacy built-in VR");
                return new LegacyOpenVrToggler();
        }

        // Auto: most capable option the game actually supports.
        if (ReflectionXrPluginToggler.IsSupported())
        {
            UuvrTrace.Log("this game has XR Plugin Management, using it to start VR");
            return new ReflectionXrPluginToggler();
        }
        else if (SubsystemXrToggler.IsSupported())
        {
            UuvrTrace.Log("no XR Plugin Management, but the XR subsystem API is available; driving that directly");
            return new SubsystemXrToggler();
        }
        else
        {
            UuvrTrace.Log("no modern XR support found, falling back to the legacy VR path (only works on Unity 2019 and older)");
            return new LegacyOpenVrToggler();
        }
#endif
    }

    internal void Stop() => _toggler?.Stop();
}
