using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using Uuvr.ModUi;
using Uuvr.UnityTypesHelper;
using Uuvr.VrCamera;
using Uuvr.VrTogglers;
using Uuvr.VrUi;

namespace Uuvr;

public class UuvrCore: MonoBehaviour
{
#if CPP
    public UuvrCore(IntPtr pointer) : base(pointer)
    {
    }
#endif

    public static UuvrCore? Instance { get; private set; }

    // Master Duel uses its own compositor and tracking; bypass generic UUVR camera/UI patches.
    internal static readonly bool CameraDiagnosticsOnly = true;

    // Normal operation needs no activation hotkeys. These two are utilities;
    // screenshots retain their independent F9 handler.
    private readonly KeyboardKey _cameraReportKey = new (KeyboardKey.KeyCode.F8);
    private readonly KeyboardKey _airMouseCenterKey = new (KeyboardKey.KeyCode.F10);
    private readonly KeyboardKey _toggleVrKey = new (KeyboardKey.KeyCode.F3);
    private readonly VrStartupRequest _startup = new();
    internal bool SpatialEffectsEnabled => ModConfiguration.Instance.SpatialEffects.Value;
    private float _readySince = -1f, _nextAutoCheck, _nextStage, _stableSince = -1f;
    private int _compositorAttempts, _pointerAttempts;
    private bool _renderPoseAttempted, _startupReadyReported, _autoTrackingAttempted;
    private float _originalFixedDeltaTime;
    private float _vrStartTime = float.MaxValue;
    private float _nextHeadsetCheck, _headsetDeadline;
    private bool _preflightPassed, _sessionActive, _sessionDisabled, _restartRequired, _usesOpenVr;
    private bool _stopping, _reportedCameraCheckFailure;
    private string? _pendingStop, _lastTrackingProblem;

    private VrCameraManager? _cameraManager;
    private VrUiManager? _vrUi;
    private ThingDisabler? _thingDisabler;
    private UuvrMenu? _menu;
    private Harmony? _cameraHarmony;
    private PropertyInfo? _refreshRateProperty;
    private VrTogglerManager? _vrTogglerManager;

    public bool IsVrEnabled => _sessionActive && _pendingStop == null && VrStartupSettings.IsEnabled(ModConfiguration.Instance.Mode.Value);

    private static bool _coreCreated;

    public static void Create()
    {
        if (_coreCreated || !VrStartupSettings.IsEnabled(ModConfiguration.Instance.Mode.Value)) return;
        var host = new GameObject("UUVR");
        try
        {
            if (host.AddComponent<UuvrCore>() == null)
                throw new InvalidOperationException("Unity could not attach the UUVR core.");
            _coreCreated = true;
        }
        catch
        {
            Destroy(host);
            throw;
        }
    }

    private void Awake()
    {
        // Keep one core across title and duel scenes so scene loads cannot reset the startup gate.
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        try { StopVr("Unity removed the UUVR core"); }
        finally { Instance = null; }
    }

    private void OnApplicationQuit()
    {
        _sessionDisabled = true;
        StopVr("the game is closing");
    }

    public void ToggleVr()
    {
        var mode = ModConfiguration.Instance.Mode.Value;
        if (_sessionDisabled || _restartRequired || _stopping || _pendingStop != null || !VrStartupSettings.IsEnabled(mode)) return;
        if (_vrTogglerManager != null)
        {
            StopVr("requested by the VR toggle");
            return;
        }

        _preflightPassed = false;
        _readySince = -1f;
        _reportedCameraCheckFailure = false;
        if (_startup.ManualPending)
        {
            _startup.Cancel();
            UuvrTrace.Log("Manual XR startup cancelled.");
            return;
        }

        _startup.RequestManual(mode);
        UuvrTrace.Log("Manual XR startup requested.");
    }

    private void Start()
    {
        _vrStartTime = Time.unscaledTime + Mathf.Max(0f, ModConfiguration.Instance.VrStartDelay.Value);
        UuvrTrace.Log($"XR configuration: VR Mode={ModConfiguration.Instance.Mode.Value}.");
    }

    private void ActivateVrSession()
    {
        if (!VrStartupSettings.IsEnabled(ModConfiguration.Instance.Mode.Value))
        {
            StopVr("VR Mode changed to Off");
            return;
        }
        UuvrPlugin.RegisterVrComponents();
        _cameraManager = gameObject.AddComponent<VrCameraManager>();
        _sessionActive = true;
        _nextStage = Time.unscaledTime + .75f;
        UuvrTrace.Log("XR session ready.");

        if (CameraDiagnosticsOnly) return;
        _cameraHarmony = new Harmony(VrStartupSettings.PluginGuid + ".camera");
        _cameraHarmony.PatchAll(typeof(Patches).Assembly);
        _vrUi = TryCreate<VrUiManager>("VR UI");
        _thingDisabler = TryCreate<ThingDisabler>("thing disabler");
        _menu = TryCreate<UuvrMenu>("in-game menu");
        _refreshRateProperty = UuvrXrDevice.RefreshRateProperty;
    }

