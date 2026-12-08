using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Uuvr;

// Optional: keep the original game-camera pose throughout simulation and apply
// HMD offsets only around the actual URP Render invocation. Do not patch duel
// state, card positions, timelines or animation completion.
internal static class MasterDuelRenderPose
{
    private static bool _requested, _installed, _reportedMissing;
    private static int _seenFrame=-100, _requestFrame, _depth;
    private static Harmony? _harmony;
    private static bool Tracking => UuvrCore.Instance?.IsVrEnabled==true && MasterDuelUiTest.IsActive && MasterDuelUiTest.TrackingEnabled;
    internal static bool RenderOnlyReady => _requested && _seenFrame>=0 && Time.frameCount-_seenFrame<=2;

    internal static void SetRequested(bool enabled)
    {
        if(enabled==_requested) return;
        if(!enabled)
        {
            _requested=false; _depth=0; MasterDuelUiTest.RestoreTrackingFrame();
            UuvrTrace.Log("MD-DIAG-28: render-only OFF; using original 27 LateUpdate tracking"); return;
        }
        if(!Tracking) { UuvrTrace.Log("MD-DIAG-28: render-only requires active VR and spatial tracking"); return; }
        try
        {
            if(!_installed)
            {
                var t=UuvrTypeFinder.FindType("UnityEngine.Rendering.Universal.UniversalRenderPipeline")
                    ??throw new Exception("URP type missing");
                MethodInfo? render=null;
                foreach(var m in t.GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic))
                {
                    var p=m.GetParameters();
                    if(m.DeclaringType!=t||m.Name!="Render"||m.ReturnType!=typeof(void)||p.Length!=2||
                       p[0].ParameterType.FullName!="UnityEngine.Rendering.ScriptableRenderContext"||
                       p[1].ParameterType.FullName?.Contains("UnityEngine.Camera")!=true||
                       p[1].ParameterType.FullName?.Contains("List`1")!=true) continue;
                    if(render!=null) throw new Exception("ambiguous URP Render overload");
                    render=m;
                }
                if(render==null) throw new Exception("verified URP Render signature unavailable");
                var flags=BindingFlags.Static|BindingFlags.NonPublic;
                _harmony=new Harmony("little-starlight.masterduel.renderpose28");
                _harmony.Patch(render,
                    prefix:new HarmonyMethod(typeof(MasterDuelRenderPose).GetMethod(nameof(BeforeRender),flags)!),
                    postfix:new HarmonyMethod(typeof(MasterDuelRenderPose).GetMethod(nameof(AfterRender),flags)!),
                    finalizer:new HarmonyMethod(typeof(MasterDuelRenderPose).GetMethod(nameof(RenderFailed),flags)!));
                _installed=true;
                UuvrTrace.Log("MD-DIAG-28: URP render boundary patch installed: "+render);
            }
            _seenFrame=-100; _requestFrame=Time.frameCount; _reportedMissing=false; _requested=true;
            UuvrTrace.Log("MD-DIAG-28: automatic render-only requested; 27 tracking remains fallback until callback verified");
        }
        catch(Exception ex) { _requested=false; UuvrTrace.Log("MD-DIAG-28: render-only patch unavailable: "+UuvrReflection.Describe(ex)); }
    }

    internal static void Stop()
    {
        _requested = false;
        _depth = 0;
        _seenFrame = -100;
        try { MasterDuelUiTest.RestoreTrackingFrame(); }
        finally
        {
            _harmony?.UnpatchSelf();
            _harmony = null;
            _installed = false;
        }
    }
    internal static void BeginUpdate()
    {
        // Failsafe if rendering aborted before postfix. Core restores pose next.
        if(_depth!=0) { _depth=0; UuvrTrace.Log("MD-DIAG-28: render boundary not balanced; Update restoring pose"); }
    }
    internal static void LateUpdate()
    {
        if(!Tracking) return;
        if(RenderOnlyReady) return;
        if(_requested&&!_reportedMissing&&Time.frameCount-_requestFrame>120)
        {
            _reportedMissing=true;
            UuvrTrace.Log("MD-DIAG-28: URP callback not observed recently; using 27 LateUpdate fallback");
        }
        MasterDuelUiTest.ApplyTrackingFrame();
    }
    private static void BeforeRender()
    {
        if(!_requested||!Tracking) return;
        if(_depth++!=0) return;
        try
        {
            bool first=_seenFrame<0;
            _seenFrame=Time.frameCount;
            if(first) UuvrTrace.Log("MD-DIAG-28: URP render callback verified; HMD applied only at render boundary");
            MasterDuelUiTest.RestoreTrackingFrame();
            if (!MasterDuelUiTest.RestorationFailed) MasterDuelUiTest.ApplyTrackingFrame();
            else UuvrCore.Instance?.RequestStop("camera restoration failed before URP rendering", requiresRestart: true);
        }
        catch(Exception ex)
        {
            _requested=false; _depth=0;
            UuvrTrace.LogError("MD-DIAG-28: render-only prefix failed", ex);
            RestoreAfterRender();
        }
    }
    private static void AfterRender()
    {
        if(_depth<=0) return;
        if(--_depth==0) RestoreAfterRender();
    }

    private static void RenderFailed(Exception? __exception)
    {
        if (__exception == null || _depth == 0) return;
        _depth = 0;
        RestoreAfterRender();
    }

    private static void RestoreAfterRender()
    {
        try
        {
            MasterDuelUiTest.RestoreTrackingFrame();
            if (!MasterDuelUiTest.RestorationFailed) return;
        }
        catch (Exception exception)
        {
            UuvrTrace.LogError("XR render pose restoration failed", exception);
        }
        _requested = false;
        UuvrCore.Instance?.RequestStop("camera restoration failed after URP rendering", requiresRestart: true);
    }
}
