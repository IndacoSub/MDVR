using System;
using System.Reflection;
using UnityEngine;

namespace Uuvr.VrTogglers;

public class LegacyOpenVrToggler: VrToggler
{
    private static Type? _xrSettingsType;
    private static PropertyInfo? _xrEnabledProperty;
    private MethodInfo? _loadDevice;
    private PropertyInfo? _loadedDevice;
    private string? _previousDevice;
    private bool _ownsDevice;
    private bool _enableNextFrame;

    protected override bool SetUp()
    {
        if (int.TryParse(Application.unityVersion.Split('.')[0], out var major) && major >= 2020)
        {
            UuvrTrace.LogWarning("Unity's built-in OpenVR loader is unavailable on Unity 2020 and later.");
            return false;
        }

        _xrSettingsType =
            Type.GetType("UnityEngine.XR.XRSettings, UnityEngine.XRModule") ??
            Type.GetType("UnityEngine.XR.XRSettings, UnityEngine.VRModule") ??
            Type.GetType("UnityEngine.VR.VRSettings, UnityEngine");

        _xrEnabledProperty = _xrSettingsType?.GetProperty("enabled");

        _loadedDevice = _xrSettingsType?.GetProperty("loadedDeviceName");
        _loadDevice = _xrSettingsType?.GetMethod("LoadDeviceByName", new[] { typeof(string) });
        if (_xrEnabledProperty == null || _loadedDevice == null || _loadDevice == null)
        {
            Debug.LogError("UUVR: built-in Unity VR device settings are unavailable.");
            return false;
        }

        _previousDevice = _loadedDevice.GetValue(null, null) as string;
        return _xrEnabledProperty.GetValue(null, null) is false &&
               (string.IsNullOrEmpty(_previousDevice) || _previousDevice == "None");
    }

    protected override bool EnableVr()
    {
        _ownsDevice = true;
        _loadDevice!.Invoke(null, new object[] { "OpenVR" });
        _enableNextFrame = true;
        return true;
    }

    internal override bool? IsRunning
    {
        get
        {
            if (!_ownsDevice) return false;
            if (_enableNextFrame && _loadedDevice?.GetValue(null, null) is "OpenVR")
            {
                _enableNextFrame = false;
                if (!SetVrEnabledProperty(true)) return false;
            }

            return _xrSettingsType?.GetProperty("isDeviceActive")?.GetValue(null, null) as bool?;
        }
    }

    protected override bool DisableVr()
    {
        if (!_ownsDevice) return true;
        _ownsDevice = false;
        _enableNextFrame = false;
        var disabled = SetVrEnabledProperty(false);
        _loadDevice!.Invoke(null, new object[] { _previousDevice ?? "" });
        return disabled;
    }

    private static bool SetVrEnabledProperty(bool enabled)
    {
        if (_xrEnabledProperty == null) return false;

        try
        {
            _xrEnabledProperty.SetValue(null, enabled, null);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError($"UUVR: failed to set XRSettings.enabled to {enabled}: {UuvrReflection.Describe(exception)}");
            return false;
        }
    }
}
