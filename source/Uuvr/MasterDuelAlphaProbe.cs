using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Uuvr;

// Replace the shader only in the spatial effect camera UberPost pass.
// Use a private material and retain the original graph and render callback.
internal static class MasterDuelAlphaProbe
{
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags All = Instance | BindingFlags.Static;
    private static Harmony? _harmony;
    private static bool _attempted, _replacementFailed;
    private static object? _bundle;
    private static Shader? _replacement;
    private static HideFlags _originalShaderFlags;
    private static readonly Dictionary<int,Material> ReplacementMaterials=new();
    private static readonly HashSet<int> Applied=new();
    private static void LoadReplacement()
    {
        string? pending=null;
        bool marked=false;
        try
        {
            var folder=UuvrPlugin.ModFolderPath;
            if(string.IsNullOrEmpty(folder))throw new Exception("UUVR folder unavailable");
            string path=Path.Combine(folder,"mdvr-uberpost-alpha.bundle");
            if(!File.Exists(path))throw new FileNotFoundException("Compile/install the shader bundle first",path);
            pending=Path.Combine(folder,"mdvr-uberpost-alpha.testing");
            if(File.Exists(pending))throw new Exception("previous shader validation was interrupted; inspect the log before removing the .testing marker");
            File.WriteAllText(pending,DateTime.UtcNow.ToString("O"));marked=true;
            var t=Type.GetType("UnityEngine.AssetBundle, UnityEngine.AssetBundleModule",false);
            if(t==null)
            {
                foreach(var f in UuvrTypeFinder.GetInteropAssemblyPaths())
                    if(Path.GetFileName(f).Equals("UnityEngine.AssetBundleModule.dll",StringComparison.OrdinalIgnoreCase))
                    {t=Assembly.LoadFrom(f).GetType("UnityEngine.AssetBundle");break;}
            }
            if(t==null)throw new Exception("AssetBundle wrapper unavailable");
            var load=t.GetMethod("LoadFromFile",All,null,new[]{typeof(string)},null);
            UuvrTrace.Log("MD-DIAG-35: loading private shader bundle; graphics API="+SystemInfo.graphicsDeviceType);
            if(load!=null)_bundle=load.Invoke(null,new object[]{path});
            else
            {
                load=t.GetMethod("LoadFromFile",All,null,new[]{typeof(string),typeof(uint),typeof(ulong)},null)
                    ??throw new MissingMethodException(t.FullName,"LoadFromFile");
                _bundle=load.Invoke(null,new object[]{path,0u,0ul});
            }
            UuvrTrace.Log("MD-DIAG-36: LoadFromFile returned");if(_bundle is not UnityEngine.Object bundleObject||bundleObject==null)throw new Exception("shader AssetBundle load failed");
            UuvrTrace.Log("MD-DIAG-37: entering LoadAllAssets"); var all=t.GetMethod("LoadAllAssets",Instance,null,Type.EmptyTypes,null)??throw new MissingMethodException("LoadAllAssets"); var result=all.Invoke(_bundle,null); UuvrTrace.Log("MD-DIAG-37: LoadAllAssets returned"); if(result is not System.Collections.IEnumerable items)throw new Exception("Asset collection unavailable"); Shader? shader=null; foreach(var item in items){if(item is UnityEngine.Object obj && obj!=null){UuvrTrace.Log("MD-DIAG-37: ASSET FOUND: "+obj.name); var candidate=obj.TryCast<Shader>(); if(candidate!=null && candidate.name=="Hidden/MDVR/UberPostAlpha")shader=candidate; var text=obj.TryCast<TextAsset>(); if(text!=null)UuvrTrace.Log("MD-DIAG-37: TEXT CONTENT: "+text.text);}}
            if(shader==null||shader.name!="Hidden/MDVR/UberPostAlpha"||!shader.isSupported)
                throw new Exception("replacement shader missing or unsupported");
            UuvrTrace.Log("MD-DIAG-35: candidate loaded; validating before any live pass substitution");
            if(!MasterDuelShaderProbe.Validate(shader))throw new Exception("GPU alpha validation failed; not substituting unverified shader");
            _originalShaderFlags = shader.hideFlags;
            shader.hideFlags |= HideFlags.DontUnloadUnusedAsset; _replacement=shader; UuvrTrace.Log("MD-DIAG-38: shader protected from unloading; flags="+shader.hideFlags);
        }
        catch(Exception ex){_replacementFailed=true;UuvrTrace.Log("MD-DIAG-37: FULL EXCEPTION: "+ex.ToString());}
        finally {if(marked&&pending!=null)try{File.Delete(pending);}catch(Exception ex){UuvrTrace.Log("MD-DIAG-35: validation marker cleanup failed: "+ex.Message);}}
    }
    private static int _cameraCalls, _uberCalls, _replacementCalls;
    private static readonly Dictionary<string,string> Last = new();
    private static object? Read(object o,string name)
    {
        var t=o.GetType();
        var p=t.GetProperty(name,Instance);
        if(p!=null) return p.GetValue(o);
        var f=t.GetField(name,Instance);
        if(f!=null) return f.GetValue(o);
        return "<unavailable>";
    }
    private static void LogChanged(string key,string value)
    {
        if(Last.TryGetValue(key,out var old)&&old==value) return;
        Last[key]=value;
        UuvrTrace.Log("MD-DIAG-35: "+key+" "+value);
    }
    private static bool Relevant(Camera? c)
    {
        if(UuvrCore.Instance?.IsVrEnabled!=true||!MasterDuelUiTest.IsActive||c==null) return false;
        var target=c.targetTexture;
        return target!=null&&(target.name=="MD VR EffectCamera2D texture"||target.name=="MD VR OverUICamera2D texture");
    }
    internal static void Install()
    {
        if(_attempted) return;
        _attempted=true;
        LoadReplacement();
        _harmony=new Harmony("little-starlight.masterduel.alphafix35");
        var t=UuvrTypeFinder.FindType("UnityEngine.Rendering.Universal.UniversalRenderPipeline");
        var graph=UuvrTypeFinder.FindType("UnityEngine.Rendering.Universal.PostProcessPassRenderGraph");
        TryPatch(t,"InitializeAdditionalCameraData",new[]{"UnityEngine.Camera","UnityEngine.Rendering.Universal.UniversalAdditionalCameraData","System.Boolean","System.Boolean","UnityEngine.Rendering.Universal.UniversalCameraData"},nameof(AfterCameraData));
        TryPatch(graph?.GetNestedType("__c",BindingFlags.Public|BindingFlags.NonPublic),"_RenderUberPost_b__104_0",new[]{"UnityEngine.Rendering.Universal.PostProcessPassRenderGraph+UberPostPassData","UnityEngine.Rendering.RenderGraphModule.RasterGraphContext"},nameof(AfterUber),nameof(BeforeUber));
    }

