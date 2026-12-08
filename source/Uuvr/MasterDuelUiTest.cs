using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Uuvr;

// Capture ONLY the game's two menu passes. Never redirect a game Canvas to
// Camera3D or change its plane distance, projection, transform or selector.
// Each original UI camera renders into its own texture. Dedicated XR overlay
// cameras present those textures in the exact original camera stack slots.
internal static class MasterDuelUiTest
{
    private const string Mark="MD-DIAG-21: ";
    private const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
    private static Type? _dataType;
    private static Camera? _main;
    private static CameraState? _content,_overlay;
    private static Canvas? _contentCanvas,_overlayCanvas;
    private sealed class UiPass
    {
        public RenderTexture? Texture;
        public GameObject? Panel, CameraObject;
        public Camera? Camera;
        public Material? Material;
        public Renderer? Renderer;
        public int Layer;
    }
    private static UiPass? _contentPass, _overlayPass;
    private static bool _active;
    private static float _nextCheck;
    private static int _viewMode;
    private static object? _transparentPass;
    private static int _addedFilterBits;
    private static int _panelMask;
    private static int _baseProbeAdded;
    private sealed class EffectCapture
    {
        public CameraState Original=null!;
        public UiPass Pass=null!;
        public Vector3 LocalPosition,LocalScale;
    }
    private static readonly List<EffectCapture> _effects=new();
    private static List<Camera?>? _effectsBefore;
    private static int _effectBitsBefore;
    // URP 17 normally writes alpha=1 in its post-processing output unless
    // Alpha Processing is enabled. Keep the native setting for the lifetime
    // of the effect compositor and restore it when releasing that compositor.
    private static PropertyInfo? _urpAssetProperty,_alphaBacking,_alphaEffective;
    private static object? _alphaAsset;
    private static bool _alphaOriginal,_alphaChanged;
    private static float _nextAlphaCheck;
    private static void EnsureEffectAlpha()
    {
        if(_urpAssetProperty==null)
        {
            var pipeline=UuvrTypeFinder.FindType("UnityEngine.Rendering.Universal.UniversalRenderPipeline")
                ??throw new Exception("URP pipeline type missing");
            _urpAssetProperty=pipeline.GetProperty("asset",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static)
                ??throw new MissingMemberException(pipeline.FullName,"asset");
        }
        var asset=_urpAssetProperty.GetValue(null)??throw new Exception("active URP asset missing");
        if(_alphaAsset==null||!SameRenderer(_alphaAsset,asset))
        {
            RestoreEffectAlpha();
            var type=_urpAssetProperty.PropertyType;
            var backing=type.GetProperty("m_AllowPostProcessAlphaOutput",Flags)
                ??throw new MissingMemberException(type.FullName,"m_AllowPostProcessAlphaOutput");
            var effective=type.GetProperty("allowPostProcessAlphaOutput",Flags)
                ??throw new MissingMemberException(type.FullName,"allowPostProcessAlphaOutput");
            if(backing.PropertyType!=typeof(bool)||!backing.CanRead||!backing.CanWrite||effective.PropertyType!=typeof(bool)||!effective.CanRead)
                throw new Exception("unexpected URP Alpha Processing signatures");
            bool original=(bool)backing.GetValue(asset)!;
            bool before=(bool)effective.GetValue(asset)!;
            _alphaAsset=asset; _alphaBacking=backing; _alphaEffective=effective;
            _alphaOriginal=original; _alphaChanged=false;
            UuvrTrace.Log($"MD-DIAG-30: URP Alpha Processing before: stored={original}; effective={before}");
        }
        if(!(bool)_alphaBacking!.GetValue(_alphaAsset)!)
        {
            _alphaChanged=true;
            _alphaBacking.SetValue(_alphaAsset,true);
            UuvrTrace.Log("MD-DIAG-30: enabled native URP Alpha Processing (post-processing remains enabled)");
        }
        if(!(bool)_alphaBacking.GetValue(_alphaAsset)!||!(bool)_alphaEffective!.GetValue(_alphaAsset)!)
            throw new Exception("URP did not accept Alpha Processing");
    }
    private static void RestoreEffectAlpha()
    {
        try
        {
            if(_alphaAsset!=null&&_alphaChanged&&_alphaBacking!=null)
            {
                if((bool)_alphaBacking.GetValue(_alphaAsset)!) _alphaBacking.SetValue(_alphaAsset,_alphaOriginal);
                UuvrTrace.Log("MD-DIAG-30: restored original URP Alpha Processing="+_alphaOriginal);
            }
        }
        catch(Exception ex) { ReportRestoreFailure("URP alpha", ex); }
        finally { _alphaAsset=null; _alphaBacking=null; _alphaEffective=null; _alphaChanged=false; }
    }
    private static readonly List<StackState> Stacks=new();
    public static bool IsActive=>_active;
    // Opt-in tracking experiment. The game camera's untracked pose is the XR origin.
    // Never accumulate offsets: restore before game updates, apply relative pose late.
    // One physical metre = ten game units, including the spatial UI panel distance.
    private const float TrackingScale=10f;
    private static bool _tracking,_trackingReady,_trackingPoseValid,_trackingApplied,_trackingRayValid,_trackingPanelHit,_raySmoothValid;
    private static Vector3 _smoothDirection;
    private static float _panelRayDistance;
    internal static bool TrackingPanelHit=>_trackingPanelHit;
    internal static float PanelRayDistance=>_panelRayDistance;
    private static Vector3 _referenceHead,_headPos,_handPos,_aimLocal,_basePos,_appliedPos,_rayOrigin,_rayDirection;
    private static Quaternion _referenceRotation,_headRot,_handRot,_baseRot,_appliedRot;
    private static Vector3 _contentLocalPos,_contentLocalScale,_overlayLocalPos,_overlayLocalScale;
    private static float _trackingReport;
    internal static bool TrackingEnabled=>_tracking;
    internal static void ToggleTracking()
    {
        if(_tracking) { StopTracking(); MasterDuelAirMouse.Calibrate(); return; }
        if(!_active||_main==null||_contentPass?.Panel==null||_overlayPass?.Panel==null||!MasterDuelAirMouse.IsEnabled) return;
        var c=_contentPass.Panel.transform; var o=_overlayPass.Panel.transform;
        _contentLocalPos=c.localPosition; _contentLocalScale=c.localScale;
        _overlayLocalPos=o.localPosition; _overlayLocalScale=o.localScale;
        _tracking=true; _trackingReady=false; _trackingPoseValid=false; _trackingReport=0;
        RestoreTrackingFrame();
        MasterDuelAirMouse.Calibrate();
        UuvrTrace.Log("MD-DIAG-28: automatic 6DoF enabled; scale=10 game units/metre; F10 recenters");
        if(_effectsBefore==null && UuvrCore.Instance?.SpatialEffectsEnabled==true) ToggleEffectCapture();
    }
    internal static void RecenterTracking() { _trackingReady=false; _trackingRayValid=false; _trackingPanelHit=false; _raySmoothValid=false; }
    internal static void InvalidateTrackingPose() { _trackingPoseValid=false; _trackingRayValid=false; _trackingPanelHit=false; }
    internal static void InvalidateTrackingRay() { _trackingRayValid=false; _trackingPanelHit=false; _raySmoothValid=false; }
    internal static void UpdateHeadPose(Vector3 hp,Quaternion hq)
    {
        if(!_tracking||!Finite(hp)||!Finite(hq)) return;
        _headPos=hp; _headRot=hq; _trackingPoseValid=true;
    }
    private static void PanelLocal(UiPass? pass,Vector3 position,Vector3 scale)
    {
        if(pass?.Panel==null) return;
        var t=pass.Panel.transform; t.localPosition=position; t.localRotation=Quaternion.identity; t.localScale=scale;
    }
    internal static void RestoreTrackingFrame()
    {
        RestoreRectangles49();
        RestoreIsolation43();
        RestoreIsolation42();
        if(!_tracking) { RestoreEffect44(); return; }
        if (_trackingApplied)
        {
            _trackingApplied = false;
            RestoreMainCameraPose();
        }
        RestoreEffect44();
        RestorePanel("content panel", _contentPass, _contentLocalPos * TrackingScale, _contentLocalScale * TrackingScale);
        RestorePanel("overlay panel", _overlayPass, _overlayLocalPos * TrackingScale, _overlayLocalScale * TrackingScale);
        foreach (var effect in _effects)
            RestorePanel("effect panel", effect.Pass, effect.LocalPosition * TrackingScale, effect.LocalScale * TrackingScale);
    }

    private static void RestoreMainCameraPose()
    {
        Transform? camera;
        try
        {
            camera = _main != null ? _main.transform : null;
            if (camera == null) return;
        }
        catch (Exception exception) { ReportRestoreFailure("main camera transform", exception); return; }

        // Restore only the pose we applied. The game may have moved the camera
        // in between the render hook and this request.
        try { if ((camera.position - _appliedPos).sqrMagnitude < .0001f) camera.position = _basePos; }
        catch (Exception exception) { ReportRestoreFailure("main camera position", exception); }
        try { if (Mathf.Abs(Quaternion.Dot(camera.rotation, _appliedRot)) > .99999f) camera.rotation = _baseRot; }
        catch (Exception exception) { ReportRestoreFailure("main camera rotation", exception); }
    }

