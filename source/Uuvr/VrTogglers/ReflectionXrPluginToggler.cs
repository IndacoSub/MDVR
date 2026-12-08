using System;
using System.Reflection;
using UnityEngine;

namespace Uuvr.VrTogglers;

// Instantiate an OpenVR loader for UUVR so stopping it never reconfigures
// the game's XRGeneralSettings.
public class ReflectionXrPluginToggler : VrToggler
{
    private ScriptableObject? _loader;
    private object? _typedLoader;
    private MethodInfo? _start;
    private MethodInfo? _stop;
    private MethodInfo? _deinitialize;
    private bool _initializationRequested;
    private bool _startRequested;

    private static Type? FindLoaderType() =>
        UuvrTypeFinder.FindType("Unity.XR.OpenVR.OpenVRLoader") ??
        UuvrTypeFinder.FindType("Unity.XR.OpenVR.OpenVRLoaderXR");

    public static bool IsSupported() => FindLoaderType() != null;

    protected override bool SetUp()
    {
        var type = FindLoaderType();
        if (type == null)
        {
            UuvrTrace.LogWarning("This game has no managed OpenVR loader.");
            return false;
        }

        var initialize = type.GetMethod("Initialize", Type.EmptyTypes);
        _start = type.GetMethod("Start", Type.EmptyTypes);
        _stop = type.GetMethod("Stop", Type.EmptyTypes);
        _deinitialize = type.GetMethod("Deinitialize", Type.EmptyTypes);
        if (initialize?.ReturnType != typeof(bool) || _start?.ReturnType != typeof(bool) ||
            _stop?.ReturnType != typeof(bool) || _deinitialize?.ReturnType != typeof(bool))
            return false;

#if CPP
        _loader = ScriptableObject.CreateInstance(Il2CppInterop.Runtime.Il2CppType.From(type));
        _typedLoader = UuvrReflection.CastToType(_loader, type);
#else
        _loader = ScriptableObject.CreateInstance(type);
        _typedLoader = _loader;
#endif
        if (_typedLoader == null) return false;
        _initializationRequested = true;
        return initialize.Invoke(_typedLoader, null) is true;
    }

    protected override bool EnableVr()
    {
        _startRequested = true;
        return _start!.Invoke(_typedLoader, null) is true;
    }

    protected override bool DisableVr()
    {
        if (_loader == null) return true;
        if (_startRequested && _stop!.Invoke(_typedLoader, null) is not true) return false;
        if (_initializationRequested && _deinitialize!.Invoke(_typedLoader, null) is not true) return false;

        UnityEngine.Object.Destroy(_loader);
        _loader = null;
        _typedLoader = null;
        _initializationRequested = _startRequested = false;
        return true;
    }
}
