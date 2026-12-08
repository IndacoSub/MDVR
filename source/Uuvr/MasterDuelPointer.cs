using System;
using UnityEngine;
using UnityEngine.UI;

namespace Uuvr;

// Draw the cursor and feedback as normal uGUI geometry in the SAME root Canvas
// as the selected item. Do not mix a MeshRenderer's stereo projection with uGUI.
internal static class MasterDuelPointer
{
    private static Image? _horizontal, _vertical;
    private static GameObject? _beam,_tip;
    private static Material? _laserMaterial;
#if CPP
    private static Type? _colliderType;
#endif
    private static float _nextLaserAttempt,_laserReport;
    private static readonly Image?[] Frame=new Image?[4];
    private static float _nextError, _nextReport;
    private static bool _reported;
    private static readonly Color HoverColor=new Color(.1f,.85f,1f,1f);
    private static readonly Color PressColor=new Color(.1f,1f,.15f,1f);

    public static RectTransform? AsRect(Transform transform)
    {
#if CPP
        return transform == null ? null : transform.TryCast<RectTransform>();
#else
        return transform as RectTransform;
#endif
    }
    public static bool WorldPoint(Canvas canvas, float u, float v, out Vector3 world)
    {
        world=default;
        if(canvas==null || !canvas.enabled || !canvas.gameObject.activeInHierarchy) return false;
        var r=AsRect(canvas.transform);
        if(r==null) return false;
        var rect=r.rect;
        if(!(rect.width>0 && rect.height>0)) return false;
        world=r.TransformPoint(new Vector3(rect.xMin+rect.width*u,rect.yMin+rect.height*(1f-v),0));
        return float.IsFinite(world.x)&&float.IsFinite(world.y)&&float.IsFinite(world.z);
    }
    private static Image Make(string name, RectTransform parent)
    {
        var go=new GameObject(name);
        try
        {
            go.SetActive(false);
            go.layer=parent.gameObject.layer;
#if CPP
            // Use non-generic AddComponent to avoid the generated generic wrappers.
            var c=go.AddComponent(Il2CppInterop.Runtime.Il2CppType.Of<Image>());
            var image=c==null?null:c.TryCast<Image>();
#else
            var image=go.AddComponent<Image>();
#endif
            if(image==null || AsRect(go.transform)==null) throw new Exception("Image did not create a RectTransform");
            image.raycastTarget=false;
            image.maskable=false;
            var rect=image.rectTransform;
            rect.SetParent(parent,false);
            rect.localRotation=Quaternion.identity;
            rect.localScale=Vector3.one;
            rect.pivot=new Vector2(.5f,.5f);
            rect.SetAsLastSibling();
            return image;
        }
        catch { UnityEngine.Object.Destroy(go); throw; }
    }
    private static void Draw(ref Image? image,string name,RectTransform root,Vector2 anchor,Vector2 size,Color color)
    {
        if(image==null) image=Make(name,root);
        var r=image.rectTransform;
        if(r.parent!=root) { r.SetParent(root,false); r.localRotation=Quaternion.identity; r.localScale=Vector3.one; }
        image.gameObject.layer=root.gameObject.layer;
        r.anchorMin=anchor; r.anchorMax=anchor;
        r.anchoredPosition3D=Vector3.zero; r.sizeDelta=size;
        image.color=color;
        if(!image.gameObject.activeSelf) image.gameObject.SetActive(true);
    }
    private static void HideImage(Image? img)
    {
        if(img!=null && img.gameObject.activeSelf) img.gameObject.SetActive(false);
    }
    private static void HideFrame()
    {
        for(int i=0;i<Frame.Length;i++) HideImage(Frame[i]);
    }
    private static bool DrawFrame(RectTransform root,RectTransform target,Color color)
    {
        // Compute live bounds in root-local space, not screen pixels or selector camera space.
        var b=root.rect; var r=target.rect;
        var a=root.InverseTransformPoint(target.TransformPoint(new Vector3(r.xMin,r.yMin,0)));
        var c=root.InverseTransformPoint(target.TransformPoint(new Vector3(r.xMax,r.yMax,0)));
        var d=root.InverseTransformPoint(target.TransformPoint(new Vector3(r.xMin,r.yMax,0)));
        var e=root.InverseTransformPoint(target.TransformPoint(new Vector3(r.xMax,r.yMin,0)));
        float left=Mathf.Min(Mathf.Min(a.x,c.x),Mathf.Min(d.x,e.x));
        float right=Mathf.Max(Mathf.Max(a.x,c.x),Mathf.Max(d.x,e.x));
        float bottom=Mathf.Min(Mathf.Min(a.y,c.y),Mathf.Min(d.y,e.y));
        float top=Mathf.Max(Mathf.Max(a.y,c.y),Mathf.Max(d.y,e.y));
        if(!(b.width>0 && b.height>0 && right>left && top>bottom)) return false;
        float thickness=Mathf.Max(1f,b.height*.003f);
        Vector2 Anchor(float x,float y)=>new Vector2((x-b.xMin)/b.width,(y-b.yMin)/b.height);
        Draw(ref Frame[0],"MD VR hover top",root,Anchor((left+right)/2,top),new Vector2(right-left+thickness,thickness),color);
        Draw(ref Frame[1],"MD VR hover bottom",root,Anchor((left+right)/2,bottom),new Vector2(right-left+thickness,thickness),color);
        Draw(ref Frame[2],"MD VR hover left",root,Anchor(left,(bottom+top)/2),new Vector2(thickness,top-bottom),color);
        Draw(ref Frame[3],"MD VR hover right",root,Anchor(right,(bottom+top)/2),new Vector2(thickness,top-bottom),color);
        return true;
    }
    public static void Show(float u,float v,bool hit,bool pressed)
    {
        try
        {
            var canvas=MasterDuelUiTest.GetMenuCanvas("OverlayCanvas");
            if(canvas==null||!canvas.enabled||!canvas.gameObject.activeInHierarchy) canvas=MasterDuelUiTest.GetMenuCanvas("ContentCanvas");
            RectTransform? target=null;
            if(hit && MasterDuelUiInput.TryGetHover(out var hoveredCanvas,out var hoveredRect)) { canvas=hoveredCanvas; target=hoveredRect; }
            if(canvas==null || !canvas.enabled || !canvas.gameObject.activeInHierarchy) { Hide(); return; }
            var root=AsRect(canvas.transform);
            if(root==null || !WorldPoint(canvas,u,v,out var world)) { Hide(); return; }
            var b=root.rect;
            var color=pressed?PressColor:hit?HoverColor:Color.white;
            if(target==null || !DrawFrame(root,target,color)) HideFrame();
            var top=MasterDuelUiTest.GetMenuCanvas("OverlayCanvas");
            if(top!=null&&top.enabled&&top.gameObject.activeInHierarchy&&AsRect(top.transform) is RectTransform topRoot)
            { canvas=top; root=topRoot; b=root.rect; WorldPoint(canvas,u,v,out world); }
            var anchor=new Vector2(u,1f-v);
            float size=Mathf.Max(5f,b.height*.014f), thickness=Mathf.Max(1f,b.height*.0025f);
            Draw(ref _horizontal,"MD VR crosshair H",root,anchor,new Vector2(size,thickness),color);
            Draw(ref _vertical,"MD VR crosshair V",root,anchor,new Vector2(thickness,size),color);
            // Make the crosshair the topmost sibling without modifying any game object.
            _horizontal!.rectTransform.SetAsLastSibling(); _vertical!.rectTransform.SetAsLastSibling();
            if(!_reported || Time.unscaledTime>=_nextReport)
            {
                _reported=true; _nextReport=Time.unscaledTime+5f;
                var actual=root.InverseTransformPoint(_horizontal.rectTransform.position);
                var expected=root.InverseTransformPoint(world);
                UuvrTrace.Log($"MD-DIAG-17: uGUI crosshair canvas={canvas.name}; uv={u:F3},{v:F3}; local={actual}; expected={expected}; delta={(actual-expected).magnitude:F4}; hoverFrame={target!=null}");
            }
        }
        catch(Exception ex)
        {
            Hide();
            if(Time.unscaledTime>=_nextError) { _nextError=Time.unscaledTime+2f; UuvrTrace.Log("MD-DIAG-17: uGUI pointer error: "+UuvrReflection.Describe(ex)); }
        }
    }
    private static GameObject MakeLaser(PrimitiveType primitive,string name)
    {
        var go = GameObject.CreatePrimitive(primitive);
        try
        {
            go.SetActive(false);
            go.name = name;
            go.layer = 0;
#if CPP
            // String-taking component wrappers can fail on the MD50 IL2CPP runtime.
            _colliderType ??= Type.GetType("UnityEngine.Collider, UnityEngine.PhysicsModule")
                ?? throw new InvalidOperationException("Laser collider type unavailable.");
            var collider = go.GetComponent(Il2CppInterop.Runtime.Il2CppType.From(_colliderType));
            var renderer = go.GetComponent(Il2CppInterop.Runtime.Il2CppType.Of<MeshRenderer>())?.TryCast<Renderer>();
#else
            var collider = go.GetComponent("Collider");
            var renderer = go.GetComponent<MeshRenderer>();
#endif
            if (collider != null) UnityEngine.Object.Destroy(collider);
            if (renderer == null) throw new InvalidOperationException("Laser renderer unavailable.");
            if (_laserMaterial == null)
            {
                var template = Canvas.GetDefaultCanvasMaterial();
                if (template == null) throw new InvalidOperationException("Laser material unavailable.");
                _laserMaterial = new Material(template);
                _laserMaterial.renderQueue = 4000;
            }
            renderer.sharedMaterial = _laserMaterial;
            return go;
        }
        catch
        {
            UnityEngine.Object.Destroy(go);
            throw;
        }
    }
    public static void ShowSpatial(Vector3 origin,Vector3 direction,bool inside,float u,float v,bool hit,bool pressed)
    {
        try
        {
            bool field=MasterDuelUiInput.HasWorldCandidates&&!MasterDuelUiInput.ModalOverlay&&!MasterDuelUiInput.SpatialUiHit;
            if(field||MasterDuelUiInput.SpatialWorldHit) { HideImage(_horizontal); HideImage(_vertical); HideFrame(); }
            else if(inside) Show(u,v,hit,pressed);
            else { HideImage(_horizontal); HideImage(_vertical); HideFrame(); }
            if (Time.unscaledTime < _nextLaserAttempt) return;
            if(_beam==null) _beam=MakeLaser(PrimitiveType.Cube,"MD VR physical controller ray");
            if(_tip==null) _tip=MakeLaser(PrimitiveType.Sphere,"MD VR physical hit marker");
            float distance=MasterDuelUiInput.SpatialHitDistance;
            if(!float.IsFinite(distance)||distance<=0) distance=field?110f:inside?MasterDuelUiTest.PanelRayDistance:18f;
            if(!float.IsFinite(distance)||distance<.1f) { HideLaser(); return; }
            // Avoid an invisible/clamped UI crosshair as the world target indicator.
            // The marker is placed at the exact intersection used by WorldHit().
            _laserMaterial!.color=pressed?PressColor:hit?HoverColor:Color.white;
            var start=origin+direction*.2f; var end=origin+direction*distance;
            var segment=end-start;
            _beam.transform.position=(start+end)*.5f;
            _beam.transform.rotation=Quaternion.LookRotation(direction);
            _beam.transform.localScale=new Vector3(.065f,.065f,Mathf.Max(.02f,segment.magnitude));
            _beam.SetActive(true);
            bool world=MasterDuelUiInput.SpatialWorldHit;
            _tip.transform.position=end-direction*.035f;
            _tip.transform.localScale=Vector3.one*Mathf.Clamp(distance*.004f,.16f,.48f);
            _tip.SetActive(world);
            if(Time.unscaledTime>=_laserReport) { _laserReport=Time.unscaledTime+1f; UuvrTrace.Log($"MD-DIAG-27: laser origin={origin}; direction={direction}; endpoint={end}; distance={distance:F2}; worldHit={world}; panelInside={inside}"); }
        }
        catch (Exception exception)
        {
            _nextLaserAttempt = Time.unscaledTime + 2f;
            UuvrTrace.LogError("MD-DIAG-27: spatial marker error", exception);
            Hide();
        }
    }
    internal static void HideLaser()
    {
        if(_beam!=null) _beam.SetActive(false);
        if(_tip!=null) _tip.SetActive(false);
    }
    public static void Hide()
    {
        try { HideLaser(); HideImage(_horizontal); HideImage(_vertical); HideFrame(); } catch(Exception) { }
        _reported=false;
    }

    internal static void DestroyVisuals(VrCleanup cleanup)
    {
        Hide();
        cleanup.Run("horizontal pointer image", () => { if (_horizontal != null) UnityEngine.Object.Destroy(_horizontal.gameObject); });
        cleanup.Run("vertical pointer image", () => { if (_vertical != null) UnityEngine.Object.Destroy(_vertical.gameObject); });
        for (var index = 0; index < Frame.Length; index++)
        {
            var image = Frame[index];
            cleanup.Run("pointer frame image", () => { if (image != null) UnityEngine.Object.Destroy(image.gameObject); });
            Frame[index] = null;
        }
        cleanup.Run("laser beam", () => { if (_beam != null) UnityEngine.Object.Destroy(_beam); });
        cleanup.Run("laser hit marker", () => { if (_tip != null) UnityEngine.Object.Destroy(_tip); });
        cleanup.Run("laser material", () => { if (_laserMaterial != null) UnityEngine.Object.Destroy(_laserMaterial); });
        _horizontal = _vertical = null;
        _beam = _tip = null;
        _laserMaterial = null;
        _nextLaserAttempt = 0f;
    }
}