    private static void RestorePanel(string name, UiPass? pass, Vector3 position, Vector3 scale)
    {
        try { PanelLocal(pass, position, scale); }
        catch (Exception exception) { ReportRestoreFailure(name, exception); }
    }
    internal static void StopTracking()
    {
        if(!_tracking) return;
        try { RestoreTrackingFrame(); }
        finally
        {
            _tracking=false; _trackingApplied=false; _trackingReady=false; _trackingPoseValid=false; _trackingRayValid=false; _trackingPanelHit=false; _raySmoothValid=false;
            RestorePanel("content panel", _contentPass, _contentLocalPos, _contentLocalScale);
            RestorePanel("overlay panel", _overlayPass, _overlayLocalPos, _overlayLocalScale);
            RestoreEffectCapture();
        }
        UuvrTrace.Log("MD-DIAG-28: experimental 6DoF disabled; original camera/panel pose restored");
    }
    private static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
    private static bool Finite(Quaternion q)=>float.IsFinite(q.x)&&float.IsFinite(q.y)&&float.IsFinite(q.z)&&float.IsFinite(q.w);
    internal static bool UpdateTrackingPose(Vector3 hp,Quaternion hq,Vector3 cp,Quaternion cq,out Vector2 uv)
    {
        uv=new Vector2(.5f,.5f); _trackingRayValid=false; _trackingPanelHit=false; _panelRayDistance=0;
        if(!_tracking||_main==null||_contentPass?.Panel==null||!Finite(hp)||!Finite(hq)||!Finite(cp)||!Finite(cq)) return false;
        _headPos=hp; _headRot=hq; _handPos=cp; _handRot=cq; _trackingPoseValid=true;
        var t=_main.transform; var panel=_contentPass.Panel.transform;
        // F5/F10 captures a stable reference. The controller's local ray is calibrated
        // to the panel centre once, and thereafter originates at the tracked hand.
        if(!_trackingReady)
        {
            _referenceHead=hp; _referenceRotation=hq;
            var map=t.rotation*Quaternion.Inverse(_referenceRotation);
            var origin=t.position+map*(cp-hp)*TrackingScale;
            var toward=panel.position-origin;
            if(toward.sqrMagnitude<.0001f) return false;
            _aimLocal=Quaternion.Inverse(cq)*(Quaternion.Inverse(map)*toward.normalized);
            _trackingReady=true;
            UuvrTrace.Log($"MD-DIAG-28: XR origin calibrated head={hp} camera={t.position} hand={cp}");
        }
        var basis=t.rotation*Quaternion.Inverse(_referenceRotation);
        _rayOrigin=t.position+basis*(cp-_referenceHead)*TrackingScale;
        var aim=(basis*(cq*_aimLocal)).normalized;
        if(!Finite(_rayOrigin)||!Finite(aim)||aim.sqrMagnitude<.9f) return false;
        if(!_raySmoothValid) { _smoothDirection=aim; _raySmoothValid=true; }
        else { float alpha=1f-Mathf.Exp(-Mathf.Max(.001f,Time.unscaledDeltaTime)/.045f); _smoothDirection=Vector3.Lerp(_smoothDirection,aim,alpha).normalized; }
        _rayDirection=_smoothDirection;
        _trackingRayValid=true; // the field ray remains valid even when it misses the finite UI panel
        var a=panel.InverseTransformPoint(_rayOrigin);
        var d=panel.InverseTransformPoint(_rayOrigin+_rayDirection)-a;
        if(Mathf.Abs(d.z)<.000001f) return true;
        float k=-a.z/d.z;
        if(k<=0||!float.IsFinite(k)) return true;
        var hit=a+d*k; uv=new Vector2(hit.x+.5f,.5f-hit.y);
        _panelRayDistance=k;
        _trackingPanelHit=float.IsFinite(uv.x)&&float.IsFinite(uv.y)&&uv.x>=0&&uv.x<=1&&uv.y>=0&&uv.y<=1;
        return true;
    }
    // MD-DIAG-41: reversible reference-projection experiment. Only the captured
    // EffectCamera2D quad is changed, never the source camera, game objects, UI,
    // shader, stack or world transforms of cards. The old panel depth is retained.
    private static bool _projection41Enabled, _projection41Error;
    private static float _projection41Check;
    private static string _projection41Last="";
    private static void ApplyEffectProjection41()
    {
        try
        {
            if(Time.unscaledTime>=_projection41Check)
            {
                _projection41Check=Time.unscaledTime+.5f;
                var folder=UuvrPlugin.ModFolderPath;
                _projection41Enabled=!string.IsNullOrEmpty(folder)&&System.IO.File.Exists(System.IO.Path.Combine(folder,"mdvr-effect-projection-native.enabled"));
            }
            if(_main==null) return;
            foreach(var e in _effects)
            {
                if(e.Original.Camera==null||e.Original.Camera.name!="EffectCamera2D"||e.Pass.Panel==null||e.Pass.Texture==null) continue;
                var t=e.Pass.Panel.transform;
                var original=e.LocalScale*TrackingScale;
                float depth=e.LocalPosition.z*TrackingScale;
                float fov=_main.fieldOfView;
                float aspect=(float)e.Pass.Texture.width/e.Pass.Texture.height;
                float height=2f*depth*Mathf.Tan(fov*Mathf.Deg2Rad*.5f);
                float ratio=height/original.y;
                bool valid=!_main.orthographic&&float.IsFinite(fov)&&fov>5f&&fov<120f&&float.IsFinite(aspect)&&aspect>0&&float.IsFinite(ratio)&&ratio>=.35f&&ratio<=2.5f;
                bool apply=_projection41Enabled&&valid;
                t.localScale=apply?new Vector3(height*aspect,height,original.z):original;
                string state=$"mode={(apply?"FOV":"MD40")}; requested={_projection41Enabled}; valid={valid}; fov={fov:F2}; aspect={aspect:F3}; cameraAspect={_main.aspect:F3}; depth={depth:F2}; original={original.x:F3}x{original.y:F3}; actual={t.localScale.x:F3}x{t.localScale.y:F3}; ratio={ratio:F3}; camera={e.Original.Camera.name}";
                if(state!=_projection41Last) { _projection41Last=state; UuvrTrace.Log("MD-DIAG-41: "+state); }
            }
        }
        catch(Exception ex)
        {
            // Fail back to MD40 without disabling tracking or effect capture.
            foreach(var e in _effects) if(e.Original.Camera!=null&&e.Original.Camera.name=="EffectCamera2D"&&e.Pass.Panel!=null) e.Pass.Panel.transform.localScale=e.LocalScale*TrackingScale;
            if(!_projection41Error) { _projection41Error=true; UuvrTrace.Log("MD-DIAG-41: projection fallback: "+UuvrReflection.Describe(ex)); }
        }
    }

    // MD-DIAG-42: reference-camera projection at live activation-card depth.
    // Scale and depth change together, so the reference view's UV mapping is invariant.
    private static bool _depth42, _capture42Done;
    private static string _isolate42="", _last42="";
    private static float _flags42At, _solo42At, _activationReport42At;
    private static Renderer? _hidden42;
    private static bool _hidden42WasEnabled;
    private static void ReadFlags42()
    {
        if(Time.unscaledTime<_flags42At) return;
        _flags42At=Time.unscaledTime+.25f;
        var folder=UuvrPlugin.ModFolderPath;
        if(string.IsNullOrEmpty(folder)) return;
        _depth42=System.IO.File.Exists(System.IO.Path.Combine(folder,"mdvr-activation-depth.enabled"));
        // Legacy short-lived isolation superseded by MD43 continuous isolation.
        _isolate42="";
    }
    private static void RestoreIsolation42()
    {
        var renderer = _hidden42;
        _hidden42 = null;
        try { if (renderer != null) renderer.enabled = _hidden42WasEnabled; }
        catch (Exception exception) { ReportRestoreFailure("activation renderer", exception); }
    }
    private static void ApplyActivation42()
    {
        try
        {
            RestoreIsolation42(); ReadFlags42();
            if(_main==null) return;
            bool active=MasterDuelUiInput.TryGetActivation42(out var card,out var id);
            string state=active?"active id="+id+"; depth="+_depth42+"; isolate="+_isolate42:"inactive";
            if(state!=_last42){_last42=state; UuvrTrace.Log("MD-DIAG-42: "+state);}
            if(!active) return;
            UiPass? isolate=null;
            if(_isolate42=="content") isolate=_contentPass;
            if(_isolate42=="overlay") isolate=_overlayPass;
            foreach(var e in _effects)
            {
                if(e.Original.Camera==null||e.Pass.Panel==null) continue;
                string name=e.Original.Camera.name;
                if(name=="EffectCamera2D")
                {
                    if(_isolate42=="effect") isolate=e.Pass;
                    var t=e.Pass.Panel.transform;
                    float oldDepth=t.localPosition.z;
                    float depth=Vector3.Dot(card-_main.transform.position,_main.transform.forward);
                    // Keep the experiment in the camera's valid clip interval and avoid
                    // scaling an effect outside the field's observed depth range.
                    bool valid=_projection41Enabled&&_projection41Last.StartsWith("mode=FOV;",StringComparison.Ordinal)&&!_main.orthographic&&float.IsFinite(depth)&&oldDepth>0f&&depth>=oldDepth*.5f&&depth<=oldDepth*12f&&depth<_main.farClipPlane-2f;
                    if(_depth42&&valid)
                    {
                        var pos=t.localPosition; var scale=t.localScale; float ratio=depth/oldDepth;
                        t.localPosition=new Vector3(pos.x*ratio,pos.y*ratio,depth);
                        t.localScale=new Vector3(scale.x*ratio,scale.y*ratio,scale.z);
                    }
                    if(Time.unscaledTime>=_activationReport42At)
                    {
                        _activationReport42At=Time.unscaledTime+.2f;
                        UuvrTrace.Log($"MD-DIAG-42: activation id={id}; card={card}; projectedDepth={depth:F3}; panelDepth={t.localPosition.z:F3}; scale={t.localScale}; applied={_depth42&&valid}");
                    }
                }
                if(name=="OverUICamera2D"&&_isolate42=="overui") isolate=e.Pass;
            }
            // Optional A/B only: hide ONE presentation renderer for this activation.
            // Original cameras, alpha shader, targets and all game objects stay active.
            if(isolate?.Renderer!=null)
            {
                _hidden42=isolate.Renderer; _hidden42WasEnabled=_hidden42.enabled;
                _hidden42.enabled=false;
            }
        }
        catch(Exception ex)
        {
            RestoreIsolation42();
            // Restore MD41 geometry if a partial experiment failed.
            foreach(var e in _effects) if(e.Pass.Panel!=null) PanelLocal(e.Pass,e.LocalPosition*TrackingScale,e.LocalScale*TrackingScale);
            ApplyEffectProjection41();
            if(Time.unscaledTime>=_activationReport42At){_activationReport42At=Time.unscaledTime+2f; UuvrTrace.Log("MD-DIAG-42: fallback: "+UuvrReflection.Describe(ex));}
        }
    }
    internal static void CaptureActivation42(string id)
    {
        if(_capture42Done||!_active||!_tracking||_effects.Count==0) return;
        try
        {
            var folder=UuvrPlugin.ModFolderPath;
            if(string.IsNullOrEmpty(folder)||!System.IO.File.Exists(System.IO.Path.Combine(folder,"mdvr-activation-capture.enabled"))) return;
            _capture42Done=true;
            var output=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads","MD42-Activation-"+DateTime.Now.ToString("yyyyMMdd-HHmmssfff"));
            System.IO.Directory.CreateDirectory(output);
            UuvrTrace.Log("MD-DIAG-42: raw activation capture id="+id+"; folder="+output);
            if(_contentPass?.Texture!=null) MasterDuelTextureDump.Save(_contentPass.Texture,System.IO.Path.Combine(output,"Content"));
            if(_overlayPass?.Texture!=null) MasterDuelTextureDump.Save(_overlayPass.Texture,System.IO.Path.Combine(output,"Overlay"));
            foreach(var e in _effects) if(e.Original.Camera!=null&&e.Pass.Texture!=null) MasterDuelTextureDump.Save(e.Pass.Texture,System.IO.Path.Combine(output,e.Original.Camera.name));
            UuvrTrace.Log("MD-DIAG-42: raw activation capture complete");
        }
        catch(Exception ex){UuvrTrace.Log("MD-DIAG-42: activation capture failed: "+UuvrReflection.Describe(ex));}
    }
    private static void ReportSolo42()
    {
        if(Time.unscaledTime<_solo42At||_main==null||!MasterDuelUiInput.SoloVisible42()) return;
        _solo42At=Time.unscaledTime+1f;
        try
        {
            string Describe(Camera? c)=>c==null?"none":$"{c.name}:p={c.transform.position},r={c.transform.rotation},parent={c.transform.parent?.name},ortho={c.orthographic},target={c.targetTexture?.name}";
            UuvrTrace.Log($"MD-DIAG-42: SOLO base={_basePos}; tracked={_appliedPos}; content={_contentPass?.Panel?.transform.position}; overlay={_overlayPass?.Panel?.transform.position}; nativeContent={Describe(_content?.Camera)}; nativeOverlay={Describe(_overlay?.Camera)}");
            if(Stacks.Count==1) foreach(var c in Stacks[0].After) if(c!=null&&(c.name=="EffectCamera3D"||c.name=="OverUICamera3D")) UuvrTrace.Log("MD-DIAG-42: SOLO "+Describe(c));
        }
        catch(Exception ex){UuvrTrace.Log("MD-DIAG-42: SOLO probe: "+UuvrReflection.Describe(ex));}
    }

