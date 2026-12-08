using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Uuvr;

// Read-only OpenVR input, borrowing the runtime already started by Unity.
// ABI checked against Valve's openvr_capi.h v1.26.7 (022), v1.8.19 (021), v1.0.17 (019).
// Never call VR_Init or VR_Shutdown. Only send Unity pointer events in the game foreground.
internal static class MasterDuelAirMouse
{
    private static bool _enabled, _held, _calibrated, _needRelease = true;
    private static float _nextReport;
        private static Vector3 _aimForward, _aimRight, _aimUp;
    private static ulong _bButton,_rightStick;
    private static float _stickX,_stickY;
    private static bool _bArmed, _bHeld, _bPressed, _skipTriggerHeld;
    private static bool _centerRequested;
    private static bool _smoothValid;
    private static float _smoothU, _smoothV;
    private static uint _device = uint.MaxValue, _token;
    private static IntPtr _module;
    private static int _triggerAxis = -1;
    private static readonly uint OwnPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
    private static GetToken? _getToken;
    private static GetRole? _getRole;
    private static GetPoses? _getPoses;
    private static GetState? _getState;
    private static GetIntProperty? _getIntProperty;
    private static InputAvailable? _inputAvailable;
    private static UpdateActions? _updateActions;
    private static ReadAnalog? _readAnalog;
    private static ReadDigital? _readDigital;
    private static ulong _actionSet, _rt, _aButton, _rightSource;
    private static float _nextActionInit;
    private static GetInterface? _getInterface;

