using System;
using System.IO;
using UnityEngine;
#if CPP
using System.IO.Compression;
#endif

namespace Uuvr;

// Read back the already-rendered offscreen targets; no camera.Render or shader changes.
internal static class MasterDuelTextureDump
{
    public static void Save(RenderTexture target, string stem)
    {
#if CPP
        Texture2D? copy=null;
        RenderTexture? previous=null;
        bool restore=false;
        try
        {
            int w=target.width,h=target.height;
            if(w<=0||h<=0||w>4096||h>4096) throw new Exception("unexpected dimensions");
            previous=RenderTexture.active; restore=true;
            copy=new Texture2D(w,h,TextureFormat.RGBA32,false);
            RenderTexture.active=target;
            copy.ReadPixels(new Rect(0,0,w,h),0,0,false);
            RenderTexture.active=previous; restore=false;
            var pixels=copy.GetPixels32();
            if(pixels==null||pixels.Length!=w*h) throw new Exception("pixel count mismatch");
            var rgb=new byte[checked((w*3+1)*h)];
            var alpha=new byte[checked((w+1)*h)];
            int zero=0,opaque=0,partial=0,visible=0;
            for(int y=0;y<h;y++)
            {
                int r=y*(w*3+1)+1,a=y*(w+1)+1;
                int src=(h-1-y)*w;
                for(int x=0;x<w;x++)
                {
                    var c=pixels[src+x];
                    rgb[r++]=c.r;rgb[r++]=c.g;rgb[r++]=c.b;alpha[a++]=c.a;
                    if(c.a==0)zero++;else if(c.a==255)opaque++;else partial++;
                    if(c.r!=0||c.g!=0||c.b!=0)visible++;
                }
            }
            // RGB deliberately ignores alpha; separate grayscale image records actual alpha.
            WritePng(stem+"-rgb.png",w,h,2,rgb);
            WritePng(stem+"-alpha.png",w,h,0,alpha);
            UuvrTrace.Log($"MD-DIAG-21: raw target '{target.name}' {w}x{h}; alpha0={zero}; alpha255={opaque}; alphaPartial={partial}; nonblackRGB={visible}; files={stem}-rgb.png / -alpha.png");
        }
        catch(Exception ex){UuvrTrace.LogWarning("MD-DIAG-21: target capture failed: "+UuvrReflection.Describe(ex));}
        finally
        {
            if(restore) try{RenderTexture.active=previous;}catch(Exception ex){UuvrTrace.LogWarning("MD-DIAG-21: active RT restore failed: "+ex);}
            if(copy!=null)UnityEngine.Object.Destroy(copy);
        }
#endif
    }
#if CPP
    private static void Be(Stream s,uint n)
    {s.WriteByte((byte)(n>>24));s.WriteByte((byte)(n>>16));s.WriteByte((byte)(n>>8));s.WriteByte((byte)n);}
    private static readonly uint[] CrcTable=MakeTable();
    private static uint[] MakeTable()
    {
        var t=new uint[256];
        for(int i=0;i<t.Length;i++){uint c=(uint)i;for(int j=0;j<8;j++)c=(c&1)!=0?0xedb88320u^(c>>1):c>>1;t[i]=c;}return t;
    }
    private static void Chunk(Stream s,string type,byte[] data)
    {
        var tag=System.Text.Encoding.ASCII.GetBytes(type);Be(s,(uint)data.Length);s.Write(tag,0,tag.Length);s.Write(data,0,data.Length);
        uint c=0xffffffffu;foreach(byte b in tag)c=CrcTable[(int)((c^b)&255)]^(c>>8);foreach(byte b in data)c=CrcTable[(int)((c^b)&255)]^(c>>8);Be(s,c^0xffffffffu);
    }
    private static void WritePng(string path,int w,int h,byte type,byte[] data)
    {
        using var s=File.Create(path);var sig=new byte[]{137,80,78,71,13,10,26,10};s.Write(sig,0,sig.Length);
        using var header=new MemoryStream();Be(header,(uint)w);Be(header,(uint)h);header.WriteByte(8);header.WriteByte(type);header.WriteByte(0);header.WriteByte(0);header.WriteByte(0);
        Chunk(s,"IHDR",header.ToArray());using var compressed=new MemoryStream();
        using(var z=new ZLibStream(compressed,CompressionLevel.Fastest,true))z.Write(data,0,data.Length);
        Chunk(s,"IDAT",compressed.ToArray());Chunk(s,"IEND",Array.Empty<byte>());
    }
#endif
}