    // MD-DIAG-43: continuous diagnostic isolation at the URP render boundary.
    // Never edit the camera stack, game objects, input, or original shaders.
    private static readonly List<Renderer> Hidden43=new();
    private static readonly List<Camera> Disabled43=new();
    private static string _mode43="normal", _last43="";
    private static float _next43;
    private static void RestoreIsolation43()
    {
        foreach(var r in Hidden43) try { if(r!=null) r.enabled=true; } catch(Exception ex) { ReportRestoreFailure("isolated renderer", ex); }
        foreach(var c in Disabled43) try { if(c!=null) c.enabled=true; } catch(Exception ex) { ReportRestoreFailure("isolated camera", ex); }
        Hidden43.Clear(); Disabled43.Clear();
    }
    private static void ApplyIsolation43()
    {
        // Never disable native cameras during the LateUpdate fallback.
        if(!MasterDuelRenderPose.RenderOnlyReady) return;
        try
        {
            RestoreIsolation43();
            if(Time.unscaledTime>=_next43)
            {
                _next43=Time.unscaledTime+.25f;
                var folder=UuvrPlugin.ModFolderPath;
                _mode43="normal";
                if(!string.IsNullOrEmpty(folder))
                {
                    var path=System.IO.Path.Combine(folder,"mdvr-render-isolate.txt");
                    if(System.IO.File.Exists(path)) _mode43=System.IO.File.ReadAllText(path).Trim().ToLowerInvariant();
                }
                switch(_mode43)
                {
                    case "normal": case "effect": case "overui": case "both2d": case "content": case "overlay": case "all2d": case "effect3d": case "overui3d": case "both3d": break;
                    default: UuvrTrace.Log("MD-DIAG-43: unknown mode; using normal"); _mode43="normal"; break;
                }
            }
            if(_mode43=="normal")
            {
                if(_last43!="normal") { _last43="normal"; UuvrTrace.Log("MD-DIAG-43: normal; all diagnostic isolation released"); }
                return;
            }
            var selected=new List<string>();
            void Hide(UiPass? pass)
            {
                if(pass?.Renderer==null||pass.Panel==null) return;
                var r=pass.Renderer;
                selected.Add(pass.Panel.name+"(active="+pass.Panel.activeInHierarchy+",enabled="+r.enabled+")");
                if(r.enabled) { Hidden43.Add(r); r.enabled=false; }
            }
            if(_mode43=="content"||_mode43=="all2d") Hide(_contentPass);
            if(_mode43=="overlay"||_mode43=="all2d") Hide(_overlayPass);
            foreach(var e in _effects)
            {
                if(e.Original.Camera==null) continue;
                var name=e.Original.Camera.name;
                if((name=="EffectCamera2D"&&_mode43=="effect")||(name=="OverUICamera2D"&&_mode43=="overui")||((name=="EffectCamera2D"||name=="OverUICamera2D")&&(_mode43=="both2d"||_mode43=="all2d"))||(name=="EffectCamera3D"&&(_mode43=="effect3d"||_mode43=="both3d"))) Hide(e.Pass);
            }
            if(Stacks.Count==1)
            {
                foreach(var c in Stacks[0].After)
                {
                    if(c==null||c==_main) continue;
                    bool effect=c.name=="EffectCamera3D", over=c.name=="OverUICamera3D";
                    if(!(effect&&(_mode43=="effect3d"||_mode43=="both3d")||over&&(_mode43=="overui3d"||_mode43=="both3d"))) continue;
                    selected.Add(c.name+"(active="+c.isActiveAndEnabled+",enabled="+c.enabled+")");
                    if(c.enabled) { Disabled43.Add(c); c.enabled=false; }
                }
            }
            string state="mode="+_mode43+"; selected=["+string.Join(", ",selected)+"]; hiddenPanels="+Hidden43.Count+"; disabledCameras="+Disabled43.Count;
            if(state!=_last43) { _last43=state; UuvrTrace.Log("MD-DIAG-43: "+state); }
        }
        catch(Exception ex)
        {
            RestoreIsolation43(); _mode43="normal"; _last43="";
            UuvrTrace.Log("MD-DIAG-43: isolation failed: "+UuvrReflection.Describe(ex));
        }
    }

    // MD-DIAG-44: test whether the native EffectCamera3D follows the HMD
    // through its transform hierarchy. Keep its rendering and XR state intact.
    // Save native pose before moving Camera3D, restore local pose after render.
    private static Camera? _effect44;
    private static Transform? _parent44;
    private static Vector3 _local44, _world44;
    private static Quaternion _localRot44, _worldRot44;
    private static bool _lock44=true, _modified44;
    private static float _next44, _report44;
    private static string _last44="";
    private static void RestoreEffect44()
    {
        var c=_effect44; _effect44=null;
        if(!_modified44) return;
        _modified44=false;
        try
        {
            if(c!=null&&c.transform.parent==_parent44)
            { c.transform.localPosition=_local44; c.transform.localRotation=_localRot44; }
        }
        catch(Exception ex){ReportRestoreFailure("EffectCamera3D pose", ex);}
    }
    private static void PrepareEffect44()
    {
        if(!MasterDuelRenderPose.RenderOnlyReady||Stacks.Count!=1) return;
        try
        {
            if(Time.unscaledTime>=_next44)
            {
                _next44=Time.unscaledTime+.25f;
                var folder=UuvrPlugin.ModFolderPath;
                _lock44=true;
                if(!string.IsNullOrEmpty(folder))
                {
                    var path=System.IO.Path.Combine(folder,"mdvr-effect3d-lock.txt");
                    if(System.IO.File.Exists(path)) _lock44=System.IO.File.ReadAllText(path).Trim().Equals("lock",StringComparison.OrdinalIgnoreCase);
                }
            }
            foreach(var c in Stacks[0].After)
            {
                if(c==null||c.name!="EffectCamera3D"||!c.isActiveAndEnabled) continue;
                var t=c.transform;
                _parent44=t.parent; _local44=t.localPosition; _localRot44=t.localRotation;
                _world44=t.position; _worldRot44=t.rotation; _effect44=c;
                return;
            }
        }
        catch(Exception ex){_effect44=null; UuvrTrace.Log("MD-DIAG-44: prepare failed: "+UuvrReflection.Describe(ex));}
    }
    private static void ApplyEffect44()
    {
        if(_effect44==null) return;
        try
        {
            var t=_effect44.transform;
            if(t.parent!=_parent44) return;
            var follow=t.position; var followRot=t.rotation;
            float drift=Vector3.Distance(follow,_world44), angle=Quaternion.Angle(followRot,_worldRot44);
            bool changed=drift>.0001f||angle>.001f;
            if(_mode45=="match"&&_capture45==null&&_main!=null)
            {
                // MD-DIAG-46: native overlay, same reference-to-tracked rigid
                // transform as the base camera. Preserve native camera offsets.
                var delta=_appliedRot*Quaternion.Inverse(_baseRot);
                var position=_appliedPos+delta*(_world44-_basePos);
                var rotation=delta*_worldRot44;
                if(Finite(position)&&Finite(rotation))
                {
                    _modified44=true;
                    t.position=position; t.rotation=rotation;
                }
                if(Time.unscaledTime>=_report44)
                    UuvrTrace.Log($"MD-DIAG-46: native match; base={_basePos}; tracked={_appliedPos}; source={_world44}; actual={t.position}; rotationDelta={Quaternion.Angle(_baseRot,_appliedRot):F3}; applied={_modified44}");
            }
            else if(_lock44&&changed)
            {
                _modified44=true;
                t.position=_world44; t.rotation=_worldRot44;
            }
            string state="mode="+(_lock44?"lock":"normal")+"; parent="+(_parent44==null?"none":_parent44.name)+"; followsMain="+changed;
            if(state!=_last44||Time.unscaledTime>=_report44)
            {
                _last44=state; _report44=Time.unscaledTime+1f;
                UuvrTrace.Log($"MD-DIAG-44: {state}; drift={drift:F4}; angle={angle:F3}; native={_world44}; inherited={follow}; rendered={t.position}; nativeRot={_worldRot44}; inheritedRot={followRot}; renderedRot={t.rotation}; applied={_modified44}; fov={_effect44.fieldOfView:F2}; aspect={_effect44.aspect:F3}");
            }
        }
        catch(Exception ex){RestoreEffect44(); UuvrTrace.Log("MD-DIAG-44: pose fallback: "+UuvrReflection.Describe(ex));}
    }