    // Windows x64 layouts from Valve openvr_capi.h, IVRInput_010 and _011.
    [StructLayout(LayoutKind.Explicit, Size = 32)] private struct ActiveSet
    {
        [FieldOffset(0)] public ulong Set;
        [FieldOffset(8)] public ulong RestrictedDevice;
        [FieldOffset(16)] public ulong SecondarySet;
        [FieldOffset(24)] public uint Padding;
        [FieldOffset(28)] public int Priority;
    }
    [StructLayout(LayoutKind.Explicit, Size = 48)] private struct AnalogData
    {
        [FieldOffset(0)] public byte Active;
        [FieldOffset(8)] public ulong Origin;
        [FieldOffset(16)] public float X;
        [FieldOffset(20)] public float Y;
    }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct DigitalData
    {
        [FieldOffset(0)] public byte Active;
        [FieldOffset(8)] public ulong Origin;
        [FieldOffset(16)] public byte State;
    }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetManifest([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetHandle([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out ulong handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int UpdateActions(ref ActiveSet sets, uint size, uint count);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ReadAnalog(ulong action, ref AnalogData data, uint size, ulong restrictDevice);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ReadDigital(ulong action, ref DigitalData data, uint size, ulong restrictDevice);


    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    // Windows x64 OpenVR VRControllerState_t: uint, alignment padding, two uint64, five float pairs.
    [StructLayout(LayoutKind.Explicit, Size = 64)] private struct ControllerState
    {
        [FieldOffset(0)] public uint Packet;
        [FieldOffset(8)] public ulong Pressed;
        [FieldOffset(16)] public ulong Touched;
        [FieldOffset(24)] public float Axis0X;
        [FieldOffset(32)] public float Axis1X;
        [FieldOffset(40)] public float Axis2X;
        [FieldOffset(48)] public float Axis3X;
        [FieldOffset(56)] public float Axis4X;
        public float Axis(int i) => i switch { 0 => Axis0X, 1 => Axis1X, 2 => Axis2X, 3 => Axis3X, 4 => Axis4X, _ => 0f };
    }
    // TrackedDevicePose_t: 3x4 matrix, velocity, angular velocity, tracking result, two bools.
    [StructLayout(LayoutKind.Explicit, Size = 80)] private struct Pose
    {
        [FieldOffset(0)] public float M00; [FieldOffset(4)] public float M01; [FieldOffset(8)] public float M02;
        [FieldOffset(12)] public float M03;
        [FieldOffset(28)] public float M13;
        [FieldOffset(44)] public float M23;
        [FieldOffset(16)] public float M10; [FieldOffset(20)] public float M11; [FieldOffset(24)] public float M12;
        [FieldOffset(32)] public float M20; [FieldOffset(36)] public float M21; [FieldOffset(40)] public float M22;
        [FieldOffset(76)] public byte Valid; [FieldOffset(77)] public byte Connected;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern IntPtr GetModuleHandleW(string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetInterface([MarshalAs(UnmanagedType.LPStr)] string version, ref int error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint GetToken();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint GetRole(int role);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private unsafe delegate void GetPoses(int origin, float predictedSeconds, Pose* poses, uint count);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool GetState(uint index, ref ControllerState state, uint size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetIntProperty(uint index, int property, ref int error);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool InputAvailable();
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    private static T Bind<T>(IntPtr p) where T : Delegate
    {
        if (p == IntPtr.Zero) throw new Exception("OpenVR function unavailable: " + typeof(T).Name);
        return Marshal.GetDelegateForFunctionPointer<T>(p);
    }
    private static T Slot<T>(IntPtr table, int n) where T : Delegate => Bind<T>(Marshal.ReadIntPtr(table, n * IntPtr.Size));

    private static void Resolve()
    {
        if (IntPtr.Size != 8 || Marshal.SizeOf<ControllerState>() != 64 || Marshal.SizeOf<Pose>() != 80)
            throw new Exception("unsupported OpenVR ABI");
        // Reuse the exact native DLL already loaded, not another installation or copy.
        var module = GetModuleHandleW("openvr_api.dll");
        if (module == IntPtr.Zero) throw new Exception("openvr_api.dll not loaded in game process");
        var token = Bind<GetToken>(GetProcAddress(module, "VR_GetInitToken"));
        var getInterface = Bind<GetInterface>(GetProcAddress(module, "VR_GetGenericInterface"));
        var initToken = token();
        if (initToken == 0) throw new Exception("OpenVR initialization token is zero");
        int error = 0;
        foreach (var version in new[] { "022", "021", "019" })
        {
            error = 0;
            var table = getInterface("FnTable:IVRSystem_" + version, ref error);
            if (table == IntPtr.Zero || error != 0) continue;
            // 019 and 021 have ResetSeatedZeroPose at slot 12; 022 does not.
            var extra = version == "022" ? 0 : 1;
            _getPoses = Slot<GetPoses>(table, 11);
            _getRole = Slot<GetRole>(table, 17 + extra);
            _getIntProperty = Slot<GetIntProperty>(table, 23 + extra);
            _getState = Slot<GetState>(table, 33 + extra);
            _inputAvailable = Slot<InputAvailable>(table, 38 + extra);
            _getInterface = getInterface;
            _module = module;
            _token = initToken;
            _getToken = token;
            _device = uint.MaxValue;
            _triggerAxis = -1;
            UuvrTrace.Log($"MD-DIAG-17: native OpenVR IVRSystem_{version} attached.");
            return;
        }
        throw new InvalidOperationException($"No supported IVRSystem function table (last OpenVR error {error}).");
    }

    private static void ResolveActions()
    {
        if (_getInterface == null || Time.unscaledTime < _nextActionInit) return;
        _nextActionInit = Time.unscaledTime + 3f;
        if (Marshal.SizeOf<ActiveSet>() != 32 || Marshal.SizeOf<AnalogData>() != 48 || Marshal.SizeOf<DigitalData>() != 24)
            throw new Exception("unexpected SteamVR action ABI");
        foreach (var ver in new[] { "010", "011" })
        {
            int error = 0;
            var table = _getInterface("FnTable:IVRInput_" + ver, ref error);
            if (table == IntPtr.Zero || error != 0)
            { UuvrTrace.Log($"MD-DIAG-17: IVRInput_{ver} unavailable; error={error}"); continue; }
            var getSet = Slot<GetHandle>(table, 1);
            var getAction = Slot<GetHandle>(table, 2);
            var getSource = Slot<GetHandle>(table, 3);
            var eSet = getSet("/actions/Xbox", out _actionSet);
            var eRt = getAction("/actions/Xbox/in/RT", out _rt);
            var eA = getAction("/actions/Xbox/in/A", out _aButton);
            // Prefer a manifest already registered by Unity/OpenVR. Do not overwrite any file.
            if (eSet != 0 || _actionSet == 0 || ((eRt != 0 || _rt == 0) && (eA != 0 || _aButton == 0)))
            {
                var path = System.IO.Path.Combine(Application.streamingAssetsPath, "SteamVR", "actions.json");
                if (System.IO.File.Exists(path))
                {
                    var eManifest = Slot<SetManifest>(table, 0)(path);
                    UuvrTrace.Log($"MD-DIAG-17: SetActionManifestPath={eManifest}; path={path}");
                    eSet = getSet("/actions/Xbox", out _actionSet);
                    eRt = getAction("/actions/Xbox/in/RT", out _rt);
                    eA = getAction("/actions/Xbox/in/A", out _aButton);
                }
                else UuvrTrace.Log("MD-DIAG-17: action manifest file missing: " + path);
            }
            var eStick=getAction("/actions/Xbox/in/StickRight",out _rightStick);
            if(eStick!=0) _rightStick=0;
            UuvrTrace.Log($"MD-DIAG-27: StickRight action={eStick}/{_rightStick:X}");
            var eB = getAction("/actions/Xbox/in/B", out _bButton);
            if (eB != 0) _bButton = 0;
            UuvrTrace.Log($"MD-DIAG-27: B action={eB}/{_bButton:X}");
            var eRight = getSource("/user/hand/right", out _rightSource);
            if (eRt != 0) _rt = 0;
            if (eA != 0) _aButton = 0;
            if (eRight != 0) _rightSource = 0;
            UuvrTrace.Log($"MD-DIAG-17: IVRInput_{ver}; set={eSet}/{_actionSet:X}; RT={eRt}/{_rt:X}; A={eA}/{_aButton:X}; right={eRight}/{_rightSource:X}");
            if (eSet != 0 || _actionSet == 0 || (_rt == 0 && _aButton == 0)) return;
            _updateActions = Slot<UpdateActions>(table, 4);
            _readDigital = Slot<ReadDigital>(table, 5);
            _readAnalog = Slot<ReadAnalog>(table, 6);
            return;
        }
    }

    private static bool ReadClick(out float analog, out bool digital, out string detail)
    {
        analog = 0; digital = false; _bPressed = false; _stickX=_stickY=0;
        if (_updateActions == null) ResolveActions();
        if (_updateActions == null || _readAnalog == null || _readDigital == null)
        { detail = "actions not available"; return false; }
        var active = new ActiveSet { Set = _actionSet }; // activate entire Xbox set
        var eUpdate = _updateActions(ref active, 32, 1);
        if (eUpdate != 0) { detail = "UpdateActionState error=" + eUpdate; return false; }
        var rt = default(AnalogData); var a = default(DigitalData);
        int er = _rt == 0 ? -1 : _readAnalog(_rt, ref rt, 48, _rightSource);
        int ea = _aButton == 0 ? -1 : _readDigital(_aButton, ref a, 24, _rightSource);
        // Some binding profiles expose RT via a virtual gamepad source. RT itself denotes the right trigger.
        bool globalRt = false;
        if (_rt != 0 && _rightSource != 0 && (er != 0 || rt.Active == 0))
        { rt = default; er = _readAnalog(_rt, ref rt, 48, 0); globalRt = true; }
        bool rtActive = er == 0 && rt.Active != 0 && float.IsFinite(rt.X);
        bool aActive = ea == 0 && a.Active != 0;
        analog = rtActive ? Math.Clamp(rt.X, 0f, 1f) : 0f;
        digital = aActive && a.State != 0;
        detail = $"RT active={rtActive} error={er} value={analog:F2} origin={rt.Origin:X} global={globalRt}; A active={aActive} error={ea} value={digital}";
        var b=default(DigitalData);
        int eb=_bButton==0?-1:_readDigital(_bButton,ref b,24,_rightSource);
        if(_bButton!=0 && _rightSource!=0 && (eb!=0||b.Active==0)) { b=default; eb=_readDigital(_bButton,ref b,24,0); }
        bool ba=eb==0&&b.Active!=0, bd=ba&&b.State!=0;
        if(!ba) _bArmed=false;
        else if(!bd) _bArmed=true;
        _bPressed=ba&&_bArmed&&bd&&!_bHeld; _bHeld=bd;
        detail += $"; B active={ba} error={eb} value={bd}";
        var stick=default(AnalogData);
        int es=_rightStick==0?-1:_readAnalog(_rightStick,ref stick,48,_rightSource);
        if(_rightStick!=0&&_rightSource!=0&&(es!=0||stick.Active==0)) { stick=default; es=_readAnalog(_rightStick,ref stick,48,0); }
        bool sa=es==0&&stick.Active!=0&&float.IsFinite(stick.X)&&float.IsFinite(stick.Y);
        if(sa) { _stickX=Math.Clamp(stick.X,-1f,1f); _stickY=Math.Clamp(stick.Y,-1f,1f); }
        detail += $"; stick active={sa} error={es} xy={_stickX:F2},{_stickY:F2}";
        return rtActive || aActive;
    }

    internal static bool IsEnabled=>_enabled;
    internal static bool HasCalibratedPose=>_enabled&&_calibrated;

    // Validate the module before calling even VR_GetInitToken. The delegates
    // are borrowed and their addresses belong to the original native session.
    private static bool RuntimeStillAttached() =>
        _module != IntPtr.Zero && GetModuleHandleW("openvr_api.dll") == _module && _getToken!() == _token;

    internal static unsafe string? HeadsetTrackingProblem()
    {
        try
        {
            if (_getToken == null) Resolve();
            if (!RuntimeStillAttached()) return "the OpenVR module or session has changed";
            Pose head = default;
            _getPoses!(1, 0f, &head, 1);
            if (head.Connected == 0) return "the OpenVR headset is disconnected";
            return HasUsablePose(head) ? null : "the OpenVR headset has no valid pose";
        }
        catch (Exception exception)
        {
            return $"could not read OpenVR headset tracking ({UuvrReflection.Describe(exception)})";
        }
    }

    private static bool HasUsablePose(Pose pose) => pose.Valid != 0 && pose.Connected != 0 &&
        float.IsFinite(pose.M00) && float.IsFinite(pose.M01) && float.IsFinite(pose.M02) && float.IsFinite(pose.M03) &&
        float.IsFinite(pose.M10) && float.IsFinite(pose.M11) && float.IsFinite(pose.M12) && float.IsFinite(pose.M13) &&
        float.IsFinite(pose.M20) && float.IsFinite(pose.M21) && float.IsFinite(pose.M22) && float.IsFinite(pose.M23);

    public static void Toggle()
    {
        if (_enabled) { Stop(); return; }
        _enabled = true; _calibrated = false; _centerRequested = false; _smoothValid = false; _needRelease = true; _nextReport = 0; _nextActionInit = 0;
        UuvrTrace.Log("MD-DIAG-17: canvas-space pointer enabled; automatic center; F10 recenter");
    }
    public static void Calibrate()
    {
        if (!_enabled) return;
        Release(); MasterDuelUiTest.RecenterTracking(); _centerRequested = true; _smoothValid = false; _needRelease = true; _nextReport = 0;
        UuvrTrace.Log("MD-DIAG-17: calibration requested");
    }
    public static void Stop()
    {
        bool wasEnabled = _enabled;
        _enabled = false;
        var cleanup = new VrCleanup();
        cleanup.Run("spatial tracking", MasterDuelUiTest.StopTracking);
        cleanup.Run("pointer release", Release);
        cleanup.Run("selector mode", () => cleanup.Check("selector mode", MasterDuelUiInput.RestoreSelectors()));
        cleanup.Run("pointer visibility", MasterDuelPointer.Hide);
        _bArmed = _bHeld = _bPressed = _skipTriggerHeld = _held = false;
        _bButton = 0;
        _stickX = _stickY = 0;
        _smoothValid = _calibrated = _centerRequested = false;
        _needRelease = true;
        ClearRuntimeBindings();
        if (wasEnabled) UuvrTrace.Log("MD-DIAG-17: direct UI pointer disabled");
        if (cleanup.Failed) UuvrCore.Instance?.RequestStop("controller restoration failed", requiresRestart: true);
    }

    internal static void ClearRuntimeBindings()
    {
        _getToken = null; _getRole = null; _getPoses = null; _getState = null; _getIntProperty = null; _inputAvailable = null;
        _device = uint.MaxValue; _triggerAxis = -1;
        _getInterface = null; _updateActions = null; _readAnalog = null; _readDigital = null;
        _actionSet = _rt = _aButton = _rightSource = _rightStick = 0;
        _module = IntPtr.Zero;
        _token = 0;
    }
    private static void Release()
    {
        MasterDuelUiInput.Cancel(); _held = false;
    }
    private static void Report(string message)
    {
        if (Time.unscaledTime < _nextReport) return;
        _nextReport = Time.unscaledTime + 1f;
        UuvrTrace.Log("MD-DIAG-17: " + message);
    }
    private static void Pause(string message) { MasterDuelUiTest.InvalidateTrackingRay(); _bArmed=false; _skipTriggerHeld=true; Release(); MasterDuelPointer.Hide(); _smoothValid = false; _needRelease = true; Report(message); }

    private static void SetDevice(uint index)
    {
        _device = index; _triggerAxis = -1; _calibrated = false; _needRelease = true; Release();
        var types = new int[5];
        for (int i = 0; i < 5; i++)
        {
            int error = 0;
            var type = _getIntProperty!(index, 3002 + i, ref error);
            types[i] = error == 0 ? type : -1;
            if (types[i] == 3 && _triggerAxis < 0) _triggerAxis = i;
        }
        UuvrTrace.Log($"MD-DIAG-17: right index={index}, axis types={string.Join(",", types)}, triggerAxis={_triggerAxis}");
    }

    private static Quaternion PoseRotation(Pose p)=>Quaternion.LookRotation(new Vector3(-p.M02,-p.M12,p.M22),new Vector3(p.M01,p.M11,-p.M21));

    public static unsafe void Tick(bool xr, bool ui)
    {
        if (!_enabled) return;
        if (!xr || !ui) { Stop(); return; }
        try
        {
            MasterDuelUiTest.InvalidateTrackingPose();
            if (_getToken == null) Resolve();
            if (!RuntimeStillAttached()) { Pause("OpenVR module or session changed"); return; }
            uint index = _getRole!(2); // TrackedControllerRole_RightHand
            Pose* poses = stackalloc Pose[64];
            for (int i = 0; i < 64; i++) poses[i] = default;
            _getPoses!(1, 0f, poses, 64); // TrackingUniverseStanding, current poses
            var head = poses[0];
            if(!HasUsablePose(head)) { Pause("invalid HMD pose"); return; }
            if(MasterDuelUiTest.TrackingEnabled)
                MasterDuelUiTest.UpdateHeadPose(new Vector3(head.M03,head.M13,-head.M23),PoseRotation(head));
            if (index >= 64 || index == 0) { Pause("no right controller role"); return; }
            if (index != _device) SetDevice(index);
            var hand = poses[(int)index];
            if (!HasUsablePose(hand))
            { Pause($"invalid tracking: right={hand.Valid}/{hand.Connected}; head still tracked"); return; }
            if (!_inputAvailable!()) { Pause("OpenVR input unavailable (dashboard/focus)"); return; }
            bool actionValid = ReadClick(out var analog, out var digital, out var actionInfo);
            bool down = actionValid && (digital || analog >= (_held ? .35f : .65f));
            // Work in a calibrated orthonormal basis, not absolute Euler yaw/pitch.
            // Pitch close to +/-90 degrees no longer makes a screen edge unreachable.
            double fx = -hand.M02, fy = -hand.M12, fz = -hand.M22;
            double x = head.M00 * fx + head.M10 * fy + head.M20 * fz;
            double y = head.M01 * fx + head.M11 * fy + head.M21 * fz;
            double z = -(head.M02 * fx + head.M12 * fy + head.M22 * fz);
            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z))
            { Pause("invalid controller orientation"); return; }
            var aim=new Vector3((float)x,(float)y,(float)z).normalized;
            if (!_calibrated || _centerRequested)
            {
                _aimForward=aim;
                _aimRight=Vector3.Cross(Vector3.up,aim);
                if(_aimRight.sqrMagnitude<.0001f) _aimRight=Vector3.right-aim*Vector3.Dot(Vector3.right,aim);
                _aimRight=_aimRight.normalized;
                _aimUp=Vector3.Cross(aim,_aimRight).normalized;
                _calibrated = true; _centerRequested = false; _smoothValid = false;
                UuvrTrace.Log($"MD-DIAG-27: orthonormal aim basis forward={_aimForward}, right={_aimRight}, up={_aimUp}");
            }
            double ax=Vector3.Dot(aim,_aimRight), ay=Vector3.Dot(aim,_aimUp), az=Vector3.Dot(aim,_aimForward);
            double yaw=Math.Atan2(ax,az), pitch=Math.Atan2(ay,Math.Sqrt(ax*ax+az*az));
            double u=.5+yaw/(Math.PI/2), v=.5-pitch/(Math.PI/3);
            bool inside=az>0&&u>=0&&u<=1&&v>=0&&v<=1;
            bool spatial=MasterDuelUiTest.TrackingEnabled, rayValid=false;
            if(MasterDuelUiTest.TrackingEnabled)
            {
                var hp=new Vector3(head.M03,head.M13,-head.M23);
                var hq=PoseRotation(head);
                var cp=new Vector3(hand.M03,hand.M13,-hand.M23);
                var cq=PoseRotation(hand);
                rayValid=MasterDuelUiTest.UpdateTrackingPose(hp,hq,cp,cq,out var trackedUv);
                u=trackedUv.x; v=trackedUv.y; inside=rayValid&&MasterDuelUiTest.TrackingPanelHit;
            }
            var hwnd = GetForegroundWindow(); GetWindowThreadProcessId(hwnd, out var pid);
            if (hwnd == IntPtr.Zero || pid != OwnPid) { Pause("game not foreground"); return; }
            u=Math.Clamp(u,0,1); v=Math.Clamp(v,0,1);
            if (!_smoothValid || MasterDuelUiTest.TrackingEnabled) { _smoothU = (float)u; _smoothV = (float)v; _smoothValid = true; }
            else { float alpha = 1f - Mathf.Exp(-Mathf.Max(.001f, Time.unscaledDeltaTime) / .065f); _smoothU = Mathf.Lerp(_smoothU, (float)u, alpha); _smoothV = Mathf.Lerp(_smoothV, (float)v, alpha); }
            u=_smoothU; v=_smoothV;
            bool aimValid=spatial?rayValid:inside;
            if (!actionValid || !aimValid) { Release(); _needRelease = true; }
            else if (!down) _needRelease = false;
            bool clickDown = actionValid && aimValid && down && !_needRelease;
            bool target = MasterDuelUiInput.Tick((float)u,(float)v,clickDown,actionValid && aimValid,inside,_stickX,_stickY);
            if(_bPressed && !down) MasterDuelUiInput.TrySecondaryAction();
            if(actionValid && down && !_skipTriggerHeld && !_needRelease && !target) MasterDuelUiInput.TrySkipWhenNoTarget();
            _skipTriggerHeld=down;
            _held = clickDown;
            if(spatial&&rayValid&&MasterDuelUiTest.TryPanelRay((float)u,(float)v,out var ro,out var rd))
                MasterDuelPointer.ShowSpatial(ro,rd,inside,(float)u,(float)v,target,clickDown);
            else if(!spatial) { MasterDuelPointer.HideLaser(); MasterDuelPointer.Show((float)u,(float)v,target,clickDown); }
            else MasterDuelPointer.Hide();
            Report($"right={index}, pose=valid, u={u:F3}, v={v:F3}; inside={inside}; spatialRay={rayValid}; {actionInfo}");
        }
        catch (Exception exception)
        {
            UuvrTrace.LogError("MD-DIAG-17: direct UI pointer stopped", exception);
            Stop();
        }
    }
}