    private T? TryCreate<T>(string description) where T : UuvrBehaviour
    {
        try
        {
            return UuvrBehaviour.Create<T>(transform);
        }
        catch (Exception exception)
        {
            UuvrTrace.LogError($"failed to create the {description}, continuing without it: {exception}");
            return null;
        }
    }

    private void Update()
    {
        if (_stopping) return;
        try
        {
            if (_sessionDisabled) return;
            var mode = ModConfiguration.Instance.Mode.Value;
            if (!VrStartupSettings.IsEnabled(mode))
            {
                _sessionDisabled = true;
                StopVr("VR Mode changed to Off");
                UuvrTrace.Log("UUVR OFF: restart the game to change VR mode.");
                return;
            }
            if (_pendingStop is { } stopReason)
            {
                StopVr(stopReason);
                return;
            }
            if (_restartRequired) return;

            _toggleVrKey.Key = ModConfiguration.Instance.ToggleVrKey.Value;
            if (_toggleVrKey.UpdateIsDown()) ToggleVr();
            UpdateVrStartup(mode);
            if (_vrTogglerManager is { IsVrEnabled: true }) UpdateVrHealth();
            if (!IsVrEnabled) return;

            MasterDuelRenderPose.BeginUpdate();
            MasterDuelUiTest.RestoreTrackingFrame();
            if (StopAfterCameraRestoreFailure()) return;
            UpdateHotkeys();
            if (CameraDiagnosticsOnly)
            {
                MasterDuelScreenshot.Tick(true);
                MasterDuelUiTest.Tick();
                if (StopAfterCameraRestoreFailure() || !IsVrEnabled) return;
                UpdateMasterDuelStartup();
                if (StopAfterCameraRestoreFailure() || !IsVrEnabled) return;
                MasterDuelAirMouse.Tick(true, MasterDuelUiTest.IsActive);
                if (IsVrEnabled && MasterDuelUiTest.IsActive) MasterDuelUiInput.ReportActiveVisuals();
            }
            else UpdatePhysicsRate();
        }
        catch (Exception exception)
        {
            UuvrTrace.LogError("XR session failed in Update", exception);
            _sessionDisabled = true;
            StopVr("Unity Update failed");
        }
    }

    private void LateUpdate()
    {
        try
        {
            if (!IsVrEnabled || !MasterDuelUiTest.IsActive) return;
            MasterDuelUiTest.SyncEffectCapture();
            if (!MasterDuelUiTest.RestorationFailed) MasterDuelRenderPose.LateUpdate();
            if (MasterDuelUiTest.RestorationFailed) RequestStop("camera restoration failed", requiresRestart: true);
        }
        catch (Exception exception)
        {
            UuvrTrace.LogError("XR session failed in LateUpdate", exception);
            RequestStop("Unity LateUpdate failed");
        }
    }

    private bool StopAfterCameraRestoreFailure()
    {
        if (!MasterDuelUiTest.RestorationFailed) return false;
        _restartRequired = true;
        StopVr("camera restoration failed");
        return true;
    }

    // A render hook can gate further updates immediately. Tear it down from
    // Update, after URP has unwound its callbacks.
    internal void RequestStop(string reason, bool requiresRestart = false)
    {
        _restartRequired |= requiresRestart;
        if (!_stopping) _pendingStop ??= reason;
    }

    // A boot-scene Camera3D by itself is not evidence that the game is ready.
    // Wait for the three real screen cameras, then for a short stable interval.
    private bool TitleCamerasReady()
    {
        try
        {
            int main=0, content=0, overlay=0;
            foreach(var c in Camera.allCameras)
            {
                if(c==null||!c.enabled||c.targetTexture!=null) continue;
                if(c.name=="Camera3D") main++;
                else if(c.name=="UIContentCamera") content++;
                else if(c.name=="UIOverlayCamera") overlay++;
            }
            return main==1&&content==1&&overlay==1;
        }
        catch (Exception exception)
        {
            if (!_reportedCameraCheckFailure)
            {
                _reportedCameraCheckFailure = true;
                UuvrTrace.LogError("XR startup could not inspect the title cameras", exception);
            }
            return false;
        }
    }