    // MD-DIAG-45: optional mono capture of the native perspective effects camera.
    // Use the same verified capture/presentation path as the two 2D effects.
    // Do not change the native camera's transform, stereo matrices or post shader.
    private static EffectCapture? _capture45;
    private static int _filter45Added;
    private static float _check45, _report45;
    private static bool _blocked45;
    private static string _mode45="";
    private static void ReleaseFilter45(int added)
    {
        if(added==0||_transparentPass==null) return;
        var filter=Read(_transparentPass,"m_FilteringSettings")!;
        Write(filter,"layerMask",(int)Read(filter,"layerMask")!&~added);
        Write(_transparentPass,"m_FilteringSettings",filter);
        _addedFilterBits&=~added;
    }
    private static void RemoveCapture45()
    {
        var e=_capture45;
        if(e==null) return;
        if(Stacks.Count!=1) throw new Exception("MD45 stack missing");
        var state=Stacks[0]; var next=ReadList(state.List);
        if(!EqualLists(next,state.After)) throw new Exception("MD45 stack ownership changed");
        int slot=next.FindIndex(c=>c==e.Pass.Camera);
        if(slot<0) throw new Exception("MD45 presentation slot missing");
        next[slot]=e.Original.Camera;
        SetList(state.List,next);
        if(!EqualLists(ReadList(state.List),next)) throw new Exception("MD45 restore verification failed");
        state.After.Clear(); state.After.AddRange(next);
        RestoreCamera(e.Original,true); CleanupPass(e.Pass); _effects.Remove(e);
        _capture45=null;
        ReleaseFilter45(_filter45Added); _filter45Added=0;
        UuvrTrace.Log("MD-DIAG-45: native EffectCamera3D restored; stack=["+StackNames(state.After)+"]");
    }
    private static void AddCapture45()
    {
        if(_main==null||Stacks.Count!=1||_effectsBefore==null||_transparentPass==null||_contentPass?.Texture==null)
            throw new Exception("MD45 requires active spatial compositor");
        var state=Stacks[0]; var before=ReadList(state.List);
        if(!EqualLists(before,state.After)) throw new Exception("MD45 stack ownership changed");
        var native=before.FindAll(c=>c!=null&&c.name=="EffectCamera3D");
        if(native.Count!=1) throw new Exception("MD45 expected exactly one native EffectCamera3D");
        var c=native[0]!; var data=Data(c)??throw new Exception("MD45 camera data missing");
        var md=Data(_main)??throw new Exception("MD45 main data missing");
        if(c.orthographic||c.targetTexture!=null||Read(data,"renderType")?.ToString()!="Overlay"||Read(data,"renderPostProcessing") is not false)
            throw new Exception("MD45 unexpected camera type/target/post-processing; native path retained");
        if(!SameRenderer(Read(data,"scriptableRenderer")!,Read(md,"scriptableRenderer")!))
            throw new Exception("MD45 renderer mismatch");
        var substack=Read(data,"m_Cameras");
        if(substack!=null&&ReadList(substack).Count!=0) throw new Exception("MD45 nested camera stack");
        int used=_main.cullingMask|_panelMask;
        foreach(var x in state.Before) if(x!=null) used|=x.cullingMask;
        foreach(var x in before) if(x!=null) used|=x.cullingMask;
        foreach(var x in Camera.allCameras) if(x!=null&&x.targetTexture==null&&!(x.name=="CardPictureCamera"&&x.farClipPlane<=.02f)) used|=x.cullingMask;
        int layer=-1;
        for(int i=30;i>=8;i--) if((used&(1<<i))==0&&string.IsNullOrEmpty(LayerMask.LayerToName(i))) {layer=i;break;}
        if(layer<0) throw new Exception("MD45 no isolated panel layer available");
        int bitsBefore=_addedFilterBits; bool stackTouched=false;
        CameraState? original=null; UiPass? pass=null; EffectCapture? e=null;
        try
        {
            EnablePanelLayers(1<<layer);
            original=Save(c,data);
            pass=MakePass("EffectCamera3D",_main,md,layer,_contentPass.Texture.width,_contentPass.Texture.height);
            e=new EffectCapture {Original=original,Pass=pass,LocalPosition=pass.Panel!.transform.localPosition,LocalScale=pass.Panel.transform.localScale};
            // Remove native overlay first, then convert to independent mono Base.
            var next=new List<Camera?>(before); next[next.FindIndex(x=>x==c)]=pass.Camera;
            stackTouched=true; SetList(state.List,next);
            ConfigureCapture(original,pass);
            if(Read(data,"allowXRRendering") is not false) throw new Exception("MD45 XR disable verification failed");
            if(!EqualLists(ReadList(state.List),next)) throw new Exception("MD45 stack verification failed");
            PanelLocal(pass,e.LocalPosition*TrackingScale,e.LocalScale*TrackingScale);
            pass.Panel.SetActive(c.isActiveAndEnabled); pass.CameraObject!.SetActive(true); pass.Camera!.enabled=c.isActiveAndEnabled;
            state.After.Clear(); state.After.AddRange(next);
            _effects.Add(e); _capture45=e; _filter45Added=_addedFilterBits&~bitsBefore;
            UuvrTrace.Log($"MD-DIAG-45: capture installed; source={c.name}; XR={Read(data,"allowXRRendering")}; post={Read(data,"renderPostProcessing")}; nativeFOV={c.fieldOfView:F2}; nativeAspect={c.aspect:F3}; target={pass.Texture?.name}; stack=[{StackNames(state.After)}]");
        }
        catch
        {
            _capture45=null; _filter45Added=0; if(e!=null) _effects.Remove(e);
            if(original!=null) RestoreCamera(original,true);
            if(stackTouched) {SetList(state.List,before); state.After.Clear(); state.After.AddRange(before);}
            CleanupPass(pass); ReleaseFilter45(_addedFilterBits&~bitsBefore);
            throw;
        }
    }
    private static void SyncCapture45()
    {
        if(!_tracking||_trackingApplied||Time.unscaledTime<_check45) return;
        _check45=Time.unscaledTime+.25f;
        var folder=UuvrPlugin.ModFolderPath; string mode="match";
        try
        {
            if(!string.IsNullOrEmpty(folder))
            {
                var path=System.IO.Path.Combine(folder,"mdvr-effect3d-capture.txt");
                if(System.IO.File.Exists(path)) mode=System.IO.File.ReadAllText(path).Trim().ToLowerInvariant();
            }
            if(mode!="capture"&&mode!="near"&&mode!="normal"&&mode!="match") mode="normal";
            if(mode!=_mode45) { _mode45=mode; _blocked45=false; UuvrTrace.Log("MD-DIAG-45: requested mode="+mode); UuvrTrace.Log("MD-DIAG-47: default=match; requested="+mode); }
            if(mode=="normal"||mode=="match") {RemoveCapture45();return;}
            if(_blocked45) return;
            if(_capture45==null) AddCapture45();
            else if(Read(_capture45.Original.Data,"renderPostProcessing") is not false) throw new Exception("MD45 source post-processing changed; native path restored");
        }
        catch(Exception ex)
        {
            _blocked45=true;
            UuvrTrace.Log("MD-DIAG-45: capture fallback: "+UuvrReflection.Describe(ex));
            if(_capture45!=null) RemoveCapture45();
        }
    }
    private static void ApplyProjection45()
    {
        var e=_capture45;
        if(e==null||_main==null||e.Original.Camera==null||e.Pass.Panel==null||e.Pass.Texture==null) return;
        try
        {
            var c=e.Original.Camera; var source=c.transform;
            // Anchor to the native reference camera BEFORE applying HMD tracking.
            // During a duel, use the field-origin plane; in menus, use existing UI depth.
            float depth=e.LocalPosition.z*TrackingScale;
            float fieldDepth=Vector3.Dot(-source.position,source.forward);
            if(_mode45!="near"&&float.IsFinite(fieldDepth)&&fieldDepth>depth&&fieldDepth<_main.farClipPlane-5f) depth=fieldDepth;
            float fov=c.fieldOfView, aspect=(float)e.Pass.Texture.width/e.Pass.Texture.height;
            float height=2f*depth*Mathf.Tan(fov*Mathf.Deg2Rad*.5f);
            if(!float.IsFinite(height)||fov<5f||fov>120f||height<=0f||depth>=_main.farClipPlane-1f) return;
            var t=e.Pass.Panel.transform;
            t.position=source.position+source.forward*depth; t.rotation=source.rotation;
            t.localScale=new Vector3(height*aspect,height,e.LocalScale.z*TrackingScale);
            if(Time.unscaledTime>=_report45)
            {
                _report45=Time.unscaledTime+1f;
                UuvrTrace.Log($"MD-DIAG-45: mode={_mode45}; depth={depth:F3}; FOV={fov:F2}; aspect={aspect:F3}; source={source.position}; panel={t.position}; scale={t.localScale}; XR={Read(e.Original.Data,"allowXRRendering")}; post={Read(e.Original.Data,"renderPostProcessing")}");
            }
        }
        catch(Exception ex)
        {
            if(Time.unscaledTime>=_report45){_report45=Time.unscaledTime+1f; UuvrTrace.Log("MD-DIAG-45: geometry fallback: "+UuvrReflection.Describe(ex));}
        }
    }