    internal static void Stop()
    {
        try { _harmony?.UnpatchSelf(); }
        finally
        {
            _harmony = null;
            try
            {
                foreach (var material in ReplacementMaterials.Values)
                    if (material != null) UnityEngine.Object.Destroy(material);
                if (_replacement != null) _replacement.hideFlags = _originalShaderFlags;
                if (_bundle is UnityEngine.Object bundle && bundle != null)
                {
                    var unload = _bundle.GetType().GetMethod("Unload", Instance, null, new[] { typeof(bool) }, null)
                        ?? throw new MissingMethodException("AssetBundle.Unload(bool)");
                    // Recorded render work may still reference a shader from the last frame.
                    unload.Invoke(_bundle, new object[] { false });
                }
            }
            finally
            {
                ReplacementMaterials.Clear();
                Applied.Clear();
                Last.Clear();
                _bundle = null;
                _replacement = null;
                _attempted = _replacementFailed = false;
                _cameraCalls = _uberCalls = _replacementCalls = 0;
            }
        }
    }
    private static void TryPatch(Type? type,string name,string[] signature,string postfix,string? prefix=null)
    {
        try
        {
            if(type==null) throw new Exception("declaring type unavailable");
            MethodInfo? found=null;
            foreach(var m in type.GetMethods(All))
            {
                if(m.Name!=name||m.ReturnType!=typeof(void)) continue;
                var p=m.GetParameters(); if(p.Length!=signature.Length) continue;
                bool match=true;
                for(int i=0;i<p.Length;i++) if(p[i].ParameterType.FullName!=signature[i]) { match=false; break; }
                if(!match) continue;
                if(found!=null) throw new Exception("ambiguous signature");
                found=m;
            }
            if(found==null) throw new Exception("exact dumped signature unavailable");
            var patch=typeof(MasterDuelAlphaProbe).GetMethod(postfix,BindingFlags.Static|BindingFlags.NonPublic)!;
            var before=prefix==null?null:new HarmonyMethod(typeof(MasterDuelAlphaProbe).GetMethod(prefix,BindingFlags.Static|BindingFlags.NonPublic)!);
            var finalizer = prefix == null ? null : new HarmonyMethod(typeof(MasterDuelAlphaProbe).GetMethod(
                nameof(UberFailed), BindingFlags.Static | BindingFlags.NonPublic)!);
            _harmony!.Patch(found,prefix:before,postfix:new HarmonyMethod(patch), finalizer:finalizer);
            UuvrTrace.Log("MD-DIAG-35: probe installed: "+found);
        }
        catch(Exception ex) { UuvrTrace.Log("MD-DIAG-35: probe unavailable for "+name+": "+UuvrReflection.Describe(ex)); }
    }
    private static void AfterCameraData(Camera __0,object __4)
    {
        try
        {
            if(!Relevant(__0)) return;
            _cameraCalls++;
            var desc=Read(__4,"cameraTargetDescriptor");
            var fmt=desc==null?null:Read(desc,"graphicsFormat");
            var target=__0.targetTexture;
            LogChanged("camera "+__0.name,$"post={Read(__4,"postProcessEnabled")}; effectiveAlpha={Read(__4,"isAlphaOutputEnabled")}; descriptorFormat={fmt}; targetFormat={(target==null?null:Read(target,"graphicsFormat"))}; hdr={Read(__4,"isHdrEnabled")}; hdrOutput={Read(__4,"isHDROutputActive")}; scale={Read(__4,"renderScale")}");
        }
        catch(Exception ex) { LogChanged("camera probe error",UuvrReflection.Describe(ex)); }
    }
    private static void BeforeUber(object __0,out Material? __state)
    {
        __state=null;

        try
        {
            var cameraData=Read(__0,"cameraData");if(cameraData==null)return;
            var c=Read(cameraData,"camera") as Camera;
            if(!Relevant(c))return; if(_replacementFailed){LogChanged("MD-DIAG-38 state "+c!.name,"SKIPPED: replacement disabled");return;} if(_replacement==null){LogChanged("MD-DIAG-38 state "+c!.name,"SKIPPED: shader unavailable; managedNull="+object.ReferenceEquals(_replacement,null));return;} if(Read(__0,"enableAlphaOutput") is not true){LogChanged("MD-DIAG-38 state "+c!.name,"SKIPPED: alpha output disabled");return;}
            var original=Read(__0,"material") as Material;
            if(original==null||original.shader==null||original.shader.name!="Hidden/Universal Render Pipeline/UberPost"){LogChanged("MD-DIAG-38 state "+c!.name,"SKIPPED: original shader="+original?.shader?.name);return;}
            int id=c!.GetInstanceID();
            if(!ReplacementMaterials.TryGetValue(id,out var m)||m==null)
            {
                m=new Material(_replacement);m.name="MDVR private UberPost alpha "+c.name;
                m.hideFlags |= HideFlags.DontUnloadUnusedAsset; ReplacementMaterials[id]=m; UuvrTrace.Log("MD-DIAG-38: private material protected for "+c.name);
            }
            // Unity copies both serialized and runtime properties without changing
            // the destination shader. Keep the original per-camera parameters.
            m.CopyPropertiesFromMaterial(original);
            m.shaderKeywords=original.shaderKeywords;
            var expected=new HashSet<string>();foreach(var k in original.shaderKeywords)if(!string.IsNullOrEmpty(k))expected.Add(k);
            var actual=new HashSet<string>();foreach(var k in m.shaderKeywords)if(!string.IsNullOrEmpty(k))actual.Add(k);
            if(!actual.SetEquals(expected))throw new Exception("replacement keyword mismatch: expected="+string.Join(",",expected)+"; actual="+string.Join(",",actual));
            if(m.shader!=_replacement)throw new Exception("material shader changed during property copy");
            var property=__0.GetType().GetProperty("material",Instance)??throw new MissingMemberException("UberPostPassData.material");
            __state=original;
            property.SetValue(__0,m); _replacementCalls++; LogChanged("MD-DIAG-38 state "+c.name,"REPLACEMENT ACTIVE");
            if(Applied.Add(id))UuvrTrace.Log("MD-DIAG-35: REPLACEMENT ACTIVE for "+c.name+"; original URP graph/post-processing preserved");
        }
        catch(Exception ex)
        {
            _replacementFailed=true;
            if (RestoreUberMaterial(__0, __state)) __state = null;
            UuvrTrace.Log("MD-DIAG-35: replacement prefix failed: "+UuvrReflection.Describe(ex));
        }
    }
    private static void AfterUber(object __0,Material? __state)
    {
        try
        {
            var cameraData=Read(__0,"cameraData"); if(cameraData==null) return;
            var c=Read(cameraData,"camera") as Camera;
            if(!Relevant(c)) return;
            _uberCalls++;
            var material=Read(__0,"material") as Material;
            var method=material?.GetType().GetMethod("IsKeywordEnabled",Instance,null,new[]{typeof(string)},null);
            object? keyword=method?.Invoke(material,new object[]{"_ENABLE_ALPHA_OUTPUT"});
            LogChanged("uber "+c!.name,$"cameraAlpha={Read(cameraData,"isAlphaOutputEnabled")}; passAlpha={Read(__0,"enableAlphaOutput")}; material={material?.name}; shader={material?.shader?.name}; keyword={keyword}; backbuffer={Read(__0,"isBackbuffer")}; replaced={__state!=null}");
        }
        catch(Exception ex) { LogChanged("uber probe error",UuvrReflection.Describe(ex)); }
        finally
        {
            // Restore the pass-data reference only; the recorded draw still owns
            // the private material, so the original shared material is untouched.
            RestoreUberMaterial(__0, __state);
        }
    }

    private static void UberFailed(object __0, Material? __state, Exception? __exception)
    {
        if (__exception != null) RestoreUberMaterial(__0, __state);
    }

    private static bool RestoreUberMaterial(object pass, Material? original)
    {
        if (original == null) return true;
        try
        {
            var property = pass.GetType().GetProperty("material", Instance)
                ?? throw new MissingMemberException("UberPostPassData.material");
            property.SetValue(pass, original);
            return true;
        }
        catch (Exception exception)
        {
            _replacementFailed = true;
            UuvrTrace.LogWarning($"MD-DIAG-35: pass material restore failed: {UuvrReflection.Describe(exception)}");
            return false;
        }
    }
    internal static void Report()
    {
        UuvrTrace.Log($"MD-DIAG-35: F9 probe callbacks camera={_cameraCalls}; uber={_uberCalls}");
        UuvrTrace.Log($"MD-DIAG-38: F9 replacementCalls={_replacementCalls}; uberCalls={_uberCalls}; shaderAlive={_replacement!=null}; replacementFailed={_replacementFailed}"); foreach(var p in Last) UuvrTrace.Log("MD-DIAG-35: F9 "+p.Key+" "+p.Value);
    }
}
