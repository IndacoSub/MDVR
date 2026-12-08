using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace Uuvr;

// One-shot validation of the replacement shader outside the URP render callback.
// Never changes the original material, scene, camera, or shader global keywords.
internal static class MasterDuelShaderProbe
{
    private const string Mark="MD-DIAG-35: GPU ";
    private const string Alpha="_ENABLE_ALPHA_OUTPUT";
    private static string _stage="idle";
    private static void Stage(string name) { _stage=name; UuvrTrace.Log(Mark+"stage="+name); }
    // No global keyword APIs: both the query and enumeration paths failed on
    // this IL2CPP build. The non-XR pass index comes from URP 6000.3 source;
    // the actual game's pass name and global state are not independently verified.
    private static int UberPass(Material m)
    {
        Stage("read private material pass count");
        int count=m.passCount;
        if(count<1)throw new Exception("UberPost has no supported passes");
        UuvrTrace.Log(Mark+"pass=0 (URP source order; runtime name unverified); passCount="+count);
        return 0;
    }
    private static void SetLocalKeywords(Material material, List<string> keys)
    {
        // Array setter uses the existing IL2CPP string-array path, rather than
        // per-keyword global APIs or LocalKeyword struct marshaling.
        Stage("allocate local keyword array");
        var values=new Il2CppStringArray(keys.Count);
        for(int i=0;i<keys.Count;i++)values[i]=keys[i];
        Stage("assign private material keyword array ["+string.Join(",",keys)+"]");
        material.shaderKeywords=values;
        Stage("read back private material keyword array");
        var actual=new HashSet<string>();
        foreach(var k in material.shaderKeywords)if(!string.IsNullOrEmpty(k))actual.Add(k);
        if(!actual.SetEquals(keys))throw new Exception("private material keyword mismatch: "+string.Join(",",actual));
    }
    private static void Tex(MaterialPropertyBlock p,string name,Texture tex)
    { Stage("bind texture "+name); p.SetTexture(name,tex); }
    private static void Vec(MaterialPropertyBlock p,string name,Vector4 value)
    { Stage("bind vector "+name); p.SetVector(name,value); }