    // MD-DIAG-48: read-only native renderer inventory. No renderer, material,
    // camera, projection, input or shader state is modified by this probe.
    private static float _next48;
    private static string _camera48="";
    private static readonly Dictionary<int,string> Seen48=new();
    private static string Path48(Transform t)
    {
        string result=t.name;
        for(int i=0;i<24&&t.parent!=null;i++){t=t.parent;result=t.name+"/"+result;}
        return result;
    }
    private static void ProbeRectangles48()
    {
        if(_main==null||!_tracking||Time.unscaledTime<_next48) return;
        _next48=Time.unscaledTime+.25f;
        try
        {
            int mask=0; Camera? effect=null;
            var cameraInfo=new List<string>();
            foreach(var cam in Camera.allCameras)
            {
                if(cam==null||!cam.isActiveAndEnabled) continue;
                string name=cam.name;
                if(name=="EffectCamera3D"||name=="OverUICamera3D") {mask|=cam.cullingMask;if(name=="EffectCamera3D")effect=cam;}
                if(name.StartsWith("MD VR ",StringComparison.Ordinal)) continue;
                cameraInfo.Add(name+":mask="+cam.cullingMask.ToString("x8")+",target="+cam.targetTexture?.name+",ortho="+cam.orthographic+",rect="+cam.rect);
            }
            string cams=string.Join(" | ",cameraInfo);
            if(cams!=_camera48){_camera48=cams;UuvrTrace.Log("MD-DIAG-48: cameras "+cams);}
            if(mask==0){Seen48.Clear();return;}
            var current=new Dictionary<int,string>();
#if CPP
            var all=UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Renderer>());
#else
            var all=UnityEngine.Object.FindObjectsOfType<Renderer>();
#endif
            int count=0;
            foreach(var raw in all)
            {
#if CPP
                var r=raw?.TryCast<Renderer>();
#else
                var r=raw;
#endif
                if(r==null||!r.enabled||!r.gameObject.activeInHierarchy) continue;
                int layer=r.gameObject.layer;
                bool effectLayer=(mask&(1<<layer))!=0;
                var path=Path48(r.transform);
                string lower=path.ToLowerInvariant();
                // Also catch likely screen overlays on other camera layers.
                if(!effectLayer&&!(lower.Contains("fade")||lower.Contains("dark")||lower.Contains("dim")||lower.Contains("black")||lower.Contains("screen")||lower.Contains("loading"))) continue;
                if(++count>220){UuvrTrace.Log("MD-DIAG-48: renderer inventory capped at 220");break;}
                var materials=new List<string>();
                foreach(var m in r.sharedMaterials)
                {
                    if(m==null) continue;
                    materials.Add(m.name+"/"+m.shader?.name+"/q="+m.renderQueue);
                }
                int id=r.GetInstanceID();
                string signature=path+"; layer="+layer+"("+LayerMask.LayerToName(layer)+"); type="+r.GetType().Name+"; materials="+string.Join(" | ",materials);
                current[id]=signature;
                if(!Seen48.TryGetValue(id,out var previous)||previous!=signature)
                {
                    var b=r.bounds; var cam=effect??_main;
                    var v=cam.WorldToViewportPoint(b.center);
                    UuvrTrace.Log($"MD-DIAG-48: renderer ADD id={id}; {signature}; center={b.center}; size={b.size}; viewport={v}; parent={r.transform.parent?.name}; base={_basePos}; head={_headPos}");
                }
            }
            foreach(var old in Seen48) if(!current.ContainsKey(old.Key)) UuvrTrace.Log("MD-DIAG-48: renderer REMOVE id="+old.Key+"; "+old.Value);
            Seen48.Clear();foreach(var entry in current) Seen48[entry.Key]=entry.Value;
        }
        catch(Exception ex){_next48=Time.unscaledTime+2f;UuvrTrace.Log("MD-DIAG-48: probe failed: "+UuvrReflection.Describe(ex));}
    }

    // MD-DIAG-50: suppress only the native screen dimmer in VR, and
    // cancel HMD motion inherited by the camera-child Solo entry timeline.
    // Never disable a camera, a card model, or a particle renderer.
    private static Renderer? _filler49;
    private static Transform? _solo49, _soloParent49;
    private static Vector3 _soloLocal49, _soloWorld49;
    private static Quaternion _soloLocalRot49, _soloWorldRot49;
    private static bool _soloApplied49, _enable49=true;
    private static float _next49, _report49;
    private static string _state49="";
    private static void RestoreRectangles49()
    {
        var filler=_filler49; _filler49=null;
        try { if(filler!=null) filler.enabled=true; }
        catch(Exception ex){ReportRestoreFailure("ScreenFiller", ex);}
        var solo=_solo49; _solo49=null;
        bool applied=_soloApplied49; _soloApplied49=false;
        try
        {
            if(applied&&solo!=null&&solo.parent==_soloParent49)
            { solo.localPosition=_soloLocal49; solo.localRotation=_soloLocalRot49; }
        }
        catch(Exception ex){ReportRestoreFailure("Solo entry", ex);}
        _soloParent49=null;
    }
    // MD50: avoid IL2CPP string-in marshaling (Transform.Find/GetComponent(string)).
    // Only traverse direct children; name comparison is entirely managed.
    private static Transform? DirectChild50(Transform parent,string name)
    {
        int count=parent.childCount;
        for(int i=0;i<count;i++)
        {
            var child=parent.GetChild(i);
            if(child!=null&&string.Equals(child.name,name,StringComparison.Ordinal)) return child;
        }
        return null;
    }
    private static Transform? _sprite50;
    private static Renderer? _renderer50;
    private static float _fillerRetry50,_soloRetry50,_configRetry50;
    private static void PrepareRectangles49()
    {
        if(_mode45!="match"||_effect44==null||!MasterDuelRenderPose.RenderOnlyReady) return;
        float now=Time.unscaledTime;
        if(now<_configRetry50) return;
        try
        {
            if(now>=_next49)
            {
                _next49=now+.25f;
                var folder=UuvrPlugin.ModFolderPath;
                _enable49=string.IsNullOrEmpty(folder)||!System.IO.File.Exists(System.IO.Path.Combine(folder,"mdvr-md50-disabled.txt"));
            }
        }
        catch(Exception ex)
        {
            _configRetry50=now+2f;
            UuvrTrace.Log("MD-DIAG-50: config failed: "+ex);
            return;
        }
        if(!_enable49) return;
        var camera=_effect44.transform;
        // The two probes are independent. Never suppress the Solo probe if
        // the filler lookup fails, and never retry a failing lookup each frame.
        if(now>=_fillerRetry50)
        {
            string stage="find ScreenFiller";
            try
            {
                var filler=DirectChild50(camera,"ScreenFiller");
                stage="find Sprite";
                var sprite=filler==null?null:DirectChild50(filler,"Sprite");
                if(sprite!=null&&sprite.gameObject.activeInHierarchy&&sprite.gameObject.layer==16)
                {
                    if(_sprite50!=sprite||_renderer50==null)
                    {
                        stage="GetComponent(Renderer type)";
#if CPP
                        var raw=sprite.gameObject.GetComponent(Il2CppInterop.Runtime.Il2CppType.Of<Renderer>());
                        _renderer50=raw?.TryCast<Renderer>();
#else
                        _renderer50=sprite.gameObject.GetComponent<Renderer>();
#endif
                        _sprite50=sprite;
                        UuvrTrace.Log("MD-DIAG-50: ScreenFiller/Sprite resolved; renderer="+(_renderer50!=null));
                        if(_renderer50==null) _fillerRetry50=now+2f;
                    }
                    var r=_renderer50;
                    stage="disable exact filler renderer";
                    if(r!=null&&r.enabled)
                    {
                        _filler49=r;
                        r.enabled=false;
                    }
                }
            }
            catch(Exception ex)
            {
                var r=_filler49; _filler49=null;
                try {if(r!=null) r.enabled=true;} catch(Exception restore){ReportRestoreFailure("ScreenFiller", restore);}
                _sprite50=null; _renderer50=null; _fillerRetry50=now+2f;
                UuvrTrace.Log("MD-DIAG-50: filler failed at "+stage+": "+ex);
            }
        }
        if(now>=_soloRetry50)
        {
            try
            {
                var solo=DirectChild50(camera,"SoloTransitionDuelEntry(Clone)");
                if(solo!=null&&solo.gameObject.activeInHierarchy&&solo.parent==camera)
                {
                    _solo49=solo; _soloParent49=solo.parent;
                    _soloLocal49=solo.localPosition; _soloLocalRot49=solo.localRotation;
                    _soloWorld49=solo.position; _soloWorldRot49=solo.rotation;
                }
            }
            catch(Exception ex)
            {
                _solo49=null; _soloParent49=null; _soloRetry50=now+2f;
                UuvrTrace.Log("MD-DIAG-50: solo lookup failed: "+ex);
            }
        }
    }
    private static void ApplyRectangles49()
    {
        try
        {
            if(_solo49!=null&&_solo49.parent==_soloParent49)
            {
                _soloApplied49=true;
                _solo49.position=_soloWorld49; _solo49.rotation=_soloWorldRot49;
            }
            string state="enabled="+_enable49+"; fillerHidden="+(_filler49!=null)+"; soloAnchored="+_soloApplied49;
            if(state!=_state49||(_soloApplied49&&Time.unscaledTime>=_report49))
            {
                _state49=state; _report49=Time.unscaledTime+1f;
                UuvrTrace.Log("MD-DIAG-50: "+state+(_soloApplied49&&_solo49!=null?"; soloNative="+_soloWorld49+"; soloActual="+_solo49.position:""));
            }
        }
        catch(Exception ex){RestoreRectangles49();UuvrTrace.Log("MD-DIAG-50: apply failed: "+UuvrReflection.Describe(ex));}
    }

    internal static void ApplyTrackingFrame()
    {
        if(!_tracking||!_trackingReady||!_trackingPoseValid||_main==null||_contentPass?.Panel==null||_overlayPass?.Panel==null) return;
        try
        {
            var t=_main.transform; _basePos=t.position; _baseRot=t.rotation;
            // MD48 inventory disabled in MD49; targeted probes only.
            var c=_contentPass.Panel.transform; var o=_overlayPass.Panel.transform;
            var cp=c.position; var cr=c.rotation; var op=o.position; var orot=o.rotation;
            ApplyEffectProjection41();
            ApplyActivation42();
            ApplyProjection45();
            var effectPoses=new List<(Transform Transform,Vector3 Position,Quaternion Rotation)>();
            foreach(var e in _effects) if(e.Pass.Panel!=null) { var pt=e.Pass.Panel.transform; effectPoses.Add((pt,pt.position,pt.rotation)); }
            var basis=_baseRot*Quaternion.Inverse(_referenceRotation);
            _appliedPos=_basePos+basis*(_headPos-_referenceHead)*TrackingScale;
            _appliedRot=basis*_headRot;
            if(!Finite(_appliedPos)||!Finite(_appliedRot)) return;
            PrepareEffect44();
            PrepareRectangles49();
            _trackingApplied=true;
            t.position=_appliedPos; t.rotation=_appliedRot;
            ApplyEffect44();
            ApplyRectangles49();
            // Leave both UI surfaces at the game's reference pose, not at the HMD pose.
            c.position=cp; c.rotation=cr; o.position=op; o.rotation=orot;
            foreach(var e in effectPoses) { e.Transform.position=e.Position; e.Transform.rotation=e.Rotation; }
            ApplyIsolation43();
            ReportSolo42();
            if(Time.unscaledTime>=_trackingReport)
            {
                _trackingReport=Time.unscaledTime+1f;
                UuvrTrace.Log($"MD-DIAG-28: head={_headPos}; base={_basePos}; tracked={_appliedPos}; headRotation={_headRot}; trackedRotation={_appliedRot}; panel={c.position}; rayValid={_trackingRayValid}");
            }
        }
        catch(Exception ex) { UuvrTrace.Log("MD-DIAG-28: tracking stopped: "+UuvrReflection.Describe(ex)); StopTracking(); }
    }

    // Read-only mapping between the visible Content panel and the game world.
    // The existing stereo renderer, camera stack and panel transforms remain unchanged.
    internal static bool TryPanelRay(float u,float v,out Vector3 origin,out Vector3 direction)
    {
        origin=default; direction=default;
        if(_tracking) { origin=_rayOrigin; direction=_rayDirection; return _trackingRayValid; }
        if(!_active||_main==null||_contentPass?.Panel==null||!_contentPass.Panel.activeInHierarchy) return false;
        origin=_main.transform.position;
        var target=_contentPass.Panel.transform.TransformPoint(new Vector3(u-.5f,.5f-v,0));
        var delta=target-origin;
        if(delta.sqrMagnitude<1e-8f) return false;
        direction=delta.normalized;
        return float.IsFinite(direction.x)&&float.IsFinite(direction.y)&&float.IsFinite(direction.z);
    }
    internal static bool TryWorldToPanel(Vector3 point,out Vector2 uv)
    {
        uv=default;
        if(!_active||_main==null||_contentPass?.Panel==null) return false;
        var t=_contentPass.Panel.transform;
        var eye=t.InverseTransformPoint(_main.transform.position);
        var p=t.InverseTransformPoint(point);
        var d=p-eye;
        if(Mathf.Abs(d.z)<1e-6f) return false;
        float k=-eye.z/d.z;
        if(k<=0||!float.IsFinite(k)) return false;
        var hit=eye+d*k;
        uv=new Vector2(hit.x+.5f,.5f-hit.y);
        return float.IsFinite(uv.x)&&float.IsFinite(uv.y);
    }


    private sealed class CameraState
    {
        public Camera Camera=null!;
        public object Data=null!;
        public object RenderType=null!;
        public bool Xr, ClearDepth, Hdr, Msaa;
        public CameraClearFlags Clear;
        public Color Background;
        public RenderTexture? Target;
        public bool Changed;
    }
    private sealed class StackState
    {
        public Camera Owner=null!;
        public object List=null!;
        public readonly List<Camera?> Before=new();
        public readonly List<Camera?> After=new();
        public bool Changed, Applied;
    }
    private static PropertyInfo Prop(object x,string name)=>x.GetType().GetProperty(name,Flags)??throw new MissingMemberException(x.GetType().FullName,name);
    private static object? Read(object x,string name)=>Prop(x,name).GetValue(x);
    private static void Write(object x,string name,object value)=>Prop(x,name).SetValue(x,value);
    private static MethodInfo Method(object x,string name,params Type[] args)=>x.GetType().GetMethod(name,Flags,null,args,null)??throw new MissingMethodException(x.GetType().FullName,name);
    private static object? Data(Camera camera)
    {
        _dataType??=Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime")??UuvrTypeFinder.FindType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData");
        if(_dataType==null) return null;
#if CPP
        var c=camera.gameObject.GetComponent(Il2CppInterop.Runtime.Il2CppType.From(_dataType));
#else
        var c=camera.gameObject.GetComponent(_dataType);