    private void UpdateVrStartup(VrMode mode)
    {
        if (_vrTogglerManager != null || !_startup.IsPending(mode)) return;
        var now = Time.unscaledTime;
        if (now < _vrStartTime || now < _nextAutoCheck) return;
        _nextAutoCheck = now + .2f;
        try
        {
            if (!_preflightPassed)
            {
                if (!VrTogglerManager.CheckPreflight(mode, out var reason))
                {
                    _startup.Consume(mode);
                    UuvrTrace.Log($"XR startup skipped: {reason}. Press the VR toggle key for a new check.");
                    return;
                }
                _preflightPassed = true;
                if (CameraDiagnosticsOnly)
                    UuvrTrace.Log($"XR startup preflight passed ({reason}). Waiting for the title cameras.");
            }

            if (CameraDiagnosticsOnly)
            {
                if (!TitleCamerasReady()) { _readySince = -1f; return; }
                if (_readySince < 0f) _readySince = now;
                if (now - _readySince < 1f) return;
            }

            if (!_startup.Consume(ModConfiguration.Instance.Mode.Value)) return;
            _usesOpenVr = VrTogglerManager.UsesOpenVr;
            _vrTogglerManager = new VrTogglerManager();
            // The provider checks presence again since the headset can disconnect
            // while we wait for the game's cameras to settle.
            if (!_vrTogglerManager.TryStart())
            {
                StopVr("the provider declined startup");
                return;
            }

            _nextHeadsetCheck = now + .25f;
            _headsetDeadline = now + 8f;
            _lastTrackingProblem = null;
            UuvrTrace.Log("XR provider started. Waiting for headset tracking.");
        }
        catch (Exception exception)
        {
            UuvrTrace.LogError("XR startup failed", exception);
            StopVr("an exception during startup");
        }
    }

    private void UpdateVrHealth()
    {
        var now = Time.unscaledTime;
        if (now < _nextHeadsetCheck) return;
        _nextHeadsetCheck = now + .5f;
        try
        {
            // Headset health is independent of the right-hand controller and
            // remains available while the compositor is changing scenes.
            var displayRunning = _vrTogglerManager?.IsRunning;
            var trackingProblem = displayRunning switch
            {
                false => "the XR display has stopped",
                null => "the XR display state could not be read",
                _ => _usesOpenVr ? MasterDuelAirMouse.HeadsetTrackingProblem() : null,
            };
            if (trackingProblem == null)
            {
                if (_lastTrackingProblem != null && _sessionActive)
                    UuvrTrace.Log("XR session tracking recovered.");
                _lastTrackingProblem = null;
                _headsetDeadline = now + 8f;
                if (!_sessionActive) ActivateVrSession();
                return;
            }

            if (trackingProblem != _lastTrackingProblem)
            {
                UuvrTrace.Log($"XR session waiting: {trackingProblem}.");
                _lastTrackingProblem = trackingProblem;
            }
            if (now < _headsetDeadline && !(_sessionActive && displayRunning == false)) return;
            UuvrTrace.LogWarning($"XR stopped: {trackingProblem}.");
            StopVr(trackingProblem);
        }
        catch (Exception exception)
        {
            UuvrTrace.LogError("XR session health check or activation failed", exception);
            StopVr("the headset health check or activation failed");
        }
    }

