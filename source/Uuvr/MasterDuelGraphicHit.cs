using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Uuvr;

// A second UI hit-test path when EventSystem.RaycastAll returns no hits.
// Only visible raycastable graphics on the two redirected canvases are considered.
internal static class MasterDuelGraphicHit
{
    private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    private sealed class Entry
    {
        public object Graphic = null!;
        public Canvas Canvas = null!;
        public RectTransform Rect = null!;
        public GameObject Object = null!;
        public int Depth;
    }
    private static readonly List<Entry> Entries = new();
    private static float _refreshAt, _reportAt;
    private static int _lastCount = -1;
    private static Type? _graphic, _registry;
    private static MethodInfo? _getGraphics, _filter;
    private static bool _reportedError;

    private static Type Find(string name) => Type.GetType(name + ", UnityEngine.UI") ?? UuvrTypeFinder.FindType(name)
        ?? throw new Exception("missing type " + name);
    private static object? Read(object o, string name) => o.GetType().GetProperty(name, Public)?.GetValue(o)
        ?? o.GetType().GetField(name, Public)?.GetValue(o);
    private static bool MenuCanvas(Canvas c, Camera camera)
    {
        if (c == null || !c.isActiveAndEnabled) return false;
        var root = c.rootCanvas;
        return root != null && root.worldCamera == camera && (root.name == "OverlayCanvas" || root.name == "ContentCanvas");
    }
    private static void Refresh(Camera camera)
    {
        if (Time.unscaledTime < _refreshAt) return;
        _refreshAt = Time.unscaledTime + .5f;
        Entries.Clear();
        _graphic ??= Find("UnityEngine.UI.Graphic");
        _registry ??= Find("UnityEngine.UI.GraphicRegistry");
        _getGraphics ??= _registry.GetMethods(Public).First(m => m.Name == "GetGraphicsForCanvas" && m.GetParameters().Length == 1);
        _filter ??= _graphic.GetMethod("Raycast", new[] { typeof(Vector2), typeof(Camera) });
        if (_filter == null) throw new Exception("Graphic.Raycast(Vector2, Camera) missing");
#if CPP
        var canvases = UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Canvas>());
#else
        var canvases = UnityEngine.Object.FindObjectsOfType<Canvas>();
#endif
        int canvasCount = 0, graphicCount = 0, errors = 0;
        foreach (var obj in canvases)
        {
#if CPP
            var canvas = obj?.TryCast<Canvas>();
#else
            var canvas = obj;
#endif
            if (canvas == null || !MenuCanvas(canvas, camera)) continue;
            canvasCount++;
            try
            {
                var list = _getGraphics.Invoke(null, new object[] { canvas });
                if (list == null) continue;
                var lt = list.GetType();
                int count = Convert.ToInt32(lt.GetProperty("Count", Public)!.GetValue(list));
                var index = lt.GetProperty("Item", Public);
                var getItem = lt.GetMethod("get_Item", new[] { typeof(int) });
                graphicCount += count;
                for (int i = 0; i < count; ++i)
                {
                    var g = index != null ? index.GetValue(list, new object[] { i }) : getItem!.Invoke(list, new object[] { i });
                    if (g == null || (g is UnityEngine.Object u && u == null)) continue;
                    if (!(Read(g, "raycastTarget") is bool target && target)) continue;
                    if (!(Read(g, "rectTransform") is RectTransform rect) || rect == null) continue;
                    if (!(Read(g, "gameObject") is GameObject go) || go == null) continue;
                    int depth = Convert.ToInt32(Read(g, "depth") ?? -1);
                    if (depth < 0) continue;
                    Entries.Add(new Entry { Graphic = g, Canvas = canvas, Rect = rect, Object = go, Depth = depth });
                }
            }
            catch (Exception ex)
            {
                errors++;
                if (!_reportedError) { _reportedError = true; UuvrTrace.Log("MD-DIAG-09: graphic enumeration: " + UuvrReflection.Describe(ex)); }
            }
        }
        // Overlay canvas is visually in front of ContentCanvas in the redirected menu.
        // Within each canvas use its sorting order and graphic draw depth.
        Entries.Sort((a,b) => {
            int c = (b.Canvas.rootCanvas.name == "OverlayCanvas").CompareTo(a.Canvas.rootCanvas.name == "OverlayCanvas");
            if (c != 0) return c;
            c = b.Canvas.sortingOrder.CompareTo(a.Canvas.sortingOrder);
            return c != 0 ? c : b.Depth.CompareTo(a.Depth);
        });
        if (_lastCount != Entries.Count)
        {
            _lastCount = Entries.Count;
            UuvrTrace.Log($"MD-DIAG-09: graphic registry canvases={canvasCount}; graphics={graphicCount}; candidates={Entries.Count}; errors={errors}");
        }
    }
    public static GameObject? FindHit(Camera camera, float u, float v, Vector2 pixel, out Vector3 world, out Canvas? canvas)
    {
        world = default; canvas = null;
        try
        {
            Refresh(camera);
            // Same viewport ray used to draw the pointer. Do not rely on desktop pixel dimensions
            // to intersect RectTransforms when XR is rendering to its own eye textures.
            float near = camera.nearClipPlane + .01f;
            var start = camera.ViewportToWorldPoint(new Vector3(u, 1f-v, near));
            var end = camera.ViewportToWorldPoint(new Vector3(u, 1f-v, near + 2f));
            int inside = 0, rejected = 0;
            foreach (var e in Entries)
            {
                if (e.Object == null || !e.Object.activeInHierarchy || e.Rect == null || !MenuCanvas(e.Canvas, camera)) continue;
                if (!(Read(e.Graphic, "isActiveAndEnabled") is bool active && active)) continue;
                if (!(Read(e.Graphic, "raycastTarget") is bool target && target)) continue;
                if (Read(e.Graphic, "canvasRenderer") is CanvasRenderer renderer && renderer != null && renderer.cull) continue;
                var a = e.Rect.InverseTransformPoint(start);
                var b = e.Rect.InverseTransformPoint(end);
                float dz = b.z - a.z;
                if (Mathf.Abs(dz) < .000001f) continue;
                float t = -a.z / dz;
                if (t < 0f) continue;
                var p = a + (b-a)*t;
                var r = e.Rect.rect;
                if (p.x < r.xMin || p.x > r.xMax || p.y < r.yMin || p.y > r.yMax) continue;
                inside++;
                // Preserve CanvasGroup, mask, and graphic alpha/raycast filters.
                if (!(_filter!.Invoke(e.Graphic, new object[] { pixel, camera }) is bool accepted && accepted)) { rejected++; continue; }
                world = e.Rect.TransformPoint(p);
                canvas = e.Canvas;
                return e.Object;
            }
            if (Time.unscaledTime >= _reportAt)
            {
                _reportAt = Time.unscaledTime + 1f;
                UuvrTrace.Log($"MD-DIAG-09: geometry miss; candidates={Entries.Count}; inside={inside}; rejectedByGraphicFilter={rejected}");
            }
        }
        catch (Exception ex)
        {
            if (!_reportedError) { _reportedError = true; UuvrTrace.Log("MD-DIAG-09: geometric raycast error: " + UuvrReflection.Describe(ex)); }
        }
        return null;
    }
    public static void Reset() { Entries.Clear(); _refreshAt=0; _reportAt=0; _lastCount=-1; _reportedError=false; }
}