#endif
        if(c==null) return null;
        return UuvrReflection.CastToType(c,_dataType);
    }
    private static bool Same(Camera? a,Camera? b)=>a==b;
    private static bool SameRenderer(object a,object b)
    {
        if(ReferenceEquals(a,b)) return true;
#if CPP
        if(a is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase x && b is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase y) return x.Pointer==y.Pointer;
#endif
        return a.Equals(b);
    }
    private static List<Camera?> ReadList(object list)
    {
        int count=(int)(Read(list,"Count")??throw new Exception("stack Count missing"));
        if(count<0||count>128) throw new Exception("unexpected camera stack size "+count);
        var get=Method(list,"get_Item",typeof(int));
        var result=new List<Camera?>();
        for(int i=0;i<count;i++) result.Add(get.Invoke(list,new object[]{i}) as Camera);
        return result;
    }
    private static void SetList(object list,List<Camera?> cameras)
    {
        var clear=Method(list,"Clear"); var add=Method(list,"Add",typeof(Camera));
        clear.Invoke(list,null);
        foreach(var c in cameras) add.Invoke(list,new object?[]{c});
    }
    private static bool EqualLists(List<Camera?> a,List<Camera?> b)
    {
        if(a.Count!=b.Count) return false;
        for(int i=0;i<a.Count;i++) if(!Same(a[i],b[i])) return false;
        return true;
    }
    private static string StackNames(List<Camera?> cameras)
    {
        var names=new List<string>(); foreach(var c in cameras) names.Add(c==null?"null":c.name);
        return string.Join(", ",names);
    }
    private static CameraState Save(Camera c,object data)=>new CameraState{
        Camera=c,Data=data,RenderType=Read(data,"renderType")??throw new Exception("renderType missing"),
        Xr=(bool)Read(data,"allowXRRendering")!,ClearDepth=(bool)Read(data,"m_ClearDepth")!,
        Hdr=c.allowHDR,Msaa=c.allowMSAA,Clear=c.clearFlags,Background=c.backgroundColor,Target=c.targetTexture
    };
    private static void RequireStackSupport(object data,object renderType)
    {
        var renderer=Read(data,"scriptableRenderer")??throw new Exception("URP renderer unavailable");
        var m=Method(renderer,"SupportsCameraStackingType",renderType.GetType());
        var overlay=Enum.Parse(renderType.GetType(),"Overlay");
        var basic=Enum.Parse(renderType.GetType(),"Base");
        if(m.Invoke(renderer,new[]{overlay}) is not bool o||!o||m.Invoke(renderer,new[]{basic}) is not bool b||!b)
            throw new Exception("renderer does not support a Base/Overlay camera stack");
    }
    public static Canvas? GetMenuCanvas(string name)
    {
        if(!_active) return null;
        return name=="ContentCanvas"?_contentCanvas:name=="OverlayCanvas"?_overlayCanvas:null;
    }
    private static void Discover()
    {
        var cameras=Camera.allCameras;
        Camera? main=null,content=null,overlay=null;
        foreach(var c in cameras)
        {
            if(c==null||!c.enabled||c.targetTexture!=null) continue;
            if(c.name=="Camera3D") { if(main!=null) throw new Exception("multiple Camera3D"); main=c; }
            if(c.name=="UIContentCamera") { if(content!=null) throw new Exception("multiple UIContentCamera"); content=c; }
            if(c.name=="UIOverlayCamera") { if(overlay!=null) throw new Exception("multiple UIOverlayCamera"); overlay=c; }
        }
        if(main==null||content==null||overlay==null) throw new Exception("expected Camera3D, UIContentCamera and UIOverlayCamera");
        if((main.cullingMask&1)==0||(content.cullingMask&1)!=0||(overlay.cullingMask&1)!=0) throw new Exception("layer 0 not isolated for the stereo panel");
        var cd=Data(content)??throw new Exception("UIContentCamera has no URP additional data");
        var od=Data(overlay)??throw new Exception("UIOverlayCamera has no URP additional data");
        var md=Data(main)??throw new Exception("Camera3D has no URP additional data");
        if(Read(md,"renderType")?.ToString()!="Base"||Read(md,"allowXRRendering") is not bool xr||!xr)
            throw new Exception("Camera3D is not a native XR-enabled URP Base camera");
        _content=Save(content,cd); _overlay=Save(overlay,od); _main=main;
        RequireStackSupport(cd,_content.RenderType); RequireStackSupport(od,_overlay.RenderType);
        var cr=Read(cd,"scriptableRenderer")??throw new Exception("content renderer missing");
        var overlayRenderer=Read(od,"scriptableRenderer")??throw new Exception("overlay renderer missing");
        if(!SameRenderer(cr,overlayRenderer)) throw new Exception("UI cameras use different URP renderer instances; do not merge incompatible passes");
#if CPP
        var canvases=UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Canvas>());
#else
        var canvases=UnityEngine.Object.FindObjectsOfType<Canvas>();