    // Idempotent staged startup; never toggle a component that is already active.
    // Limit automatic recovery after a failure instead of retrying every frame.
    private void UpdateMasterDuelStartup()
    {
        if(!IsVrEnabled) return;
        float now=Time.unscaledTime;
        if(now<_nextStage) return;
        if(!MasterDuelUiTest.IsActive)
        {
            _stableSince=-1f; _startupReadyReported=false; _autoTrackingAttempted=false;
            if(_renderPoseAttempted) { MasterDuelRenderPose.SetRequested(false); _renderPoseAttempted=false; }
            if(MasterDuelAirMouse.IsEnabled) MasterDuelAirMouse.Stop();
            if(_compositorAttempts>=3) { StopVr("UI compositor retries exhausted"); return; }
            _nextStage=now+1.5f;
            if(!TitleCamerasReady()) return;
            _compositorAttempts++;
            UuvrTrace.Log($"MD-DIAG-35: auto compositor attempt {_compositorAttempts}/3");
            MasterDuelUiTest.Toggle();
            if(!MasterDuelUiTest.IsActive && _compositorAttempts>=3)
            {
                UuvrTrace.LogWarning("MD-DIAG-35: UI setup failed three times; returning to desktop.");
                StopVr("UI compositor retries exhausted");
            }
            return;
        }
        if(!MasterDuelAirMouse.IsEnabled)
        {
            _stableSince=-1f; _startupReadyReported=false; _autoTrackingAttempted=false;
            if(_renderPoseAttempted) { MasterDuelRenderPose.SetRequested(false); _renderPoseAttempted=false; }
            if(_pointerAttempts>=3) return;
            _pointerAttempts++; _nextStage=now+.5f;
            UuvrTrace.Log($"MD-DIAG-35: auto controller attempt {_pointerAttempts}/3");
            MasterDuelAirMouse.Toggle();
            return;
        }
        // Wait until the original controller path has received a usable pose.
        // No physical button press is required; F10 remains optional recentering.
        if(!MasterDuelAirMouse.HasCalibratedPose) return;
        if(ModConfiguration.Instance.SpatialTracking.Value && !_autoTrackingAttempted)
        {
            _autoTrackingAttempted=true;
            if(!MasterDuelUiTest.TrackingEnabled) MasterDuelUiTest.ToggleTracking();
            _nextStage=now+.25f;
            UuvrTrace.Log($"MD-DIAG-35: auto spatial tracking active={MasterDuelUiTest.TrackingEnabled}");
            return;
        }
        if(MasterDuelUiTest.TrackingEnabled && !_renderPoseAttempted)
        {
            _renderPoseAttempted=true;
            if(ModConfiguration.Instance.RenderOnlyTracking.Value) MasterDuelRenderPose.SetRequested(true);
        }
        if(!_startupReadyReported)
        {
            _startupReadyReported=true;
            UuvrTrace.Log($"MD-DIAG-35: AUTO START COMPLETE; XR={IsVrEnabled}; compositor={MasterDuelUiTest.IsActive}; pointer={MasterDuelAirMouse.IsEnabled}; spatial={MasterDuelUiTest.TrackingEnabled}; no activation keys required");
        }
        if(_stableSince<0f) _stableSince=now;
        if(now-_stableSince>=10f) { _compositorAttempts=0; _pointerAttempts=0; }
    }

    private void StopVr(string reason)
    {
        _startup.Cancel();
        _preflightPassed = false;
        if (_stopping) return;
        _pendingStop = null;
        var manager = _vrTogglerManager;
        if (manager == null) return;

        var wasActive = _sessionActive;
        // Gate the callbacks first. Restore the scene while the provider still
        // exists, then release the XR subsystems and their native handles.
        _stopping = true;
        _sessionActive = false;
        _vrTogglerManager = null;
        UuvrTrace.Log($"XR session stopping: {reason}.");

        var cleanup = new VrCleanup();
        try
        {
            if (wasActive && CameraDiagnosticsOnly)
            {
                cleanup.Run("URP tracking hook", MasterDuelRenderPose.Stop);
                cleanup.Run("controller and selectors", MasterDuelAirMouse.Stop);
                cleanup.Run("game camera stack", () => cleanup.Check("game camera stack", MasterDuelUiTest.Restore()));
                cleanup.Run("pointer visuals", () => MasterDuelPointer.DestroyVisuals(cleanup));
                cleanup.Run("URP alpha hook", MasterDuelAlphaProbe.Stop);
                cleanup.Run("screenshot tracking", MasterDuelScreenshot.Reset);
            }
            else if (_usesOpenVr)
            {
                cleanup.Run("OpenVR input bindings", MasterDuelAirMouse.ClearRuntimeBindings);
            }
            cleanup.Run("camera hook", () => _cameraHarmony?.UnpatchSelf());
            _cameraHarmony = null;
            cleanup.Run("camera components", () => { if (_cameraManager != null) _cameraManager.ReleaseCameras(); });
            cleanup.Run("camera manager", () => { if (_cameraManager != null) { _cameraManager.enabled = false; Destroy(_cameraManager); } });
            cleanup.Run("VR UI", () => { if (_vrUi != null) { _vrUi.gameObject.SetActive(false); Destroy(_vrUi.gameObject); } });
            cleanup.Run("component overrides", () => { if (_thingDisabler != null) { _thingDisabler.gameObject.SetActive(false); Destroy(_thingDisabler.gameObject); } });
            cleanup.Run("menu cursor state", () => { if (_menu != null && UuvrMenu.IsOpen) _menu.ToggleOpen(); });
            cleanup.Run("VR menu", () => { if (_menu != null) Destroy(_menu.gameObject); });
            _cameraManager = null;
            _vrUi = null;
            _thingDisabler = null;
            _menu = null;

            cleanup.Run("physics timestep", () => { if (_originalFixedDeltaTime > 0) Time.fixedDeltaTime = _originalFixedDeltaTime; });
            _originalFixedDeltaTime = 0;
        }
        finally
        {
            cleanup.Run("XR provider", manager.Stop);
            _restartRequired |= cleanup.Failed || manager.RequiresRestart;
            _stopping = false;
        }

        _lastTrackingProblem = null;
        _readySince = _stableSince = -1f;
        _compositorAttempts = _pointerAttempts = 0;
        _renderPoseAttempted = _startupReadyReported = _autoTrackingAttempted = false;
        if (_restartRequired) UuvrTrace.LogWarning("UUVR cleanup incomplete. Restart the game before enabling VR.");
        else UuvrTrace.Log("UUVR XR session stopped.");
    }