    private static string Samples(Texture2D t)
    {
        var a=new List<string>();
        var pixels=t.GetPixels32();
        if(pixels==null||pixels.Length!=256)throw new Exception("unexpected test pixel count");
        for(int i=0;i<4;i++)
        {
            var c=pixels[4*32+i*8+4];
            a.Add($"{c.a}(rgb={c.r}/{c.g}/{c.b})");
        }
        return string.Join(", ",a);
    }
    private static void Read(RenderTexture target,Texture2D result)
    {
        RenderTexture.active=target;
        result.ReadPixels(new Rect(0,0,32,8),0,0,false);
    }
    private static void Draw(RenderTexture target,Material material,MaterialPropertyBlock props,int pass)
    {
        string label=_stage;
        Stage(label+" / CommandBuffer ctor");
        var cmd=new CommandBuffer();
        try
        {
            Stage(label+" / SetRenderTarget"); cmd.SetRenderTarget(new RenderTargetIdentifier(target));
            Stage(label+" / SetViewport"); cmd.SetViewport(new Rect(0,0,32,8));
            // Sentinel alpha=37; if the triangle was not drawn, the test cannot pass.
            Stage(label+" / ClearRenderTarget"); cmd.ClearRenderTarget(false,true,new Color(1,0,1,37f/255));
            Stage(label+" / DrawProcedural"); cmd.DrawProcedural(Matrix4x4.identity,material,pass,MeshTopology.Triangles,3,1,props);
            Stage(label+" / ExecuteCommandBuffer"); Graphics.ExecuteCommandBuffer(cmd);
        }
        finally {cmd.Release();}
    }
    internal static bool Validate(Shader shader)
    {
        Texture2D? input=null,result=null,lut=null;
        RenderTexture? target=null,previous=null;
        Material? material=null;
        bool restore=false;
        try
        {
            previous=RenderTexture.active;restore=true;
            UuvrTrace.Log(Mark+"validating replacement shader="+shader.name);
            UuvrTrace.Log(Mark+"global keyword queries deliberately omitted; global state unverified");
            Stage("allocate input");
            input=new Texture2D(32,8,TextureFormat.RGBA32,false,true);
            input.filterMode=FilterMode.Point;input.wrapMode=TextureWrapMode.Clamp;
            Stage("write test pixels (SetPixel)");
            int[] alpha={0,64,128,255};
            for(int y=0;y<8;y++)for(int x=0;x<32;x++)
            {int i=x/8;float g=(i+1)*.15f;input.SetPixel(x,y,new Color(g,g,g,alpha[i]/255f));}
            Stage("upload input"); input.Apply(false,false);
            Stage("allocate readback and target");
            result=new Texture2D(32,8,TextureFormat.RGBA32,false,true);
            target=new RenderTexture(32,8,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            target.name="MD VR independent UberPost test";target.antiAliasing=1;target.useMipMap=false;
            if(!target.Create())throw new Exception("test RT creation failed");
            Stage("source pixel readback");
            UuvrTrace.Log(Mark+"expected source 0,64,128,255; actual="+Samples(input));
            var source=input.GetPixels32();
            for(int i=0;i<4;i++) if(Math.Abs((int)source[4*32+i*8+4].a-alpha[i])>1)
                throw new Exception("test input alpha differs from reference");
            Stage("control blit"); Graphics.Blit(input,target);
            Stage("control readback"); Read(target,result);
            UuvrTrace.Log(Mark+"control copy alpha="+Samples(result));
            var control=result.GetPixels32();
            for(int i=0;i<4;i++) if(Math.Abs((int)control[4*32+i*8+4].a-alpha[i])>1)
                throw new Exception("control copy did not preserve source alpha; shader test invalid");
            Stage("create and upload LUT");
            // A tiny identity LUT prevents the normally mandatory grading lookup from being unbound.
            lut=new Texture2D(4,2,TextureFormat.RGBA32,false,true);
            lut.filterMode=FilterMode.Bilinear;lut.wrapMode=TextureWrapMode.Clamp;
            for(int b=0;b<2;b++)for(int g=0;g<2;g++)for(int r=0;r<2;r++)lut.SetPixel(b*2+r,g,new Color(r,g,b,1));
            lut.Apply(false,false);
            Stage("create private material"); material=new Material(shader);
            Stage("resolve non-XR shader pass"); int pass=UberPass(material);

            Stage("create property block"); var props=new MaterialPropertyBlock();
            Tex(props,"_BlitTexture",input);Vec(props,"_BlitScaleBias",new Vector4(1,1,0,0));
            Vec(props,"_BlitTexture_TexelSize",new Vector4(1f/32,1f/8,32,8));
            Tex(props,"_InternalLut",lut);Vec(props,"_Lut_Params",new Vector4(.25f,.5f,1,1));
            // Neutral values for optional effects. Only alpha is under test.
            Tex(props,"_UserLut",lut);Vec(props,"_UserLut_Params",Vector4.zero);
            Tex(props,"_Bloom_Texture",Texture2D.blackTexture);Vec(props,"_Bloom_Params",Vector4.zero);
            Vec(props,"_Distortion_Params1",new Vector4(0,0,1,1));Vec(props,"_Distortion_Params2",new Vector4(0,0,1,0));
            Vec(props,"_Vignette_Params1",new Vector4(0,0,0,1));Vec(props,"_Vignette_Params2",new Vector4(.5f,.5f,0,1));
            Vec(props,"_Chroma_Params",Vector4.zero);Vec(props,"_Grain_Params",Vector4.zero);Vec(props,"_Dithering_Params",Vector4.zero);
            Vec(props,"_Bloom_Texture_TexelSize",new Vector4(1,1,1,1));
            // Match the exact observed game keyword set as well as no bloom.
            foreach(bool bloom in new[]{false,true})
            {
                var keys=new List<string>(); if(bloom)keys.Add("_BLOOM_LQ");keys.Add(Alpha);
                SetLocalKeywords(material,keys);
                Stage("replacement draw bloom="+bloom);
                Draw(target,material,props,pass);
                Stage("replacement readback bloom="+bloom);Read(target,result);
                var output=result.GetPixels32();
                UuvrTrace.Log(Mark+"replacement bloom="+bloom+"; samples="+Samples(result));
                for(int i=0;i<4;i++)
                {
                    var c=output[4*32+i*8+4];
                    if(Math.Abs((int)c.a-alpha[i])>1 || (c.r==255&&c.g==0&&c.b==255))
                        throw new Exception("replacement failed alpha/sentinel validation");
                }
            }
            UuvrTrace.Log(Mark+"REPLACEMENT ALPHA VERIFIED (0,64,128,255; with/without Bloom LQ)");
            return true;
        }
        catch(Exception ex){UuvrTrace.Log(Mark+"test failed at "+_stage+": "+UuvrReflection.Unwrap(ex).ToString().Replace("\r", " ").Replace("\n", " | "));return false;}
        finally
        {
            if(restore)try{RenderTexture.active=previous;}catch(Exception ex){UuvrTrace.Log(Mark+"RT restore failed: "+UuvrReflection.Describe(ex));}
            if(target!=null){target.Release();UnityEngine.Object.Destroy(target);}
            if(input!=null)UnityEngine.Object.Destroy(input);if(result!=null)UnityEngine.Object.Destroy(result);
            if(lut!=null)UnityEngine.Object.Destroy(lut);if(material!=null)UnityEngine.Object.Destroy(material);
        }
    }
}
