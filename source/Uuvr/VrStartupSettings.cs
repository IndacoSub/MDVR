using BepInEx.Configuration;

namespace Uuvr;

public enum VrMode
{
    Off,
    Manual,
    Auto,
}

internal static class VrStartupSettings
{
#if MODERN
    internal const string PluginGuid = "raicuparta.uuvr-modern";
#else
    internal const string PluginGuid = "raicuparta.uuvr-legacy";
#endif

    // Both the preloader and plugin bind this entry. MD50 wrote the old autostart
    // settings by default, so their presence cannot establish consent to start XR.
    internal static ConfigEntry<VrMode> BindMode(ConfigFile config) => config.Bind(
        "General", "VR Mode", VrMode.Off,
        "Off disables UUVR. Manual starts VR only on the toggle key. Auto starts once after an available OpenVR headset is detected. Restart the game to change from Off.");

    internal static bool IsEnabled(VrMode mode) => mode is VrMode.Manual or VrMode.Auto;
}

// An explicit request can follow an unsuccessful automatic attempt. A delay or an
// unavailable provider can never turn an automatic attempt into a repeating one.
internal sealed class VrStartupRequest
{
    private bool _automaticAttempted;
    private bool _manualPending;

    internal bool ManualPending => _manualPending;

    internal bool IsPending(VrMode mode) =>
        VrStartupSettings.IsEnabled(mode) && (_manualPending || (mode == VrMode.Auto && !_automaticAttempted));

    internal void RequestManual(VrMode mode)
    {
        _manualPending = VrStartupSettings.IsEnabled(mode);
    }

    internal bool Consume(VrMode mode)
    {
        if (!IsPending(mode)) return false;
        Cancel();
        return true;
    }

    internal void Cancel()
    {
        _manualPending = false;
        _automaticAttempted = true;
    }
}