    private void UpdateHotkeys()
    {
        // Fixed utility keys, independent of old diagnostic key bindings.
        if (_airMouseCenterKey.UpdateIsDown()) MasterDuelAirMouse.Calibrate();
        if (_cameraReportKey.UpdateIsDown())
        {
            if (VrCameraManager.Instance != null) VrCameraManager.Instance.LogCameraReport();
            else UuvrTrace.LogWarning("no camera manager, so there are no cameras to report on");
            ReportCanvases();
            MasterDuelUiTest.Report();
            MasterDuelUiInput.ReportRegistry();
        }
    }

    // Read-only: do not create a camera, change a layer, or redirect a canvas.
    private static void ReportCanvases()
    {
        UuvrTrace.Log($"--- MD-DIAG-04 canvas report; XR={Instance?.IsVrEnabled} ---");
        try
        {
#if CPP
            var canvases = UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Canvas>());
            if (canvases == null) { UuvrTrace.Log("canvas search returned null"); return; }
            UuvrTrace.Log($"canvas count: {canvases.Length}");
            for (var index = 0; index < canvases.Length; index++)
            {
                try
                {
                    var canvas = canvases[index]?.TryCast<Canvas>();
                    if (canvas != null) ReportOneCanvas(canvas);
                }
                catch (Exception ex)
                {
                    UuvrTrace.LogWarning($"canvas {index}: {UuvrReflection.Describe(ex)}");
                }
            }
#else
            var canvases = UnityEngine.Object.FindObjectsOfType<Canvas>();
            UuvrTrace.Log($"canvas count: {canvases.Length}");
            foreach (var canvas in canvases)
            {
                try { ReportOneCanvas(canvas); }
                catch (Exception ex) { UuvrTrace.LogWarning(UuvrReflection.Describe(ex)); }
            }
#endif
        }
        catch (Exception ex)
        {
            UuvrTrace.LogWarning($"canvas search failed: {UuvrReflection.Describe(ex)}");
        }
        finally { UuvrTrace.Log("--- end MD-DIAG-04 canvas report ---"); }
    }

    private static void ReportOneCanvas(Canvas canvas)
    {
        if (!canvas.isRootCanvas) return;
        var camera = canvas.worldCamera;
        var cameraName = camera == null ? "none" : camera.name;
        var target = camera == null ? "none" : camera.targetTexture == null ? "screen" : "texture";
        UuvrTrace.Log($"canvas '{canvas.name}' mode={canvas.renderMode} enabled={canvas.enabled} layer={canvas.gameObject.layer} camera='{cameraName}' target={target} planeDistance={canvas.planeDistance}");
    }

    // Steps an enum setting to its next value and says which one it landed on. Reaching these
    // by hotkey matters in games that strip IMGUI, where the in-game menu can't open at all.
    private static void CycleSetting(ConfigEntryBase entry, string description)
    {
        try
        {
            var values = Enum.GetValues(entry.SettingType);
            var index = Array.IndexOf(values, entry.BoxedValue);
            var next = values.GetValue((index + 1) % values.Length);
            entry.BoxedValue = next;
            UuvrTrace.Log($"{description}: {next}");
        }
        catch (Exception exception)
        {
            UuvrTrace.LogWarning($"couldn't change {description}: {UuvrReflection.Describe(exception)}");
        }
    }

    private void UpdatePhysicsRate()
    {
        if (!ModConfiguration.Instance.PhysicsMatchHeadsetRefreshRate.Value)
        {
            if (_originalFixedDeltaTime > 0) Time.fixedDeltaTime = _originalFixedDeltaTime;
            _originalFixedDeltaTime = 0;
            return;
        }

        if (_refreshRateProperty?.GetValue(null, null) is not float refreshRate ||
            !(refreshRate > 0) || float.IsInfinity(refreshRate)) return;
        if (_originalFixedDeltaTime == 0) _originalFixedDeltaTime = Time.fixedDeltaTime;
        Time.fixedDeltaTime = 1f / refreshRate;
    }

}