#endif
        foreach(var raw in canvases)
        {
#if CPP
            var c=raw?.TryCast<Canvas>();
#else
            var c=raw;
#endif
            if(c==null||!c.isRootCanvas||!c.enabled||c.renderMode!=RenderMode.ScreenSpaceCamera) continue;
            if(c.name=="ContentCanvas"&&c.worldCamera==content) _contentCanvas=c;
            if(c.name=="OverlayCanvas"&&c.worldCamera==overlay) _overlayCanvas=c;
        }
        if(_contentCanvas==null||_overlayCanvas==null) throw new Exception("original root Canvas assignments not found");
        // Save the original order, including all intervening effect cameras.
        foreach(var c in cameras)
        {
            if(c==null) continue;
            var d=Data(c); if(d==null) continue;
            var list=Read(d,"m_Cameras"); if(list==null) continue;
            var entries=ReadList(list);
            if(c==main)
            {
                if(entries.FindAll(x=>x==content).Count!=1 || entries.FindAll(x=>x==overlay).Count!=1)
                    throw new Exception("main stack must contain each original UI camera exactly once");
                var state=new StackState{Owner=c,List=list}; state.Before.AddRange(entries); Stacks.Add(state);
            }
            else if(entries.Contains(content)||entries.Contains(overlay)||((c==content||c==overlay)&&entries.Count!=0))
                throw new Exception("unexpected secondary UI stack: "+c.name);
        }
        if(Stacks.Count!=1) throw new Exception("main stack missing");
        RequireStackSupport(md,Read(md,"renderType")!);
        UuvrTrace.Log(Mark+$"preflight OK; original distances content={_contentCanvas.planeDistance}, overlay={_overlayCanvas.planeDistance}; camera types={_content.RenderType}/{_overlay.RenderType}; original projection ortho={content.orthographic}/{overlay.orthographic}");
    }
    // URP filters meshes by both the camera mask and the renderer's live
    // DrawObjectsPass filter. Inspect the latter, not the serialized asset.
    private static int GetTransparentMask(object mainData)
    {
        var r=Read(mainData,"scriptableRenderer")??throw new Exception("renderer missing");
        var t=Type.GetType("UnityEngine.Rendering.Universal.UniversalRenderer, Unity.RenderPipelines.Universal.Runtime")??UuvrTypeFinder.FindType("UnityEngine.Rendering.Universal.UniversalRenderer");
        if(t==null) throw new Exception("UniversalRenderer type unavailable");
        var actual=UuvrReflection.CastToType(r,t)??throw new Exception("not a UniversalRenderer");
        _transparentPass=Read(actual,"m_RenderTransparentForwardPass")??throw new Exception("transparent pass unavailable");
        var filter=Read(_transparentPass,"m_FilteringSettings")??throw new Exception("transparent filter unavailable");
        int mask=(int)Read(filter,"layerMask")!;
        var range=Read(filter,"renderQueueRange");
        UuvrTrace.Log(Mark+$"transparent filter mask=0x{mask:x8}; renderingLayerMask={Read(filter,"renderingLayerMask")}; queueRange={range}");
        return mask;
    }
    private static void EnablePanelLayers(int mask)
    {
        if(_transparentPass==null) return;
        var filter=Read(_transparentPass,"m_FilteringSettings")!;
        int before=(int)Read(filter,"layerMask")!;
        int after=before|mask;
        if(after!=before)
        {
            _addedFilterBits|=after&~before;
            Write(filter,"layerMask",after);
            Write(_transparentPass,"m_FilteringSettings",filter);
            int actual=(int)Read(Read(_transparentPass,"m_FilteringSettings")!,"layerMask")!;
            if((actual&mask)!=mask) throw new Exception("panel layer filter change failed");
            UuvrTrace.Log(Mark+$"transparent filter expanded 0x{before:x8} -> 0x{actual:x8}; added only unused panel layers");
        }
        else UuvrTrace.Log(Mark+"panel layers already accepted by transparent filter");
    }
    private static void RestoreFilter()
    {
        try
        {
            if(_transparentPass!=null&&_addedFilterBits!=0)
            {
                var f=Read(_transparentPass,"m_FilteringSettings")!;
                int current=(int)Read(f,"layerMask")!;
                Write(f,"layerMask",current&~_addedFilterBits);
                Write(_transparentPass,"m_FilteringSettings",f);
            }
        }
        catch(Exception ex){ReportRestoreFailure("transparent filter", ex);}
        _transparentPass=null; _addedFilterBits=0;
    }
    private static void ExitBaseProbe()
    {
        if(_main!=null&&_baseProbeAdded!=0) _main.cullingMask&=~_baseProbeAdded;
        _baseProbeAdded=0;
        if(_contentPass?.Camera!=null) _contentPass.Camera.cullingMask=1<<_contentPass.Layer;
        if(_overlayPass?.Camera!=null) _overlayPass.Camera.cullingMask=1<<_overlayPass.Layer;
    }
    private static void ReportPanel(UiPass? p)
    {
        if(p?.Panel==null||p.Camera==null||p.Renderer==null||p.Material==null) return;
        try
        {
            var center=p.Panel.transform.position;
            var vp=p.Camera.WorldToViewportPoint(center);
            var baseVp=_main==null?Vector3.zero:_main.WorldToViewportPoint(center);
            var rl=p.Renderer.GetType().GetProperty("renderingLayerMask",Flags)?.GetValue(p.Renderer);
            UuvrTrace.Log(Mark+$"panel '{p.Panel.name}': active={p.Panel.activeInHierarchy}; rendererEnabled={p.Renderer.enabled}; isVisible={p.Renderer.isVisible}; layer={p.Layer}; renderingLayerMask={rl}; shader={p.Material.shader?.name}; queue={p.Material.renderQueue}; world={center}; bounds={p.Renderer.bounds}; viewport={vp}; baseViewport={baseVp}; cameraPos={p.Camera.transform.position}; FOV={p.Camera.fieldOfView}; cameraMask=0x{p.Camera.cullingMask:x8}");
        }
        catch(Exception ex){UuvrTrace.Log(Mark+"panel report failed: "+UuvrReflection.Describe(ex));}
    }
    private static UiPass MakePass(string label, Camera main, object mainData, int layer, int width,int height)
    {
        var pass=new UiPass{Layer=layer};
        try
        {
            pass.Texture=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32);
            pass.Texture.name="MD VR "+label+" texture"; pass.Texture.antiAliasing=1; pass.Texture.useMipMap=false;
            if(!pass.Texture.Create()) throw new Exception("texture creation failed: "+label);
            float distance=Mathf.Max(1.6f,main.nearClipPlane+.3f);
            if(distance>=main.farClipPlane) throw new Exception("panel outside camera clip range");
            float heightWorld=distance*.72f;
            pass.Panel=GameObject.CreatePrimitive(PrimitiveType.Quad);
            pass.Panel.name="MD VR "+label+" panel"; pass.Panel.SetActive(false); pass.Panel.layer=layer;
            var collider=pass.Panel.GetComponent("Collider"); if(collider!=null) UnityEngine.Object.Destroy(collider);
            var rr=pass.Panel.GetComponent("MeshRenderer");
#if CPP
            var renderer=rr?.TryCast<Renderer>();
#else
            var renderer=rr as Renderer;
#endif
            if(renderer==null) throw new Exception("panel renderer missing");
            pass.Renderer=renderer;
            var mat=Canvas.GetDefaultCanvasMaterial(); if(mat==null) throw new Exception("UI material missing");
            pass.Material=new Material(mat); pass.Material.mainTexture=pass.Texture; pass.Material.renderQueue=4000;
            renderer.material=pass.Material;
            var t=pass.Panel.transform; t.SetParent(main.transform,false); t.localPosition=new Vector3(0,0,distance);
            t.localRotation=Quaternion.identity; t.localScale=new Vector3(heightWorld*width/height,heightWorld,1);
            pass.CameraObject=new GameObject("MD VR "+label+" pass"); pass.CameraObject.SetActive(false);
            var ct=pass.CameraObject.transform; ct.SetParent(main.transform,false); ct.localPosition=Vector3.zero; ct.localRotation=Quaternion.identity; ct.localScale=Vector3.one;
#if CPP
            pass.Camera=pass.CameraObject.AddComponent(Il2CppInterop.Runtime.Il2CppType.Of<Camera>())?.TryCast<Camera>();
#else
            pass.Camera=pass.CameraObject.AddComponent<Camera>();
#endif
            var cam=pass.Camera??throw new Exception("camera creation failed");
            // Do not clone potentially overridden XR view/projection/culling matrices.
            cam.nearClipPlane=main.nearClipPlane; cam.farClipPlane=main.farClipPlane;
            cam.orthographic=false; cam.fieldOfView=main.fieldOfView; cam.aspect=main.aspect;
            cam.rect=main.rect; cam.depth=main.depth; cam.allowHDR=main.allowHDR; cam.allowMSAA=main.allowMSAA;
            cam.useOcclusionCulling=false;
            cam.targetTexture=null; cam.cullingMask=1<<layer; cam.clearFlags=CameraClearFlags.Nothing;
            // Do not call stereoTargetEye: that crashed the original legacy mod.
#if CPP
            var raw=pass.CameraObject.AddComponent(Il2CppInterop.Runtime.Il2CppType.From(_dataType!));
#else
            var raw=pass.CameraObject.AddComponent(_dataType!);
#endif
            if(raw==null) throw new Exception("additional camera data creation failed");
            var data=Data(cam)??throw new Exception("new camera URP data missing");
            int rendererIndex=(int)Read(mainData,"m_RendererIndex")!;
            Method(data,"SetRenderer",typeof(int)).Invoke(data,new object[]{rendererIndex});
            var rt=Read(mainData,"renderType")!;
            Write(data,"renderType",Enum.Parse(rt.GetType(),"Overlay"));
            Write(data,"allowXRRendering",true); Write(data,"m_ClearDepth",true);
            Write(data,"renderPostProcessing",false);
            if(!SameRenderer(Read(data,"scriptableRenderer")!,Read(mainData,"scriptableRenderer")!))
                throw new Exception("new camera renderer mismatch");
            UuvrTrace.Log(Mark+$"prepared {label} pass; layer={layer}; renderer={rendererIndex}; XR=True");
            return pass;
        }
        catch { CleanupPass(pass); throw; }
    }
    private static void ConfigureCapture(CameraState s,UiPass pass)
    {
        s.Changed=true;
        Write(s.Data,"renderType",Enum.Parse(s.RenderType.GetType(),"Base"));
        Write(s.Data,"allowXRRendering",false);
        s.Camera.clearFlags=CameraClearFlags.SolidColor; s.Camera.backgroundColor=Color.clear;
        s.Camera.allowHDR=false; s.Camera.allowMSAA=false; s.Camera.targetTexture=pass.Texture;
        if(s.Camera.targetTexture!=pass.Texture || Read(s.Data,"renderType")?.ToString()!="Base")
            throw new Exception("capture state not applied: "+s.Camera.name);
    }
    // Two orthographic screen-effect passes may remain head-relative in XR even
    // when the game UI is spatially anchored. Capture only those original 2D passes,
    // retaining every 3D camera and the order of the stack. Opt-in because additive
    // shaders can lose alpha when captured on transparent black.
    internal static void ToggleEffectCapture()
    {
        if(_effectsBefore!=null) { RestoreEffectCapture(); return; }
        if(!_active||!_tracking||_main==null||Stacks.Count!=1||_transparentPass==null||_viewMode!=0)
        { UuvrTrace.Log("MD-DIAG-28: spatial effects require active tracking, compositor and normal presentation"); return; }
        var state=Stacks[0];
        try
        {
            if(!EqualLists(ReadList(state.List),state.After)) throw new Exception("effect stack ownership changed");
            var targets=state.After.FindAll(c=>c!=null&&(c.name=="EffectCamera2D"||c.name=="OverUICamera2D"));
            if(targets.Count!=2) throw new Exception("expected two original 2D effects cameras");
            var md=Data(_main)??throw new Exception("main renderer data missing");
            int used=0; foreach(var c in state.Before) if(c!=null) used|=c.cullingMask;
            foreach(var c in state.After) if(c!=null) used|=c.cullingMask;
            used|=_main.cullingMask|_panelMask;
            foreach(var c in Camera.allCameras) if(c!=null&&c.targetTexture==null) used|=c.cullingMask;
            var layers=new List<int>();
            for(int i=30;i>=8&&layers.Count<2;i--) if((used&(1<<i))==0&&string.IsNullOrEmpty(LayerMask.LayerToName(i))) layers.Add(i);
            if(layers.Count!=2) throw new Exception("no two isolated effect panel layers");
            _effectsBefore=new List<Camera?>(state.After); _effectBitsBefore=_addedFilterBits;
            // Do this before converting the original orthographic cameras to
            // off-screen Base cameras. The ARGB32 targets already carry alpha.
            EnsureEffectAlpha();
            _nextAlphaCheck=Time.unscaledTime+1f;
            MasterDuelAlphaProbe.Install();
            UuvrTrace.Log("MD-DIAG-30: native Alpha Processing verified; retaining effect camera post-processing and ARGB32 targets");
            EnablePanelLayers((1<<layers[0])|(1<<layers[1]));
            int width=_contentPass!.Texture!.width,height=_contentPass.Texture.height;
            for(int i=0;i<targets.Count;i++)
            {
                var c=targets[i]!; var data=Data(c)??throw new Exception("effect camera data missing");
                if(!c.orthographic||c.targetTexture!=null||Read(data,"renderType")?.ToString()!="Overlay") throw new Exception("unexpected effect camera state: "+c.name);
                if(!SameRenderer(Read(data,"scriptableRenderer")!,Read(md,"scriptableRenderer")!)) throw new Exception("effect renderer differs from main");
                var original=Save(c,data);
                var pass=MakePass(c.name,_main,md,layers[i],width,height);
                var e=new EffectCapture {Original=original,Pass=pass,LocalPosition=pass.Panel!.transform.localPosition,LocalScale=pass.Panel.transform.localScale};
                _effects.Add(e);
                ConfigureCapture(original,pass);
                PanelLocal(pass,e.LocalPosition*TrackingScale,e.LocalScale*TrackingScale);
            }
            var next=new List<Camera?>(_effectsBefore);
            foreach(var e in _effects) { int i=next.FindIndex(c=>c==e.Original.Camera); if(i<0) throw new Exception("effect slot lost"); next[i]=e.Pass.Camera; }
            SetList(state.List,next);
            if(!EqualLists(ReadList(state.List),next)) throw new Exception("effect replacement verification failed");
            state.After.Clear(); state.After.AddRange(next);
            foreach(var e in _effects) { e.Pass.Panel!.SetActive(true); e.Pass.CameraObject!.SetActive(true); }
            UuvrTrace.Log("MD-DIAG-28: spatial 2D effects capture enabled; stack=["+StackNames(state.After)+"]");
        }
        catch(Exception ex) { UuvrTrace.Log("MD-DIAG-28: spatial effect setup failed: "+UuvrReflection.Describe(ex)); RestoreEffectCapture(); }
    }
    internal static void SyncEffectCapture()
    {
        if(_effectsBefore==null) return;
        try
        {
            SyncCapture45();
            if(Time.unscaledTime>=_nextAlphaCheck)
            {
                _nextAlphaCheck=Time.unscaledTime+1f;
                EnsureEffectAlpha();
            }
            foreach(var e in _effects)
            {
                if(e.Original.Camera==null||e.Pass.Panel==null||e.Pass.Camera==null) throw new Exception("effect capture camera destroyed");
                bool live=e.Original.Camera.isActiveAndEnabled;
                if(e.Pass.Panel.activeSelf!=live) { e.Pass.Panel.SetActive(live); UuvrTrace.Log("MD-DIAG-28: effect pass "+e.Original.Camera.name+" active="+live); }
                if(e.Pass.Camera.enabled!=live) e.Pass.Camera.enabled=live;
            }
        }
        catch(Exception ex) { UuvrTrace.Log("MD-DIAG-28: effect sync failed: "+UuvrReflection.Describe(ex)); RestoreEffectCapture(); }
    }
    private static void RestoreEffectCapture()
    {
        if(_effectsBefore==null) return;
        try
        {
            if(Stacks.Count==1)
            {
                var state=Stacks[0]; var now=ReadList(state.List);
                // Restore only the owned substitutions, preserving unrelated game edits.
                foreach(var e in _effects)
                {
                    int slot=now.FindIndex(c=>c==e.Pass.Camera);
                    if(slot>=0) now[slot]=e.Original.Camera;
                    else if(!now.Contains(e.Original.Camera))
                    { int original=_effectsBefore.FindIndex(c=>c==e.Original.Camera); if(original>=0) now.Insert(Math.Min(original,now.Count),e.Original.Camera); }
                }
                SetList(state.List,now); state.After.Clear(); state.After.AddRange(now);
            }
        }
        catch(Exception ex) { ReportRestoreFailure("effect stack", ex); }
        foreach(var e in _effects) { RestoreCamera(e.Original,true); CleanupPass(e.Pass); }
        try
        {
            int extra=_addedFilterBits&~_effectBitsBefore;
            if(extra!=0&&_transparentPass!=null)
            {
                var f=Read(_transparentPass,"m_FilteringSettings")!;
                Write(f,"layerMask",(int)Read(f,"layerMask")!&~extra); Write(_transparentPass,"m_FilteringSettings",f);
            }
            _addedFilterBits=_effectBitsBefore;
        }
        catch(Exception ex) { ReportRestoreFailure("effect filter", ex); }
        _effects.Clear(); _effectsBefore=null;
        _capture45=null; _filter45Added=0; _blocked45=false; _mode45=""; _check45=0;
        RestoreEffectAlpha();
        UuvrTrace.Log("MD-DIAG-28: spatial 2D effect capture disabled");
    }
    private static void CleanupPass(UiPass? p)
    {
        if(p==null) return;
        void Try(Action a){try{a();}catch(Exception ex){ReportRestoreFailure("UI pass cleanup", ex);}}
        Try(()=>{if(p.Panel!=null){p.Panel.SetActive(false);UnityEngine.Object.Destroy(p.Panel);}});
        Try(()=>{if(p.CameraObject!=null){p.CameraObject.SetActive(false);UnityEngine.Object.Destroy(p.CameraObject);}});
        Try(()=>{if(p.Material!=null)UnityEngine.Object.Destroy(p.Material);});
        Try(()=>{if(p.Texture!=null){p.Texture.Release();UnityEngine.Object.Destroy(p.Texture);}});
    }
    public static void Toggle()
    {
        if(_active){Restore();return;}
        try
        {
            Discover();
            int width=Math.Max(1,Screen.width), height=Math.Max(1,Screen.height);
            if(width>8192||height>8192) throw new Exception("unexpected render target dimensions");
            var main=_main!; var mainData=Data(main)!; var state=Stacks[0];
            // Use layers absent from every screen camera's mask. CardPictureCamera
            // is a separate tiny near/far render target and is not part of this stack.
            int mask=0; foreach(var c in Camera.allCameras) if(c!=null&&c.targetTexture==null) mask|=c.cullingMask;
            int allowed=-1;
            try{allowed=GetTransparentMask(mainData);}catch(Exception ex){UuvrTrace.Log(Mark+"transparent filter inspection unavailable: "+UuvrReflection.Describe(ex));}
            var layers=new List<int>();
            for(int phase=0;phase<2&&layers.Count<2;phase++)
                for(int i=30;i>=8&&layers.Count<2;i--)
                    if((mask&(1<<i))==0&&string.IsNullOrEmpty(LayerMask.LayerToName(i))&&!layers.Contains(i)&&(phase==1||(allowed&(1<<i))!=0)) layers.Add(i);
            if(layers.Count!=2) throw new Exception("no two isolated unnamed panel layers available");
            _panelMask=(1<<layers[0])|(1<<layers[1]);
            EnablePanelLayers(_panelMask);
            _contentPass=MakePass("Content",main,mainData,layers[0],width,height);
            _overlayPass=MakePass("Overlay",main,mainData,layers[1],width,height);
            foreach(var c in state.Before) state.After.Add(c==_content!.Camera?_contentPass.Camera:c==_overlay!.Camera?_overlayPass.Camera:c);
            ConfigureCapture(_content!,_contentPass); ConfigureCapture(_overlay!,_overlayPass);
            state.Changed=true; SetList(state.List,state.After); state.Applied=true;
            if(!EqualLists(ReadList(state.List),state.After)) throw new Exception("stack replacement verification failed");
            _contentPass.Panel!.SetActive(true); _overlayPass.Panel!.SetActive(true);
            _contentPass.CameraObject!.SetActive(true); _overlayPass.CameraObject!.SetActive(true);
            _active=true; _nextCheck=0; _viewMode=0;
            UuvrTrace.Log(Mark+$"stack {state.Owner.name}: [{StackNames(state.Before)}] -> [{StackNames(state.After)}]");
            UuvrTrace.Log(Mark+$"ordered stereo UI compositor active; two textures={width}x{height}; original Canvas layout preserved");
            Report();
        }
        catch(Exception ex){UuvrTrace.Log(Mark+"compositor setup failed: "+UuvrReflection.Describe(ex));Restore();Report();}
    }
    // Diagnostic only: isolate presentation meshes, never disable game cameras or effects.
    public static void CyclePresentation()
    {
        if(!_active || _contentPass?.Panel==null || _overlayPass?.Panel==null) return;
        RestoreEffectCapture(); // do not mix the F11 isolation probe with F12
        ExitBaseProbe();
        _viewMode=(_viewMode+1)%5;
        _contentPass.Panel.SetActive(_viewMode==0||_viewMode==1||_viewMode==4);
        _overlayPass.Panel.SetActive(_viewMode==0||_viewMode==2||_viewMode==4);
        // Diagnostic comparison only: submit the SAME meshes to the known
        // base pass, without deleting or reordering any of the game's effects.
        if(_viewMode==4&&_main!=null&&_contentPass.Camera!=null&&_overlayPass.Camera!=null)
        {
            _baseProbeAdded=_panelMask&~_main.cullingMask;
            _main.cullingMask|=_panelMask;
            _contentPass.Camera.cullingMask=0; _overlayPass.Camera.cullingMask=0;
        }
        UuvrTrace.Log(Mark+"F11 presentation="+PresentationName());
    }
    private static string PresentationName()=>_viewMode==0?"both":_viewMode==1?"content-only":_viewMode==2?"overlay-only":_viewMode==3?"no-panels":"base-pass-probe";
    public static void CaptureTextures(string stem)
    {
        if(!_active) return;
        UuvrTrace.Log(Mark+"F9 raw capture; presentation="+PresentationName());
        MasterDuelAlphaProbe.Report();
        if(_alphaAsset!=null&&_alphaEffective!=null)
        {
            try { UuvrTrace.Log("MD-DIAG-30: F9 URP alpha effective="+_alphaEffective.GetValue(_alphaAsset)); }
            catch(Exception ex) { UuvrTrace.Log("MD-DIAG-30: alpha diagnostic failed: "+UuvrReflection.Describe(ex)); }
        }
        ReportPanel(_contentPass); ReportPanel(_overlayPass);
        if(_contentPass?.Texture!=null) MasterDuelTextureDump.Save(_contentPass.Texture,stem+"-content");
        if(_overlayPass?.Texture!=null) MasterDuelTextureDump.Save(_overlayPass.Texture,stem+"-overlay");
        foreach(var e in _effects) { ReportPanel(e.Pass); if(e.Pass.Texture!=null) MasterDuelTextureDump.Save(e.Pass.Texture,stem+"-"+e.Original.Camera.name); }
    }
    public static void Tick()
    {
        if(!_active||Time.unscaledTime<_nextCheck) return;
        _nextCheck=Time.unscaledTime+.5f;
        try
        {
            if(_main==null||_contentPass?.Panel==null||_overlayPass?.Panel==null||_contentPass.Camera==null||_overlayPass.Camera==null||_contentPass.Texture==null||_overlayPass.Texture==null||_content==null||_overlay==null||_content.Camera==null||_overlay.Camera==null||_contentCanvas==null||_overlayCanvas==null||_content.Camera.targetTexture!=_contentPass.Texture||_overlay.Camera.targetTexture!=_overlayPass.Texture||_contentCanvas.worldCamera!=_content.Camera||_overlayCanvas.worldCamera!=_overlay.Camera||Stacks.Count!=1||!EqualLists(ReadList(Stacks[0].List),Stacks[0].After))
                throw new Exception("compositor ownership or stack changed");
        }
        catch(Exception ex){UuvrTrace.Log(Mark+"stopping ordered compositor: "+UuvrReflection.Describe(ex));MasterDuelAirMouse.Stop();Restore();}
    }
    private static void RestoreCamera(CameraState? s,bool content)
    {
        if(s==null||!s.Changed||s.Camera==null) return;
        // Each operation is isolated, so a failed property doesn't prevent the others.
        void Try(Action a) { try{a();}catch(Exception ex){ReportRestoreFailure("camera", ex);} }
        {
            Try(()=>s.Camera.targetTexture=s.Target);
            Try(()=>s.Camera.clearFlags=s.Clear); Try(()=>s.Camera.backgroundColor=s.Background);
            Try(()=>s.Camera.allowHDR=s.Hdr); Try(()=>s.Camera.allowMSAA=s.Msaa);
        }
        Try(()=>Write(s.Data,"renderType",s.RenderType)); Try(()=>Write(s.Data,"allowXRRendering",s.Xr));
        Try(()=>Write(s.Data,"m_ClearDepth",s.ClearDepth));
    }
    private static bool _restoreFailed;
    internal static bool RestorationFailed => _restoreFailed;

    private static void ReportRestoreFailure(string stage, Exception exception)
    {
        _restoreFailed = true;
        UuvrTrace.LogError($"MD camera restoration failed ({stage})", exception);
    }

    public static bool Restore()
    {
        var hadState=_active||_content!=null||_overlay!=null||_contentPass!=null||_overlayPass!=null;
        _active=false;
        try { StopTracking(); } catch(Exception ex) { ReportRestoreFailure("tracking", ex); }
        try { RestoreEffectCapture(); } catch(Exception ex) { ReportRestoreFailure("effect capture", ex); }
        try { ExitBaseProbe(); } catch(Exception ex) { ReportRestoreFailure("base probe", ex); }
        RestoreFilter(); _panelMask=0;
        RestoreCamera(_content,true); RestoreCamera(_overlay,false);
        foreach(var s in Stacks)
        {
            if(!s.Changed||s.Owner==null) continue;
            try
            {
                // Restore exact snapshot unless the game has since edited that list.
                var now=ReadList(s.List);
                if(!s.Applied||EqualLists(now,s.After)) SetList(s.List,s.Before);
                else
                {
                    var adjusted=new List<Camera?>(now);
                    foreach(var c in s.After) if(c!=null&&!s.Before.Contains(c)) adjusted.RemoveAll(x=>x==c);
                    for(int i=0;i<s.Before.Count;i++) { var c=s.Before[i]; if(c!=null&&!s.After.Contains(c)&&!adjusted.Contains(c)) adjusted.Insert(Math.Min(i,adjusted.Count),c); }
                    if(!EqualLists(now,adjusted)) SetList(s.List,adjusted);
                }
            }
            catch(Exception ex){ReportRestoreFailure("camera stack", ex);}
        }
        Stacks.Clear();
        CleanupPass(_contentPass); CleanupPass(_overlayPass);
        _contentPass=null; _overlayPass=null; _content=null; _overlay=null; _main=null; _contentCanvas=null; _overlayCanvas=null;
        if (hadState)
        {
            if (_restoreFailed) UuvrTrace.LogWarning(Mark + "UI compositor restoration incomplete.");
            else UuvrTrace.Log(Mark + "UI compositor restored");
        }
        return !_restoreFailed;
    }
    public static void Report()
    {
        try
        {
            UuvrTrace.Log(Mark+"--- UI render pipeline report; compositor="+_active+" ---");
            foreach(var c in Camera.allCameras)
            {
                if(c==null) continue;
                try
                {
                    var d=Data(c);
                    var list=d==null?null:Read(d,"m_Cameras");
                    var stack=list==null?"n/a":StackNames(ReadList(list));
                    var type=d==null?null:Read(d,"renderType"); var xr=d==null?null:Read(d,"allowXRRendering");
                    var post=d==null?null:Read(d,"renderPostProcessing");
                    var clearDepth=d==null?null:Read(d,"m_ClearDepth");
                    UuvrTrace.Log(Mark+$"camera '{c.name}': type={type}; allowXR={xr}; post={post}; clearDepth={clearDepth}; stack=[{stack}]; ortho={c.orthographic}; near/far={c.nearClipPlane}/{c.farClipPlane}; rect={c.rect}; target={c.targetTexture?.name}; HDR={c.allowHDR}; clear={c.clearFlags}; mask=0x{c.cullingMask:x8}");
                }
                catch(Exception ex){UuvrTrace.Log(Mark+"camera report error: "+UuvrReflection.Describe(ex));}
            }
            if(_contentCanvas!=null&&_overlayCanvas!=null) UuvrTrace.Log(Mark+$"Canvas layout preserved: content camera={_contentCanvas.worldCamera?.name}, distance={_contentCanvas.planeDistance}; overlay camera={_overlayCanvas.worldCamera?.name}, distance={_overlayCanvas.planeDistance}");
            ReportPanel(_contentPass); ReportPanel(_overlayPass);
            UuvrTrace.Log(Mark+"--- end UI render pipeline report ---");
        }
        catch(Exception ex){UuvrTrace.Log(Mark+"render pipeline report failed: "+UuvrReflection.Describe(ex));}
    }
}
