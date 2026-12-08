using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace Uuvr;

// Enumerate registered game-native selection items from active selectors. Geometry and marker
// share the root Canvas coordinate space. The focused Deck view can use the native
// selector's hit test to resolve overlapping registered buttons.
internal static class MasterDuelUiInput
{
    private const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    private static Type? _selectorType, _buttonType, _itemType, _managerType;
    private static Type? _roomViewType;
    private static Type[] _deckViewTypes = Array.Empty<Type>(), _deckBlockerTypes = Array.Empty<Type>();
    private static MethodInfo? _getContentManager, _getNativeHit;
    private static Behaviour? _deckView;
    private static Transform? _deckRoot;
    private static string _contentViewName = "none";
    private static MethodInfo? _changeDevice, _getDevice, _getDeviceLock, _getPointingEnabled;
    private static bool _modeAttempted, _ownsPointingMode;
    private static object? _oldDevice, _managerInstance;
    private static string _inventorySignature="";
    private static MethodInfo? _blocked,_screenActive;
    private static bool _resolved,_pressed,_accepted;
    private static object? _hover,_press;
    private static float _refreshAt,_reportAt,_errorAt;
    private static string _last="";
    private static bool _worldHit, _uiHit, _scrollHeld, _modalOverlay;
    private static float _hitDistance, _scrollReport;
    private static ScrollRect? _dragScroll;
    private static bool _dragHorizontal;
    private static Scrollbar? _dragLooseBar;
    private static readonly List<(Scrollbar Bar, object Selector, Canvas Canvas, RectTransform? Area)> LooseBars=new();
    private static string _scrollInventory="";
    private static ScrollRect? _descriptionDrag;
    private static bool _descriptionHeld;
    private static Canvas? _scrollHoverCanvas;
    private static RectTransform? _scrollHoverRect;
    private static string _descriptionState="";
    private static float _descriptionReport;
    private static readonly List<(ScrollRect Scroll, object Selector, Canvas Canvas)> Scrolls=new();
    internal static bool SpatialWorldHit=>_worldHit;
    internal static bool SpatialUiHit=>_uiHit;
    internal static float SpatialHitDistance=>_hitDistance;
    internal static bool ModalOverlay=>_modalOverlay;
    internal static bool HasWorldCandidates=>Candidates.Any(c=>c.World);
    private sealed class Candidate
    {
        public object Item=null!;
        public RectTransform? Rect;
        public RectTransform? Clip;
        public Canvas? Canvas;
        public bool World;
        public bool DrawConfirm;
        public bool DeckButton;
        public object? Phase;
        public object Selector=null!;
    }
    private static readonly List<Candidate> Candidates=new();
    private static bool Alive(object? o)=>o!=null && (!(o is UnityEngine.Object u)||u!=null);
    private static bool Same(object? a,object? b)
    {
        if(!Alive(a)||!Alive(b)) return !Alive(a)&&!Alive(b);
        if(a is UnityEngine.Object x && b is UnityEngine.Object y) return x==y;
#if CPP
        if(a is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase p && b is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase q) return p.Pointer==q.Pointer;
#endif
        return ReferenceEquals(a,b);
    }
    private static object? Read(object o,string name)=>o.GetType().GetProperty(name,All)?.GetValue(o);
    private static object? Call(object o,string name)=>o.GetType().GetMethod(name,All,null,Type.EmptyTypes,null)?.Invoke(o,null);
    private static bool Flag(object o,string name)=>Read(o,name) is bool yes && yes;
    private static string Name(object? o)=>!Alive(o)?"none":o is UnityEngine.Object u?u.name:o!.GetType().Name;
    private static void Resolve()
    {
        if(_resolved) return;
        var manager=Type.GetType("YgomSystem.UI.SelectorManager, Assembly-CSharp")??UuvrTypeFinder.FindType("YgomSystem.UI.SelectorManager")??throw new Exception("SelectorManager not loaded");
        _managerType=manager;
        _itemType=manager.Assembly.GetType("YgomSystem.UI.SelectionItem",true)!;
        _getDevice=manager.GetMethod("get_currentInputDevice",All,null,Type.EmptyTypes,null);
        _getDeviceLock=manager.GetMethod("get_deviceLockCounter",All,null,Type.EmptyTypes,null);
        _getPointingEnabled=manager.GetMethod("get_usePointingDeviceInput",All,null,Type.EmptyTypes,null);
        if(_getDevice!=null) _changeDevice=manager.GetMethod("ChangeInputDevice",All,null,new[]{_getDevice.ReturnType},null);
        _selectorType=manager.Assembly.GetType("YgomSystem.UI.Selector",true)!;
        _buttonType=manager.Assembly.GetType("YgomSystem.UI.SelectionButton",true)!;
        _blocked=manager.GetMethod("IsMouseButtonInputBlocked",All,null,Type.EmptyTypes,null)??throw new Exception("mouse blocker missing");
        _screenActive=manager.GetMethod("IsScreenInputActive",All,null,Type.EmptyTypes,null)??throw new Exception("screen active missing");
        _getContentManager = manager.Assembly.GetType("YgomGame.Menu.ContentViewControllerManager")
            ?.GetMethod("GetManager", All, null, Type.EmptyTypes, null);
        _getNativeHit = manager.GetMethod("GetItem", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
            null, new[] { typeof(Vector2) }, null);
        _roomViewType = manager.Assembly.GetType("YgomGame.Room.RoomCreateViewController");
        _deckViewTypes = new[] { "YgomGame.DeckSelectViewController2", "YgomGame.DeckEditViewController2", "YgomGame.DeckBrowser.DeckBrowserViewController" }
            .Select(name => manager.Assembly.GetType(name)).OfType<Type>().ToArray();
        _deckBlockerTypes = new[] { "YgomSystem.UI.SelectionButtonFullScreen", "YgomSystem.UI.SelectionButtonUntouchable" }
            .Select(name => manager.Assembly.GetType(name)).OfType<Type>().ToArray();
        _resolved=true;
        UuvrTrace.Log("MD-DIAG-28: native selection discovery attached; 2D and validated/reconstructed 3D rectangles; no selector camera writes");
    }
    private static object? StaticCall(MethodInfo? m)=>m!=null&&m.IsStatic?m.Invoke(null,null):null;
    private static void TryPointingMode()
    {
        if(_modeAttempted) return;
        _modeAttempted=true;
        try
        {
            var current=StaticCall(_getDevice); var locked=StaticCall(_getDeviceLock); var enabled=StaticCall(_getPointingEnabled);
            UuvrTrace.Log($"MD-DIAG-28: input mode={current}; deviceLock={locked}; pointingEnabled={enabled}");
            if(current==null || current.ToString()!="GamePad" || locked is not int n || n!=0 || enabled is not bool on || !on || _changeDevice==null || _changeDevice.IsStatic) return;
#if CPP
            var managers=UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.From(_managerType!));
#else
            var managers=UnityEngine.Object.FindObjectsOfType(_managerType!);
#endif
            object? instance=null; int count=0;
            foreach(var raw in managers)
            {
                var m=UuvrReflection.CastToType(raw,_managerType!);
                if(m is Behaviour b && b!=null && b.isActiveAndEnabled) { instance=m; count++; }
            }
            if(count!=1) { UuvrTrace.Log($"MD-DIAG-28: pointing mode not changed; active managers={count}"); return; }
            _oldDevice=current; _managerInstance=instance;
            var pointingMode = Enum.Parse(current.GetType(), "PointingDevice");
            // The native setter can change the mode before its wrapper throws.
            _ownsPointingMode = true;
            _changeDevice.Invoke(instance,new[]{pointingMode});
            _refreshAt=0;
            var result = StaticCall(_getDevice);
            UuvrTrace.Log($"MD-DIAG-28: native ChangeInputDevice result={result}; changed={Equals(result, pointingMode)}");
        }
        catch(Exception ex) { UuvrTrace.Log("MD-DIAG-28: pointing mode error: "+UuvrReflection.Describe(ex)); }
    }
    private static bool RestoreMode()
    {
        try
        {
            if (!_ownsPointingMode) return true;
            var current = StaticCall(_getDevice) ?? throw new InvalidOperationException("Selector device is unavailable.");
            // If the game changed device again, leave its newer selection in place.
            if (current.ToString() != "PointingDevice") return true;
            if (!Alive(_managerInstance) || _oldDevice == null || _changeDevice == null)
                throw new InvalidOperationException("The original selector manager is unavailable.");
            if (StaticCall(_getDeviceLock) is not 0)
            {
                UuvrTrace.LogWarning("XR cleanup could not restore the selector mode while the game holds its input lock.");
                return false;
            }

            _changeDevice.Invoke(_managerInstance, new[] { _oldDevice });
            var restored = StaticCall(_getDevice);
            if (!Equals(restored, _oldDevice)) return false;
            UuvrTrace.Log("MD-DIAG-28: restored input mode=" + restored);
            return true;
        }
        catch (Exception exception)
        {
            UuvrTrace.LogError("XR cleanup failed restoring the selector mode", exception);
            return false;
        }
        finally { _ownsPointingMode=false; _modeAttempted=false; _managerInstance=null; _oldDevice=null; }
    }
    private static bool Allowed()=>_blocked!.Invoke(null,null) is bool blocked && !blocked && _screenActive!.Invoke(null,null) is bool active && active;
    private static bool Selectable(object? o, bool deckButton = false)
    {
        if(!Alive(o)||o is not Behaviour b||b==null||!b.isActiveAndEnabled||!b.gameObject.activeInHierarchy) return false;
        if(!Flag(o!,"isRegisted")||!Flag(o!,"isClusterActivated")||!Flag(o!,"isActivate")||!Flag(o!,"interactable")) return false;
        return Flag(o!,"selectable") || deckButton || IsPointerOnlyButton(b);
    }
    // Explicit, narrow exceptions to the navigation-selection filter. Never modify
    // selectable/interactable or invoke callbacks directly: native pointer handlers
    // retain the right to reject the event. Hidden shortcuts/blockers stay excluded.
    private static bool IsAutoShortcut(Component b)=>PathOf(b).EndsWith("DuelHUD(Clone)/Root/ActivateConfirmToggle/Shortcut",StringComparison.Ordinal);
    // Use the physical AUTO button rectangle, never the shortcut's own potentially broad rectangle.
    // The shortcut itself must independently pass the game's registration and interactability checks.
    private static RectTransform? AutoShortcutRect(Component item)
    {
        if(!IsAutoShortcut(item)||_buttonType==null)return null;
        var parent=item.transform.parent;
        if(parent==null)return null;
        var visual=parent.Find("Button");
        if(visual==null||!visual.gameObject.activeInHierarchy)return null;
#if CPP
        var raw=visual.gameObject.GetComponent(Il2CppInterop.Runtime.Il2CppType.From(_buttonType));
#else
        var raw=visual.gameObject.GetComponent(_buttonType);
#endif
        var native=UuvrReflection.CastToType(raw,_buttonType);
        if(native is not Behaviour b||b==null||!b.isActiveAndEnabled)return null;
        // If the actual button becomes available, use it, not two overlapping candidates.
        if(Flag(native,"interactable")&&Flag(native,"isRegisted")&&Flag(native,"isClusterActivated")&&Flag(native,"isActivate"))return null;
        var rect=MasterDuelPointer.AsRect(visual);
        return rect!=null&&rect.rect.width>0&&rect.rect.height>0?rect:null;
    }
    private static bool IsPointerOnlyButton(Behaviour b)
    {
        string path=PathOf(b);
        // Tutorial acknowledgement is a registered pointer-only SelectionItem.
        // Keep all registration, active selector, interactability and input-block checks.
        // The native handler decides whether the click is accepted.
        if(_itemType!=null && _itemType.IsInstanceOfType(b)
            && path.EndsWith("DuelClient/TutorialNavigatorCenter/CenterMessage",StringComparison.Ordinal)) return true;
        if(IsAutoShortcut(b))return _itemType!=null&&_itemType.IsInstanceOfType(b)&&AutoShortcutRect(b)!=null;
        if(_buttonType==null || !_buttonType.IsInstanceOfType(b)) return false;
        return path.EndsWith("MDMarkupAssetPagerUI(Clone)/PagingWindowRoot/HeaderFooter/Footer/FooterSafeArea/CloseButton",StringComparison.Ordinal)
            || path.EndsWith("SoloGateUI(Clone)/Root/RootView/UIGroup/Button/ButtonEnter",StringComparison.Ordinal)
            || (path.Contains("SoloGateUI(Clone)/Root/TitleSafeArea/HeaderButtonGroup/FilterAndSortArea/") && (b.name=="ClearButton"||b.name=="SortButton"||b.name=="FilterButton"))
            || path.EndsWith("HeaderUI(Clone)/Root/RootTop/SafeArea/BackButton",StringComparison.Ordinal)
            || path.EndsWith("DuelHUD(Clone)/Root/DuelMenuButton/Button",StringComparison.Ordinal)
            || path.EndsWith("DuelHUD(Clone)/Root/FieldInfoButton/Button",StringComparison.Ordinal)
            || path.EndsWith("DuelHUD(Clone)/Root/AttachedEffectButon",StringComparison.Ordinal)
            || path.EndsWith("DuelHUD(Clone)/Root/DuelLogButon",StringComparison.Ordinal)
            || path.EndsWith("DuelHUD(Clone)/Root/ActivateConfirmToggle/Button",StringComparison.Ordinal)
            || path.EndsWith("DuelHUD(Clone)/Root/Button/CancelButton",StringComparison.Ordinal)
            || path.EndsWith("RoomCreateUI(Clone)/FooterArea/BaseAll/BaseRight/Button/ButtonOK",StringComparison.Ordinal)
            || path.EndsWith("HeaderButtonArea/HeaderButtonGroup/ButtonPageDown",StringComparison.Ordinal)
            || path.EndsWith("HeaderButtonArea/HeaderButtonGroup/ButtonPageUp",StringComparison.Ordinal)
            || path.EndsWith("HeaderButtonArea/HeaderButtonGroup/ButtonPickupCard",StringComparison.Ordinal);
    }
    private static IEnumerable<object> Items(object? list)
    {
        if(!Alive(list)) yield break;
        var t=list!.GetType();
        var count=t.GetMethod("get_Count",All,null,Type.EmptyTypes,null)??throw new Exception("native list Count missing");
        var at=t.GetMethod("get_Item",All,null,new[]{typeof(int)},null)??throw new Exception("native list indexer missing");
        int n=Math.Min(2048,(int)count.Invoke(list,null)!);
        for(int i=0;i<n;i++) { var item=at.Invoke(list,new object[]{i}); if(Alive(item)) yield return item!; }
    }
    private static Canvas? RootCanvas(Component c)
    {
        for(var t=c.transform;t!=null;t=t.parent)
        {
#if CPP
            var raw = t.gameObject.GetComponent(Il2CppInterop.Runtime.Il2CppType.Of<Canvas>());
            var canvas = raw?.TryCast<Canvas>();
#else
            var canvas = t.gameObject.GetComponent<Canvas>();
#endif
            if(canvas!=null) return canvas.rootCanvas;
        }
        return null;
    }
    private static string PathOf(Component c)
    {
        var name=c.name; var t=c.transform.parent;
        for(int i=0;i<5 && t!=null;i++,t=t.parent) name=t.name+"/"+name;
        return name;
    }
    private static bool ActiveSelector(object? selector) => selector is Behaviour behaviour && behaviour != null &&
        behaviour.isActiveAndEnabled && Flag(selector, "isActivated");
    private static bool Eligible(Candidate c)=>Selectable(c.Item,c.DeckButton&&_deckView!=null&&_deckView.isActiveAndEnabled)&&ActiveSelector(c.Selector)&&(c.DrawConfirm||c.World||(c.Rect!=null&&c.Canvas!=null&&c.Canvas.enabled&&c.Canvas.gameObject.activeInHierarchy));
    private static bool IsDrawReceiver(object? item)=>Alive(item)&&item is Component c&&PathOf(c).EndsWith("DrawOperationSelector/ShortCutReceiver",StringComparison.Ordinal);
    // MD-DIAG-46: independent HUD controls and world hit targets do not make
    // a live draw shortcut ambiguous. Actual UI/world hits still take priority.
    private static bool DrawBackground46(Candidate c)
    {
        if(c.World) return true;
        if(c.Item is not Component b) return false;
        string p=PathOf(b);
        return p.EndsWith("DuelHUD(Clone)/Root/DuelMenuButton/Button",StringComparison.Ordinal)
            || p.EndsWith("DuelHUD(Clone)/Root/FieldInfoButton/Button",StringComparison.Ordinal)
            || p.EndsWith("DuelHUD(Clone)/Root/AttachedEffectButon",StringComparison.Ordinal)
            || p.EndsWith("DuelHUD(Clone)/Root/DuelLogButon",StringComparison.Ordinal)
            || p.EndsWith("DuelHUD(Clone)/Root/ActivateConfirmToggle/Button",StringComparison.Ordinal)
            || IsAutoShortcut(b);
    }
    private static bool DrawOnly(Candidate c)=>!_modalOverlay&&c.DrawConfirm&&Eligible(c)&&Candidates.Count(x=>x.DrawConfirm&&Eligible(x))==1&&!Candidates.Any(x=>!x.DrawConfirm&&Eligible(x)&&!DrawBackground46(x));
    private static object? DrawTarget()=>Candidates.FirstOrDefault(DrawOnly)?.Item;
    private static bool IsPhaseButton(Component c,object? selector,string origin)=>origin=="registry"&&Name(selector).StartsWith("PhaseButton_",StringComparison.Ordinal)&&c.name=="CommonPart"&&PathOf(c).Contains("/DuelField/");
    private static object? FindPhase(Component button)
    {
        var type=_managerType!.Assembly.GetType("YgomGame.Duel.PhaseSelect3D");
        if(type==null) return null;
#if CPP
        var all=UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.From(type));
#else
        var all=UnityEngine.Object.FindObjectsOfType(type);
#endif
        object? match=null;
        foreach(var raw in all)
        {
            var phase=UuvrReflection.CastToType(raw,type);
            if(phase is not Behaviour b||b==null||!b.isActiveAndEnabled||!Same(Call(phase!,"GetButton"),button)) continue;
            if(match!=null) return null;
            match=phase;
        }
        return match;
    }
    private static IEnumerable<Vector3[]> PhaseMeshes(object phase)
    {
        // Use the actual visible button surfaces, never the entire duel field or a guessed circle.
        foreach(var name in new[]{"m_RendererSurface0","m_RendererSurface1","m_RendererBase0","m_RendererBase1"})
        {
            if(Read(phase,name) is not MeshRenderer r||r==null||!r.enabled||!r.gameObject.activeInHierarchy) continue;
            var bounds=r.bounds;
            var lo=bounds.min; var hi=bounds.max;
            if(!Finite(lo)||!Finite(hi)) continue;
            var corners=new Vector3[8];
            for(int i=0;i<8;i++) corners[i]=new Vector3((i&1)==0?lo.x:hi.x,(i&2)==0?lo.y:hi.y,(i&4)==0?lo.z:hi.z);
            if(ValidCorners(corners)) yield return corners;
        }
    }
    private static IEnumerable<Vector3[]> Geometry(Candidate c)
    {
        if(Alive(c.Phase))
        {
            foreach(var points in PhaseMeshes(c.Phase!)) yield return points;
            yield break;
        }
        var original=WorldCorners(c.Item,out _);
        if(ValidCorners(original)) yield return original;
    }
    // Native world rectangles are used for hand cards, field anchors and phase controls.
    // Reconstruct from native rectangle settings only if the native corner cache is degenerate.
    private static bool WorldItem(Component c,object? selector,string origin)
    {
        if(origin!="registry" || _buttonType==null || !_buttonType.IsInstanceOfType(c)) return false;
        string name=Name(selector), path=PathOf(c);
        return path.Contains("/DuelField/") && (name=="NearHandCard"||name=="FarHandCard"||name=="DuelField"||name.StartsWith("PhaseButton_",StringComparison.Ordinal))
            && !c.name.Contains("ShortcutReceiver") && Flag(c,"useWorldRectSetting");
    }
    private static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
    // A native array with eight entries can still consist entirely of zeroes.
    // Validate its area, not merely its length. Never write game-owned geometry.
    private static bool ValidCorners(Vector3[] points)
    {
        if(points.Length<3||points.Any(p=>!Finite(p))) return false;
        var a=points[0];
        for(int i=1;i<points.Length-1;i++) for(int j=i+1;j<points.Length;j++)
            if(Vector3.Cross(points[i]-a,points[j]-a).sqrMagnitude>1e-8f) return true;
        return false;
    }
    private static Vector3[] ReadCorners(object item,string property)
    {
        var raw=Read(item,property);
#if CPP
        if(raw is Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> corners && corners.Length>=3 && corners.Length<=16)
        {
            var result=new Vector3[corners.Length];
            for(int i=0;i<result.Length;i++) result[i]=corners[i];
            return result;
        }
#else
        if(raw is Vector3[] arr && arr.Length>=3 && arr.Length<=16) return arr;
#endif
        return Array.Empty<Vector3>();
    }
    private static Vector3[] WorldCorners(object item,out string source)
    {
        source="invalid";
        var box=ReadCorners(item,"boxWorldCorners");
        if(ValidCorners(box)) { source="native-box"; return box; }
        var rect=ReadCorners(item,"rectWorldCorners");
        if(ValidCorners(rect)) { source="native-rect"; return rect; }
        // MD23 evidence: box corners all coincide at (0,0,0), while the
        // registered item has a real transform and nonzero configured half-size.
        // Interpret worldRectAngle as world-space orientation (all field anchors
        // report -90 degrees around X). This convention is a hypothesis because
        // interop contains wrappers, not the native implementation.
        // Re-evaluate the moving item's transform every hit test, no cached pose.
        if(item is not Component c||c==null || Read(item,"worldRectHalfSize") is not Vector2 half
            || Read(item,"worldRectCenter") is not Vector3 offset
            || Read(item,"worldRectAngle") is not Vector3 angle
            || !Finite(offset)||!Finite(angle)||!float.IsFinite(half.x)||!float.IsFinite(half.y)
            || half.x<=0||half.y<=0) return Array.Empty<Vector3>();
        var t=c.transform;
        var center=t.TransformPoint(offset);
        var rotation=Quaternion.Euler(angle);
        // Configured world half-sizes are already in game world units. Do not
        // multiply them by transform scale a second time without evidence.
        var x=rotation*new Vector3(half.x,0,0);
        var y=rotation*new Vector3(0,half.y,0);
        var result2=new[]{center-x-y,center+x-y,center+x+y,center-x+y};
        if(!ValidCorners(result2)) return Array.Empty<Vector3>();
        source="reconstructed-world";
        return result2;
    }
    // Moller-Trumbore, two-sided. The game's corner order is not assumed;
    // intersect every nondegenerate triangle of the native convex rectangle/box.
    private static bool Triangle(Vector3 origin,Vector3 direction,Vector3 a,Vector3 b,Vector3 c,out float distance)
    {
        distance=0;
        var edge1=b-a; var edge2=c-a; var p=Vector3.Cross(direction,edge2);
        float det=Vector3.Dot(edge1,p);
        if(!float.IsFinite(det)||Mathf.Abs(det)<1e-7f) return false;
        float inv=1f/det; var t=origin-a;
        float u=Vector3.Dot(t,p)*inv;
        if(u<-.0001f||u>1.0001f) return false;
        var q=Vector3.Cross(t,edge1); float v=Vector3.Dot(direction,q)*inv;
        if(v<-.0001f||u+v>1.0001f) return false;
        distance=Vector3.Dot(edge2,q)*inv;
        return float.IsFinite(distance)&&distance>0;
    }
    private static bool WorldHit(Candidate c,Vector3 origin,Vector3 direction,out float nearest)
    {
        nearest=float.PositiveInfinity;
        foreach(var corners in Geometry(c))
        {
            if(corners.Length<3||corners.Any(x=>!Finite(x))) continue;
            for(int i=0;i<corners.Length-2;i++) for(int j=i+1;j<corners.Length-1;j++) for(int k=j+1;k<corners.Length;k++)
                if(Triangle(origin,direction,corners[i],corners[j],corners[k],out float t)&&t<nearest) nearest=t;
        }
        return float.IsFinite(nearest);
    }
    private static string Flags(object item)
    {
        return $"selectable={Read(item,"selectable")}; registered={Read(item,"isRegisted")}; cluster={Read(item,"isClusterActivated")}; active={Read(item,"isActivate")}; interactable={Read(item,"interactable")}";
    }
    private static void RefreshContentView()
    {
        _deckView = null;
        _deckRoot = null;
        _contentViewName = "none";
        try
        {
            var manager = StaticCall(_getContentManager);
            if (!Alive(manager) || Call(manager!, "GetStackTopViewController") is not Behaviour view ||
                view == null || !view.isActiveAndEnabled) return;
            _contentViewName = view.name;

            var room = _roomViewType == null ? null : UuvrReflection.CastToType(view, _roomViewType);
            if (Alive(room) && ReadScrollMember(room!, "isv") is Behaviour list && list != null)
            {
                // YgoMaster's offline Duel Starter uses the RoomCreate infinity list.
                var entitySelector = ReadScrollMember(list, "m_EntitySelector");
                var selector = Alive(entitySelector) ? ReadScrollMember(entitySelector!, "m_Selector") : null;
                if (!ActiveSelector(selector)) selector = ReadScrollMember(room!, "m_Selector");
                if (ActiveSelector(selector)) RegisterScroll(InfinityScrollRect(list), selector!);
                return;
            }

            foreach (var type in _deckViewTypes)
            {
                if (UuvrReflection.CastToType(view, type) is not Behaviour deck || deck == null) continue;
                _deckView = deck;
                var layout = ReadScrollMember(deck, "m_View") as Component;
                _deckRoot = layout != null ? layout.transform : deck.transform;
                return;
            }
        }
        catch (Exception ex) { Error("focused content view", ex); }
    }

    private static bool IsDeckButton(Component item)
    {
        if (_deckView == null || _deckRoot == null || !_buttonType!.IsInstanceOfType(item) ||
            !(Under(item.transform, _deckRoot) || Under(item.transform, _deckView.transform))) return false;
        return !_deckBlockerTypes.Any(type => Alive(UuvrReflection.CastToType(item, type)));
    }

    private static void Refresh(bool report, int auditLimit = 200)
    {
        Resolve();
        Candidates.Clear(); Scrolls.Clear(); LooseBars.Clear(); _modalOverlay=false; _refreshAt=Time.unscaledTime+.6f;
        RefreshContentView();
        int found=0,active=0,items=0,errors=0,extra=0;
        var audit=new List<string>();
        var seen=new List<object>();
        var scannedScrollRoots = new List<Transform>();
        void Examine(object item,object? selector,string origin)
        {
            if(!Alive(item)||seen.Any(x=>Same(x,item))) return;
            seen.Add(item);
            var actual=UuvrReflection.CastToType(item,_buttonType!)??item;
            if(actual is not Component c||c==null) return;
            var canvas=RootCanvas(c);
            var rect=IsAutoShortcut(c)?AutoShortcutRect(c):MasterDuelPointer.AsRect(c.transform);
            bool menu=canvas!=null && (canvas.name=="ContentCanvas"||canvas.name=="OverlayCanvas");
            bool deckButton = menu && IsDeckButton(c);
            if (deckButton) selector = Read(actual, "selector") ?? selector;
            bool selectorActive = ActiveSelector(selector);
            bool positive=rect!=null&&rect.rect.width>0&&rect.rect.height>0;
            bool draw=origin=="registry"&&Name(selector)=="DrawOperationSelector"&&IsDrawReceiver(actual)&&_buttonType!.IsInstanceOfType(actual);
            bool phaseButton=canvas==null&&IsPhaseButton(c,selector,origin);
            object? phase=null;
            if(phaseButton&&Selectable(actual)&&selectorActive) phase=FindPhase(c);
            bool world=canvas==null&&(WorldItem(c,selector,origin)||Alive(phase));
            bool ok=Selectable(actual,deckButton)&&selectorActive&&((menu&&positive)||world||draw);
            var path=PathOf(c);
            if(audit.Count<auditLimit) audit.Add($"{(ok?"accepted":"excluded")} '{path}'; source={origin}; selector={Name(selector)}; selectorActive={selectorActive}; enabled={(actual is Behaviour ab && ab.isActiveAndEnabled)}; hierarchy={c.gameObject.activeInHierarchy}; canvas={Name(canvas)}; rectOK={positive}; worldRect={world}; deckButton={deckButton}; drawConfirm={draw}; phaseMesh={Alive(phase)}; nativeType={actual.GetType().FullName}; {Flags(actual)}");
            if(!ok) return;
            if(!Flag(actual,"selectable") && audit.Count<auditLimit) audit.Add($"pointer-only exception '{path}'; nativeType={actual.GetType().FullName}; interactable=True");
            RectTransform? clip=null;
            if(menu) for(var t=c.transform.parent;t!=null;t=t.parent) { if(t.name=="Viewport") { clip=MasterDuelPointer.AsRect(t); break; } if(t==canvas!.transform) break; }
            Candidates.Add(new Candidate {Item=actual,Rect=rect,Clip=clip,Canvas=canvas,Selector=selector!,World=world,DrawConfirm=draw,Phase=phase,DeckButton=deckButton});
            if(origin=="scene") extra++;
        }
#if CPP
        var selectors=UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.From(_selectorType!));
#else
        var selectors=UnityEngine.Object.FindObjectsOfType(_selectorType!);
#endif
        foreach(var raw in selectors)
        {
            found++;
            try
            {
                var selector=UuvrReflection.CastToType(raw,_selectorType!);
                if(selector is not Behaviour b || b==null || !b.isActiveAndEnabled || !Flag(selector,"isActivated")) continue;
                active++;
                if(Name(selector)=="MDMarkupAssetPagerUI(Clone)") _modalOverlay=true;
                TryRegisterScroll(b,selector!,scannedScrollRoots);
                foreach(var item in Items(Call(selector,"GetItems")))
                {
                    items++;
                    try { Examine(item,selector,"registry"); }
                    catch(Exception ex) { if(++errors<=4) audit.Add("item enumeration error: "+UuvrReflection.Describe(ex)); }
                }
            }
            catch(Exception ex) { if(++errors<=4) audit.Add("selector enumeration error: "+UuvrReflection.Describe(ex)); }
        }
        // Independent scan: admit only registered, active, interactable items with an active selector.
        try
        {
#if CPP
            var sceneItems=UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.From(_itemType!));
#else
            var sceneItems=UnityEngine.Object.FindObjectsOfType(_itemType!);
#endif
            foreach(var raw in sceneItems)
            {
                try
                {
                    var item=UuvrReflection.CastToType(raw,_itemType!);
                    if(!Alive(item)||seen.Any(x=>Same(x,item))) continue;
                    if(item is not Component c || c==null) continue;
                    var canvas=RootCanvas(c);
                    if(canvas==null||(canvas.name!="ContentCanvas"&&canvas.name!="OverlayCanvas")) continue;
                    Examine(item!,Read(item!,"selector"),"scene");
                }
                catch(Exception ex) { if(++errors<=4) audit.Add("scene item error: "+UuvrReflection.Describe(ex)); }
            }
        }
        catch(Exception ex) { if(++errors<=4) audit.Add("scene scan error: "+UuvrReflection.Describe(ex)); }
        var scrollSignature=string.Join(" | ",Scrolls.Select(x=>PathOf(x.Scroll)+$": h={x.Scroll.horizontal}; v={x.Scroll.vertical}; hBar={x.Scroll.horizontalScrollbar!=null}; vBar={x.Scroll.verticalScrollbar!=null}").Concat(LooseBars.Where(x=>!Scrolls.Any(y=>y.Scroll.horizontalScrollbar==x.Bar||y.Scroll.verticalScrollbar==x.Bar)).Select(x=>PathOf(x.Bar)+": standalone "+x.Bar.direction)).OrderBy(x=>x));
        if(report||scrollSignature!=_scrollInventory)
        {
            _scrollInventory=scrollSignature;
            UuvrTrace.Log($"MD-DIAG-39: scroll inventory rects={Scrolls.Count}; standaloneBars={LooseBars.Count(x=>!Scrolls.Any(y=>y.Scroll.horizontalScrollbar==x.Bar||y.Scroll.verticalScrollbar==x.Bar))}; {scrollSignature}");
        }
        var signature=_contentViewName+"\n"+string.Join("\n",audit.OrderBy(x=>x));
        if(report||signature!=_inventorySignature)
        {
            _inventorySignature=signature;
            UuvrTrace.Log($"MD-DIAG-28: inventory view={_contentViewName}; selectors={found}; activeSelectors={active}; registeredItems={items}; usableItems={Candidates.Count}; deckButtons={Candidates.Count(x=>x.DeckButton)}; scrolls={Scrolls.Count}; modalOverlay={_modalOverlay}; extraSceneItems={extra}; errors={errors}; mode={StaticCall(_getDevice)}");
            foreach(var line in audit) UuvrTrace.Log("MD-DIAG-28: "+line);
            foreach(var e in Candidates.Take(auditLimit / 2))
            {
                try
                {
                    if(e.DrawConfirm)
                    {
                        UuvrTrace.Log("MD-DIAG-46: draw shortcut candidate; ready="+DrawOnly(e)+"; modal="+_modalOverlay+"; blockers="+string.Join(" | ",Candidates.Where(x=>!x.DrawConfirm&&Eligible(x)&&!DrawBackground46(x)).Select(x=>x.Item is Component cb?PathOf(cb):Name(x.Item)))+"; background="+Candidates.Count(x=>!x.DrawConfirm&&Eligible(x)&&DrawBackground46(x)));
                        continue;
                    }
                    if(Alive(e.Phase))
                    {
                        int n=0;
                        foreach(var mesh in Geometry(e))
                        {
                            var points=new List<string>();
                            foreach(var w in mesh) if(MasterDuelUiTest.TryWorldToPanel(w,out var uv)) points.Add($"{uv.x:F3},{uv.y:F3}");
                            UuvrTrace.Log($"MD-DIAG-28: phase mesh {++n}; target={PathOf((Component)e.Item)}; points={string.Join(" / ",points)}");
                        }
                        if(n==0) UuvrTrace.Log("MD-DIAG-28: phase mesh unavailable; no guessed hitbox");
                        continue;
                    }
                    if(e.World)
                    {
                        var corners=WorldCorners(e.Item,out var geometrySource);
                        var coord=new List<string>();
                        foreach(var w in corners) if(MasterDuelUiTest.TryWorldToPanel(w,out var uv)) coord.Add($"{uv.x:F3},{uv.y:F3}");
                        UuvrTrace.Log($"MD-DIAG-28: world candidate '{PathOf((Component)e.Item)}'; selector={Name(e.Selector)}; geometry={geometrySource}; corners={corners.Length}; points={string.Join(" / ",coord)}; worldCenter={Read(e.Item,"worldRectCenter")}; halfSize={Read(e.Item,"worldRectHalfSize")}; angle={Read(e.Item,"worldRectAngle")}; transform={((Component)e.Item).transform.position}; rotation={((Component)e.Item).transform.eulerAngles}; scale={((Component)e.Item).transform.lossyScale}");
                        continue;
                    }
                    var root=MasterDuelPointer.AsRect(e.Canvas!.transform);
                    if(root==null) continue;
                    var bounds=root.rect; var rect=e.Rect!.rect;
                    var center=root.InverseTransformPoint(e.Rect.TransformPoint(new Vector3(rect.xMin+rect.width/2,rect.yMin+rect.height/2,0)));
                    UuvrTrace.Log($"MD-DIAG-28: candidate '{PathOf((Component)e.Item)}'; selector={Name(e.Selector)}; canvas={e.Canvas.name}; centerUV={(center.x-bounds.xMin)/bounds.width:F3},{1-(center.y-bounds.yMin)/bounds.height:F3}; rect={rect}");
                }
                catch(Exception ex) { UuvrTrace.Log("MD-DIAG-28: candidate report error: "+UuvrReflection.Describe(ex)); }
            }
        }
    }
    private static bool InRect(RectTransform? rect,Vector3 world)
    {
        if(rect==null) return false;
        var p=rect.InverseTransformPoint(world); var b=rect.rect;
        return p.x>=b.xMin&&p.x<=b.xMax&&p.y>=b.yMin&&p.y<=b.yMax;
    }
    private static void TryRegisterScroll(Behaviour b,object selector,List<Transform> scannedRoots)
    {
        try
        {
            Transform? scope = null;
            bool solo = PathOf(b).Contains("GateArea/ScrollView");
            for (var t = b.transform; t != null; t = t.parent)
            {
                if (t.name == "SoloGateUI(Clone)") { solo = true; break; }
                if (t.name is "RoomCreateUI(Clone)" or "CardSelectionList(Clone)" or "GenericCardList(Clone)" or
                    "CardInfo(Clone)" or "MasterDuelLog(Clone)") { scope = t; break; }
            }
            if (!solo && scope == null) return;
            if (scope != null && !scannedRoots.Any(root => root == scope))
            {
                scannedRoots.Add(scope);
                RegisterScopedScrolls(scope, selector);
            }
            ScrollRect? scroll=null;
            for(var t=b.transform;t!=null;t=t.parent)
            {
#if CPP
                var raw=t.gameObject.GetComponent(Il2CppInterop.Runtime.Il2CppType.Of<ScrollRect>());
                scroll=raw?.TryCast<ScrollRect>();
#else
                scroll=t.gameObject.GetComponent<ScrollRect>();
#endif
                if(scroll!=null) break;
                if(t==scope||t.name=="SoloGateUI(Clone)") break;
            }
            if(scroll==null)
            {
                var infinity=_managerType!.Assembly.GetType("YgomSystem.UI.InfinityScroll.InfinityScrollView");
                if(infinity==null) return;
#if CPP
                var raw=b.gameObject.GetComponent(Il2CppInterop.Runtime.Il2CppType.From(infinity));
#else
                var raw=b.gameObject.GetComponent(infinity);
#endif
                scroll = InfinityScrollRect(UuvrReflection.CastToType(raw,infinity));
            }
            RegisterScroll(scroll,selector);
        }
        catch(Exception ex) { Error("scroll discovery",ex); }
    }
    private static object? ReadScrollMember(object o,string name)=>Read(o,name)??o.GetType().GetField(name,All)?.GetValue(o);
    private static ScrollRect? InfinityScrollRect(object? view)
    {
        if (!Alive(view)) return null;
        var pool = ReadScrollMember(view!, "m_EntityPool");
        return Alive(pool) ? UuvrReflection.CastToType(ReadScrollMember(pool!, "m_ScrollRect"), typeof(ScrollRect)) as ScrollRect : null;
    }
    private static bool Under(Transform child,Transform root)
    {
        for(var t=child;t!=null;t=t.parent) if(t==root)return true;
        return false;
    }
    private static void RegisterScroll(ScrollRect? scroll,object selector)
    {
        if(scroll==null||!scroll.isActiveAndEnabled||Scrolls.Any(x=>x.Scroll==scroll)) return;
        var canvas=RootCanvas(scroll);
        if(canvas==null||(canvas.name!="ContentCanvas"&&canvas.name!="OverlayCanvas"))return;
        Scrolls.Add((scroll,selector,canvas));
    }
    private static void RegisterScopedScrolls(Transform root,object selector)
    {
#if CPP
        var rects=UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<ScrollRect>());
        var bars=UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Scrollbar>());
#else
        var rects=UnityEngine.Object.FindObjectsOfType<ScrollRect>();
        var bars=UnityEngine.Object.FindObjectsOfType<Scrollbar>();
#endif
        foreach(var raw in rects)
        {
#if CPP
            var scroll=raw?.TryCast<ScrollRect>();
#else
            var scroll=raw;
#endif
            if(scroll!=null&&Under(scroll.transform,root))RegisterScroll(scroll,selector);
        }
        foreach(var raw in bars)
        {
#if CPP
            var bar=raw?.TryCast<Scrollbar>();
#else
            var bar=raw;
#endif
            if(bar==null||!bar.isActiveAndEnabled||!bar.interactable||!Under(bar.transform,root)||LooseBars.Any(x=>x.Bar==bar))continue;
            var canvas=RootCanvas(bar);
            if(canvas==null||(canvas.name!="ContentCanvas"&&canvas.name!="OverlayCanvas"))continue;
            RectTransform? area=null;
            for(var t=bar.transform.parent;t!=null&&t!=root;t=t.parent)
                if(t.name=="DescriptionArea"||t.name=="Scroll ViewH"||t.name=="ScrollView"){area=MasterDuelPointer.AsRect(t);break;}
            LooseBars.Add((bar,selector,canvas,area));
        }
    }
    private static bool ScrollEligible((ScrollRect Scroll,object Selector,Canvas Canvas) x)=>x.Scroll!=null&&x.Scroll.isActiveAndEnabled&&ActiveSelector(x.Selector);
    private static bool IsDescription(ScrollRect scroll)
    {
        bool description = false;
        for (var t = scroll.transform; t != null; t = t.parent)
        {
            if (t.name == "DescriptionArea") description = true;
            if (t.name == "CardInfo(Clone)") return description;
        }
        return false;
    }
    private static bool OverlayHit(float u,float v)
    {
        if(_modalOverlay)return true;
        foreach(var c in Candidates)
        {
            if(c.World||c.DrawConfirm||c.Canvas==null||c.Canvas.name!="OverlayCanvas"||!Eligible(c))continue;
            if(MasterDuelPointer.WorldPoint(c.Canvas,u,v,out var p)&&InRect(c.Rect,p)&&(c.Clip==null||InRect(c.Clip,p)))return true;
        }
        return false;
    }
    private static bool NearVerticalTrack(RectTransform? track,Canvas canvas,float u,float v,out string bounds)
    {
        bounds="unavailable";
        var root=MasterDuelPointer.AsRect(canvas.transform);
        if(track==null||root==null)return false;
        var r=track.rect;var rr=root.rect;
        if(r.width<=0||r.height<=0||rr.width<=0||rr.height<=0)return false;
        float left=1e6f,right=-1e6f,top=1e6f,bottom=-1e6f;
        foreach(float x in new[]{r.xMin,r.xMax})foreach(float y in new[]{r.yMin,r.yMax})
        {
            var p=root.InverseTransformPoint(track.TransformPoint(new Vector3(x,y,0)));
            float px=(p.x-rr.xMin)/rr.width,py=1f-(p.y-rr.yMin)/rr.height;
            left=Mathf.Min(left,px);right=Mathf.Max(right,px);top=Mathf.Min(top,py);bottom=Mathf.Max(bottom,py);
        }
        bounds=$"uv={left:F3},{top:F3}..{right:F3},{bottom:F3}";
        // A small 0.4% horizontal tolerance for the narrow vertical track only.
        return u>=left-.004f&&u<=right+.004f&&v>=top&&v<=bottom;
    }
    private static bool TryDescriptionScroll(float u,float v,bool inside,bool down,float sy,bool overlayHit)
    {
        if(!down&&_descriptionHeld)
        {
            _descriptionDrag=null;_descriptionHeld=false;_refreshAt=0;return true;
        }
        if(_modalOverlay) { _descriptionDrag=null;return _descriptionHeld&&down; }
        string state="no eligible description";
        bool captured=_descriptionHeld;
        foreach(var x in Scrolls)
        {
            var scroll=x.Scroll;
            if(!ScrollEligible(x)||!IsDescription(scroll)||!scroll.vertical)continue;
            if(captured&&_descriptionDrag!=scroll)continue;
            var bar=scroll.verticalScrollbar;
            if(bar==null) {state="vertical bar missing";continue;}
            var canvas=RootCanvas(bar)??x.Canvas;
            if (overlayHit && canvas.name == "ContentCanvas") continue;
            var track=MasterDuelPointer.AsRect(bar.transform);
            var slide=bar.handleRect==null?track:MasterDuelPointer.AsRect(bar.handleRect.parent)??track;
            bool near=NearVerticalTrack(track,canvas,u,v,out var bounds);
            bool hit=inside&&bar.isActiveAndEnabled&&near;
            var view=scroll.viewport??MasterDuelPointer.AsRect(scroll.transform);
            bool overflow=bar.size<.999f;
            // Some game-managed bars do not update size until the next layout pass.
            if(!overflow&&view!=null&&scroll.content!=null)
            {
                var cr=scroll.content.rect;
                var bottom=view.InverseTransformPoint(scroll.content.TransformPoint(new Vector3(0,cr.yMin,0)));
                var top=view.InverseTransformPoint(scroll.content.TransformPoint(new Vector3(0,cr.yMax,0)));
                overflow=Mathf.Abs(top.y-bottom.y)>view.rect.height+.01f;
            }
            bool pointOk=MasterDuelPointer.WorldPoint(canvas,u,v,out var point);
            bool onText=inside&&MasterDuelPointer.WorldPoint(x.Canvas,u,v,out var textPoint)&&InRect(view,textPoint);
            state=$"barActive={bar.isActiveAndEnabled}; interactable={bar.interactable}; size={bar.size:F3}; {bounds}; hit={hit}; onText={onText}; overflow={overflow}";
            // Drive only the active ScrollRect; do not mutate a native scrollbar's interactable flag.
            if(!pointOk||!overflow||!bar.isActiveAndEnabled)continue;
            if(hit&&!_pressed&&!_scrollHeld&&_dragLooseBar==null&&_dragScroll==null)
            {
                _scrollHoverCanvas=canvas;_scrollHoverRect=track;
                if(down){_descriptionDrag=scroll;_descriptionHeld=true;scroll.StopMovement();}
                else if(Mathf.Abs(sy)<=.22f){DescriptionState(state);return true;}
            }
            if(_descriptionDrag==scroll&&down&&slide!=null)
            {
                var r=slide.rect;var p=slide.InverseTransformPoint(point);
                if(r.height>0)
                {
                    float norm=Mathf.Clamp01((p.y-r.yMin)/r.height);
                    scroll.StopMovement();scroll.verticalNormalizedPosition=norm;
                    if(Time.unscaledTime>=_descriptionReport){_descriptionReport=Time.unscaledTime+.4f;UuvrTrace.Log($"MD-DIAG-40: description drag requested={norm:F3}; actual={scroll.verticalNormalizedPosition:F3}; bar={bar.value:F3}");}
                }
                _scrollHoverCanvas=canvas;_scrollHoverRect=track;DescriptionState(state);return true;
            }
            if(!down&&!_pressed&&!_scrollHeld&&(onText||hit)&&Mathf.Abs(sy)>.22f)
            {
                scroll.StopMovement();scroll.verticalNormalizedPosition=Mathf.Clamp01(scroll.verticalNormalizedPosition+sy*Mathf.Min(.05f,Time.unscaledDeltaTime)*.65f);
                if(Time.unscaledTime>=_descriptionReport){_descriptionReport=Time.unscaledTime+.4f;UuvrTrace.Log($"MD-DIAG-40: description stick actual={scroll.verticalNormalizedPosition:F3}; bar={bar.value:F3}");}
                DescriptionState(state);return true;
            }
        }
        DescriptionState(state);
        if(captured){_descriptionDrag=null;return down;}
        return false;
    }
    private static void DescriptionState(string state)
    {
        if(state==_descriptionState)return;
        _descriptionState=state;UuvrTrace.Log("MD-DIAG-40: description hit-test "+state);
    }
    private static bool TryScroll(float u,float v,bool inside,bool down,float sx,float sy)
    {
        _scrollHoverCanvas = null;
        _scrollHoverRect = null;
        if (Scrolls.Count == 0 && LooseBars.Count == 0 && !_scrollHeld && !_descriptionHeld) return false;
        bool overlayHit = inside && OverlayHit(u,v);
        if(!_scrollHeld&&TryDescriptionScroll(u,v,inside,down,sy,overlayHit))return true;
        if(!down) { _dragScroll=null; _dragLooseBar=null; }
        if(_scrollHeld&&!down) { _scrollHeld=false; _refreshAt=0; return true; }
        if (_modalOverlay) { _dragScroll = null; _dragLooseBar = null; return _scrollHeld && down; }
        var live=Scrolls.Where(ScrollEligible).ToArray();
        if(live.Length==0) _dragScroll=null;
        if(_dragScroll!=null&&!live.Any(x=>x.Scroll==_dragScroll)) _dragScroll=null;
        foreach(var x in live)
        {
            var scroll=x.Scroll;
            if(IsDescription(scroll))continue;
            foreach(bool horizontal in new[]{false,true})
            {
                if (horizontal ? !scroll.horizontal : !scroll.vertical) continue;
                var bar=horizontal?scroll.horizontalScrollbar:scroll.verticalScrollbar;
                if(bar==null||!bar.isActiveAndEnabled||!bar.interactable) continue;
                var canvas = RootCanvas(bar) ?? x.Canvas;
                if (overlayHit && canvas.name == "ContentCanvas") continue;
                bool captured = _dragScroll == scroll && _dragHorizontal == horizontal && down;
                if (!(inside || captured) || !MasterDuelPointer.WorldPoint(canvas,u,v,out var point)) continue;
                var track=MasterDuelPointer.AsRect(bar.transform);
                if (track == null) continue;
                bool onBar = inside && (InRect(track,point) || (!horizontal && NearVerticalTrack(track,canvas,u,v,out _)));
                if(onBar&&!_pressed&&!_scrollHeld)
                {
                    _scrollHoverCanvas = canvas;
                    _scrollHoverRect = track;
                    if (down)
                    {
                        _dragScroll=scroll; _dragHorizontal=horizontal; _scrollHeld=true; captured=true;
                        UuvrTrace.Log($"MDVR input: scrollbar grabbed view={_contentViewName}; target={PathOf(bar)}; vertical={!horizontal}");
                    }
                    else if (Mathf.Abs(horizontal ? sx : sy) <= .22f) return true;
                }
                if (!captured) continue;
                _scrollHoverCanvas = canvas;
                _scrollHoverRect = track;
                var slide=bar.handleRect==null?track:MasterDuelPointer.AsRect(bar.handleRect.parent);
                if(slide==null) slide=track;
                var pos=slide.InverseTransformPoint(point); var r=slide.rect;
                float size=horizontal?r.width:r.height;
                if(size<=0) return true;
                scroll.StopMovement();
                if (horizontal)
                {
                    float value = (pos.x-r.xMin)/size;
                    bar.value = Mathf.Clamp01(bar.direction.ToString() == "RightToLeft" ? 1f-value : value);
                }
                else scroll.verticalNormalizedPosition = Mathf.Clamp01((pos.y-r.yMin)/size);
                if(Time.unscaledTime>=_scrollReport) { _scrollReport=Time.unscaledTime+.5f; UuvrTrace.Log($"MD-DIAG-28: scrollbar drag {PathOf(scroll)}; value={bar.value:F3}; normalized={scroll.normalizedPosition}"); }
                return true;
            }
            if(!inside||(overlayHit&&x.Canvas.name=="ContentCanvas")||!MasterDuelPointer.WorldPoint(x.Canvas,u,v,out var viewPoint))continue;
            var viewport=scroll.viewport??MasterDuelPointer.AsRect(scroll.transform);
            if(!InRect(viewport,viewPoint)&&!(live.Length==1&&PathOf(scroll).Contains("SoloGateUI(Clone)"))) continue;
            if(down||_pressed) continue;
            float dt=Mathf.Min(.05f,Time.unscaledDeltaTime);
            bool moved=false;
            if(scroll.vertical&&Mathf.Abs(sy)>.22f) { scroll.StopMovement(); scroll.verticalNormalizedPosition=Mathf.Clamp01(scroll.verticalNormalizedPosition+sy*dt*.65f); moved=true; }
            if(scroll.horizontal&&Mathf.Abs(sx)>.22f) { scroll.StopMovement(); scroll.horizontalNormalizedPosition=Mathf.Clamp01(scroll.horizontalNormalizedPosition+sx*dt*.65f); moved=true; }
            if(moved) { if(Time.unscaledTime>=_scrollReport) { _scrollReport=Time.unscaledTime+.5f; UuvrTrace.Log($"MD-DIAG-28: stick scroll {scroll.name}; normalized={scroll.normalizedPosition}"); } return true; }
        }
        // A game window may expose a separate uGUI Scrollbar instead of a ScrollRect.
        // Never drive a bar twice if a registered ScrollRect owns it.
        foreach(var x in LooseBars)
        {
            var bar=x.Bar;
            if(bar==null||!bar.isActiveAndEnabled||!bar.interactable||!ActiveSelector(x.Selector))continue;
            if(live.Any(y=>y.Scroll.horizontalScrollbar==bar||y.Scroll.verticalScrollbar==bar))continue;
            bool captured = _dragLooseBar == bar && down;
            if((!inside&&!captured)||(overlayHit&&x.Canvas.name=="ContentCanvas")||!MasterDuelPointer.WorldPoint(x.Canvas,u,v,out var point))continue;
            var track=MasterDuelPointer.AsRect(bar.transform);
            if(track==null)continue;
            var direction=bar.direction.ToString();
            bool horizontal=direction=="LeftToRight"||direction=="RightToLeft";
            bool reverse=direction=="RightToLeft"||direction=="TopToBottom";
            bool onBar = inside && (InRect(track,point) || (!horizontal && NearVerticalTrack(track,x.Canvas,u,v,out _)));
            if(onBar&&!_pressed&&!_scrollHeld)
            {
                _scrollHoverCanvas = x.Canvas;
                _scrollHoverRect = track;
                if (down)
                {
                    _dragLooseBar=bar;_scrollHeld=true;captured=true;
                    UuvrTrace.Log($"MDVR input: scrollbar grabbed view={_contentViewName}; target={PathOf(bar)}; vertical={!horizontal}");
                }
                else if (Mathf.Abs(horizontal ? sx : sy) <= .22f) return true;
            }
            if(captured)
            {
                _scrollHoverCanvas = x.Canvas;
                _scrollHoverRect = track;
                var slide=bar.handleRect==null?track:MasterDuelPointer.AsRect(bar.handleRect.parent);
                if(slide==null)slide=track;
                var pos=slide.InverseTransformPoint(point);var r=slide.rect;
                float size=horizontal?r.width:r.height;
                if(size>0){float value=horizontal?(pos.x-r.xMin)/size:(pos.y-r.yMin)/size;bar.value=Mathf.Clamp01(reverse?1f-value:value);}
                if(Time.unscaledTime>=_scrollReport){_scrollReport=Time.unscaledTime+.5f;UuvrTrace.Log($"MD-DIAG-39: standalone drag {PathOf(bar)}; value={bar.value:F3}");}
                return true;
            }
            if(down||_pressed||(!onBar&&!InRect(x.Area,point)))continue;
            float axis=horizontal?sx:sy;
            if(Mathf.Abs(axis)<=.22f)continue;
            bar.value=Mathf.Clamp01(bar.value+(reverse?-axis:axis)*Mathf.Min(.05f,Time.unscaledDeltaTime)*.65f);
            if(Time.unscaledTime>=_scrollReport){_scrollReport=Time.unscaledTime+.5f;UuvrTrace.Log($"MD-DIAG-39: standalone stick {PathOf(bar)}; value={bar.value:F3}");}
            return true;
        }
        return _scrollHeld&&down;
    }
    private static object? ResolveDeckOverlap(Canvas canvas, float u, float v)
    {
        if (_deckView == null || !_deckView.isActiveAndEnabled || _getNativeHit == null ||
            _getNativeHit.ReturnType != _itemType || canvas.worldCamera == null ||
            !MasterDuelPointer.WorldPoint(canvas,u,v,out var world)) return null;
        try
        {
            var screen = canvas.worldCamera.WorldToScreenPoint(world);
            if (!Finite(screen) || screen.z <= 0f) return null;
            var native = _getNativeHit.Invoke(null, new object[] { new Vector2(screen.x, screen.y) });
            if (!Alive(native)) return null;
            foreach (var candidate in Candidates)
            {
                if (candidate.DeckButton && candidate.Canvas == canvas && Same(candidate.Item,native) && Eligible(candidate) &&
                    InRect(candidate.Rect,world) && (candidate.Clip == null || InRect(candidate.Clip,world)))
                    return candidate.Item;
            }
        }
        catch (Exception ex) { Error("Deck native hit test", ex); }
        return null;
    }

    private static object? FindHit(float u,float v,bool panelInside,out int count)
    {
        count=0; object? hit=null;
        _worldHit=_uiHit=false; _hitDistance=0;
        int priority=-1;
        Canvas? deckCanvas = null;
        foreach(var e in Candidates)
        {
            if(!panelInside||e.World||e.DrawConfirm||!Eligible(e)||!MasterDuelPointer.WorldPoint(e.Canvas!,u,v,out var world)) continue;
            if(e.Clip!=null&&!InRect(e.Clip,world)) continue;
            int pr=e.Canvas!.name=="OverlayCanvas"?1:0;
            if((_modalOverlay&&pr==0)||pr<priority) continue;
            var p=e.Rect!.InverseTransformPoint(world);
            var r=e.Rect.rect;
            if(p.x<r.xMin||p.x>r.xMax||p.y<r.yMin||p.y>r.yMax) continue;
            if(pr>priority) { count=0; hit=null; priority=pr; deckCanvas=null; }
            if (e.DeckButton) deckCanvas = e.Canvas;
            count++;
            if(count==1) hit=e.Item;
            else hit=null; // Fail closed on ambiguous overlaps; no guesses about priority or hidden buttons.
        }
        // UI has priority, including ambiguous UI hits. Never click through it.
        if(count!=0)
        {
            _uiHit=true;
            _hitDistance=MasterDuelUiTest.PanelRayDistance;
            return count>1&&deckCanvas!=null?ResolveDeckOverlap(deckCanvas,u,v):hit;
        }
        if(_modalOverlay) return null;
        if(!MasterDuelUiTest.TryPanelRay(u,v,out var origin,out var direction)) return DrawTarget();
        float nearest=float.PositiveInfinity, second=float.PositiveInfinity;
        foreach(var e in Candidates)
        {
            if(!e.World||!Eligible(e)||!WorldHit(e,origin,direction,out var d)) continue;
            count++;
            if(d<nearest) { second=nearest; nearest=d; hit=e.Item; }
            else if(d<second) second=d;
        }
        // If two native targets occupy the same plane, avoid an arbitrary click.
        if(count>1&&Mathf.Abs(second-nearest)<.001f) return null;
        if(count==0) return DrawTarget();
        if(hit is Component deck&&PathOf(deck).EndsWith("/DuelField/Anchor_Near_Deck",StringComparison.Ordinal))
        {
            var draw=DrawTarget();
            if(Alive(draw)) { _worldHit=true; _hitDistance=nearest; return draw; }
        }
        _worldHit=Alive(hit); _hitDistance=nearest;
        return hit;
    }
    public static bool TryGetHover(out Canvas? canvas,out RectTransform? rect)
    {
        canvas=null; rect=null;
        if(_scrollHoverCanvas!=null&&_scrollHoverRect!=null){canvas=_scrollHoverCanvas;rect=_scrollHoverRect;return true;}
        if(!Alive(_hover)) return false;
        foreach(var c in Candidates)
        {
            if(!c.World && !c.DrawConfirm && Same(c.Item,_hover) && Eligible(c)) { canvas=c.Canvas; rect=c.Rect; return true; }
        }
        return false;
    }
    private static bool Invoke(object? item,string method)
    {
        if(!Alive(item)) return false;
        var m=item!.GetType().GetMethod(method,All,null,Type.EmptyTypes,null)??throw new Exception("missing "+method);
        if(m.ReturnType!=typeof(bool)) throw new Exception("unexpected event signature "+m);
        bool ok=(bool)m.Invoke(item,null)!;
        UuvrTrace.Log("MD-DIAG-28: "+method+" target="+Name(item)+"; returned="+ok);
        if(item is Component c&&PathOf(c).Contains("DuelHUD(Clone)/Root/ActivateConfirmToggle/"))UuvrTrace.Log("MD-DIAG-40: AUTO "+method+" "+PathOf(c)+" returned="+ok);
        return ok;
    }
    private static void SafeInvoke(object? item,string method)
    {
        try { if(Alive(item)) Invoke(item,method); }
        catch(Exception ex) { Error(method,ex); }
    }
    private static void Error(string step,Exception ex)
    {
        if(Time.unscaledTime<_errorAt) return;
        _errorAt=Time.unscaledTime+1f; UuvrTrace.Log("MD-DIAG-28: "+step+": "+UuvrReflection.Describe(ex));
    }
    public static bool Tick(float u,float v,bool down,bool actionValid,bool panelInside,float stickX,float stickY)
    {
        try
        {
            Resolve();
            if(actionValid && Allowed()) TryPointingMode();
            if(Time.unscaledTime>=_refreshAt) Refresh(_refreshAt==0||Candidates.Count==0 && Time.unscaledTime>=_reportAt);
            bool allowed=actionValid&&Allowed();
            _worldHit=_uiHit=false; _hitDistance=0;
            if(!allowed) { _dragScroll=null; _dragLooseBar=null; _scrollHeld=false; _descriptionDrag=null;_descriptionHeld=false;_scrollHoverCanvas=null;_scrollHoverRect=null; }
            bool scrolling=allowed&&TryScroll(u,v,panelInside,down,stickX,stickY);
            if(scrolling) { Release(false,null); SafeInvoke(_hover,"OnPointerExit"); _hover=null; _uiHit=panelInside; _hitDistance=panelInside?MasterDuelUiTest.PanelRayDistance:0; return true; }
            int count=0;
            var hit=allowed?FindHit(u,v,panelInside,out count):null;
            var state=Name(hit)+"|"+count+"|"+allowed;
            if(state!=_last||Time.unscaledTime>=_reportAt)
            {
                _last=state; _reportAt=Time.unscaledTime+1f;
                UuvrTrace.Log($"MD-DIAG-28: hit={Name(hit)}; view={_contentViewName}; overlaps={count}; usableItems={Candidates.Count}; allowed={allowed}; u={u:F3},v={v:F3}; worldHit={_worldHit}; uiHit={_uiHit}; distance={_hitDistance:F2}");
            }
            var hover=IsDrawReceiver(hit)?null:hit;
            if(!Same(hover,_hover)) { SafeInvoke(_hover,"OnPointerExit"); _hover=hover; SafeInvoke(hover,"OnPointerEnter"); }
            if(!allowed) { Release(false,null); return false; }
            if(down&&!_pressed) { _pressed=true; _press=hit; _accepted=Alive(hit)&&(IsDrawReceiver(hit)?Same(hit,DrawTarget()):Invoke(hit,"OnPointerDown")); UuvrTrace.Log("MD-DIAG-28: trigger down target="+Name(hit)+"; path="+(hit is Component hc?PathOf(hc):"none")); }
            else if(!down&&_pressed) Release(true,hit);
            return Alive(hit);
        }
        catch(Exception ex) { Error("native geometry",ex); Cancel(); return false; }
    }
    private static void Release(bool allowClick,object? hit)
    {
        if(!_pressed) return;
        var press=_press; bool accepted=_accepted;
        _pressed=false; _press=null; _accepted=false;
        if(!Alive(press)) return;
        if(IsDrawReceiver(press))
        {
            // ScreenSelector.AddShortCutKeyReceiver creates a SelectionButton with no rectangle.
            // Route an explicit trigger release through its native OnClick, not DrawCommand,
            // simulated keys, or a game-state write. Revalidate the receiver and input gate.
            if(allowClick&&accepted&&Same(press,hit)&&Same(press,DrawTarget())&&Allowed())
            {
                var method=press!.GetType().GetMethod("OnClick",All,null,Type.EmptyTypes,null);
                if(method==null||method.ReturnType!=typeof(void)) throw new Exception("draw receiver OnClick signature unavailable");
                method.Invoke(press,null);
                UuvrTrace.Log("MD-DIAG-46: draw shortcut OnClick dispatched (game acceptance not assumed)");
                _refreshAt=0;
            }
            else UuvrTrace.Log("MD-DIAG-28: draw confirmation cancelled");
            return;
        }
        SafeInvoke(press,"OnPointerUp");
        if(allowClick&&accepted&&Same(press,hit)&&Candidates.Any(c=>Same(c.Item,press)&&Eligible(c))&&Allowed()) Invoke(press,"OnPointerClick");
        else UuvrTrace.Log("MD-DIAG-28: release without click; accepted="+accepted);
    }
    // Explicit controller action, only on the game's live summon effect. Do not alter
    // task completion, timeline time, callbacks, duel commands or game-state flags.
    private static object? LiveEffectWorker()
    {
        Resolve();
        var duelType=_managerType!.Assembly.GetType("YgomGame.Duel.DuelClient");
        if(duelType==null) return null;
        var duel=StaticCall(duelType.GetMethod("get_instance",All,null,Type.EmptyTypes,null));
        return Alive(duel)?Read(duel!,"effectWorker"):null;
    }
    private static bool TrySkipSummon()
    {
        try
        {
            var worker=LiveEffectWorker(); if(!Alive(worker)) return false;
            var asm=_managerType!.Assembly;
            var moveType=asm.GetType("YgomGame.Duel.EffectTaskCardMove");
            var effectType=asm.GetType("YgomGame.Duel.SummonEffectBase");
            if(moveType==null||effectType==null) return false;
            var effects=new List<object>(); var states=new List<string>();
            void Add(object? raw,string source)
            {
                var e=UuvrReflection.CastToType(raw,effectType);
                if(!Alive(e)) return;
                bool playing=Flag(e!,"isEffectPlaying"), terminated=Flag(e!,"isTerminated"), skipped=Flag(e!,"skipped");
                states.Add(source+":"+Read(e!,"spSummonType")+"/playing="+playing+"/terminated="+terminated+"/skipped="+skipped);
                if(playing&&!terminated&&!skipped&&!effects.Any(old=>Same(old,e))) effects.Add(e!);
            }
            // Direct worker properties are verified against the user's Assembly-CSharp
            // dump. XYZ/Link need not be discoverable via an EffectTaskCardMove.
            foreach(var member in new[]{"xyzEffect","linkEffect","fusionEffect","synchroEffect","ritualEffect","pendulumEffect"})
                Add(Read(worker!,member),member);
            foreach(var param in Items(Read(worker!,"runEffectParams")))
            {
                var move=UuvrReflection.CastToType(Read(param,"task"),moveType);
                if(Alive(move)&&!Flag(move!,"finished")) Add(Read(move!,"summonEffect"),"CardMove");
            }
            UuvrTrace.Log("MD-DIAG-28: skip probe view="+Read(worker!,"currentViewType")+"; playing="+effects.Count+"; "+string.Join("; ",states));
            if(effects.Count!=1) return effects.Count>1; // don't pick a random effect
            var effect=effects[0];
            var skip=effect.GetType().GetMethod("Skip",All,null,Type.EmptyTypes,null);
            if(skip==null||skip.ReturnType!=typeof(bool)||skip.IsStatic) return true;
            bool ok=(bool)skip.Invoke(effect,null)!;
            UuvrTrace.Log($"MD-DIAG-28: native summon Skip returned={ok}; summonType={Read(effect,"spSummonType")}");
            return true; // consumed even when native method rejects skip
        }
        catch(Exception ex) { Error("MD-DIAG-28 summon skip",ex); return false; }
    }
    internal static void TrySkipWhenNoTarget()
    {
        // Other registered controls (graveyard/card list etc.) can remain visible
        // during a summon. Only an actual pointer target suppresses this fallback.
        if(!_modalOverlay) TrySkipSummon();
    }
    // MD-DIAG-42: observe the existing native Happen task, never change duel state.
    private static Component? _activation42Card;
    private static object? _activation42Task;
    private static float _activation42At;
    private static string _activation42Id="";
    internal static bool TryGetActivation42(out Vector3 position,out string id)
    {
        position=default; id="";
        try
        {
            if(Time.unscaledTime-_activation42At>.45f||_activation42Card==null||!Alive(_activation42Task)||Flag(_activation42Task!,"finished")) return false;
            position=_activation42Card.transform.position; id=_activation42Id;
            return float.IsFinite(position.x)&&float.IsFinite(position.y)&&float.IsFinite(position.z);
        }
        catch { return false; }
    }
    internal static bool SoloVisible42()
    {
        try { return Candidates.Any(c=>Eligible(c)&&Name(c.Selector).StartsWith("Solo",StringComparison.Ordinal)); }
        catch { return false; }
    }

    private static float _visualProbeAt;
    private static string _lastView="";
    internal static void ReportActiveVisuals()
    {
        if(!MasterDuelUiTest.TrackingEnabled||Time.unscaledTime<_visualProbeAt) return;
        _visualProbeAt=Time.unscaledTime+.30f;
        _activation42Card=null; _activation42Task=null; _activation42At=0;
        int activationCount42=0; bool waiting42=false;
        try
        {
            var worker=LiveEffectWorker(); if(!Alive(worker)) { _lastView=""; return; }
            var view=Read(worker!,"currentViewType")?.ToString()??"unknown";
            if(view!=_lastView) { _lastView=view; UuvrTrace.Log("MD-DIAG-28: visual task view="+view+"; renderOnly="+MasterDuelRenderPose.RenderOnlyReady); }
            var happenType=_managerType!.Assembly.GetType("YgomGame.Duel.EffectTaskCardHappen");
            if(happenType==null) return;
            int n=0;
            foreach(var param in Items(Read(worker!,"runEffectParams")))
            {
                if(++n>32) break;
                var task=UuvrReflection.CastToType(Read(param,"task"),happenType);
                if(!Alive(task)||Flag(task!,"finished")) continue;
                var show=Read(task!,"cardShow"); if(!Alive(show)) continue;
                var card=Read(task!,"cardRoot") as Component;
                if(view=="CardHappen"&&card!=null&&Read(show!,"mode")?.ToString()=="Happen")
                {
                    activationCount42++;
                    _activation42Card=card; _activation42Task=task; _activation42At=Time.unscaledTime;
                    _activation42Id=Read(task!,"uniqueID")?.ToString()??"unknown";
                    waiting42=Read(show!,"step")?.ToString()=="Wait";
                }
                UuvrTrace.Log("MD-DIAG-28: CardShow id="+Read(task!,"uniqueID")+"; mode="+Read(show!,"mode")+"; step="+Read(show!,"step")+"; start="+Read(show!,"startPosition")+"; moved="+Read(show!,"movedPosition")+"; waited="+Read(show!,"waitedPosition")+"; actual="+(card!=null?card.transform.position.ToString():"none")+"; parent="+(card!=null&&card.transform.parent!=null?card.transform.parent.name:"none")+"; renderOnly="+MasterDuelRenderPose.RenderOnlyReady);
            }
            if(activationCount42!=1) { _activation42Card=null; _activation42Task=null; }
            else if(waiting42) MasterDuelUiTest.CaptureActivation42(_activation42Id);
        }
        catch(Exception ex) { _visualProbeAt=Time.unscaledTime+2f; Error("CardShow probe",ex); }
    }
    internal static void TrySecondaryAction()
    {
        if(TrySkipSummon()) return;
        try
        {
            Resolve(); Refresh(false);
            if(!Allowed()||_pressed) return;
            var back=Candidates.Where(c=>Eligible(c)&&c.Item is Component b&&(_modalOverlay?PathOf(b).EndsWith("MDMarkupAssetPagerUI(Clone)/PagingWindowRoot/HeaderFooter/Footer/FooterSafeArea/CloseButton",StringComparison.Ordinal):PathOf(b).EndsWith("HeaderUI(Clone)/Root/RootTop/SafeArea/BackButton",StringComparison.Ordinal))).ToArray();
            if(back.Length!=1) { UuvrTrace.Log("MD-DIAG-28: B no unique active header back button"); return; }
            var item=back[0].Item;
            bool accepted=Invoke(item,"OnPointerDown");
            SafeInvoke(item,"OnPointerUp");
            if(accepted&&Eligible(back[0])&&Allowed()) Invoke(item,"OnPointerClick");
            UuvrTrace.Log("MD-DIAG-28: B back dispatched; down accepted="+accepted);
        }
        catch(Exception ex) { Error("MD-DIAG-28 B back",ex); }
    }
    public static void Cancel()
    {
        try { Release(false,null); } catch(Exception ex) { Error("cancel",ex); }
        SafeInvoke(_hover,"OnPointerExit"); _hover=null; _press=null; _pressed=false; _accepted=false; _worldHit=_uiHit=false; _hitDistance=0; _dragScroll=null; _dragLooseBar=null; _scrollHeld=false; _descriptionDrag=null;_descriptionHeld=false;_scrollHoverCanvas=null;_scrollHoverRect=null;
    }
    public static bool RestoreSelectors()
    {
        var restored = RestoreMode();
        _descriptionDrag = null;
        _descriptionHeld = false;
        _scrollHoverCanvas = null;
        _scrollHoverRect = null;
        _deckView = null;
        _deckRoot = null;
        _contentViewName = "none";
        _descriptionState = "";
        Candidates.Clear();
        Scrolls.Clear();
        LooseBars.Clear();
        _scrollInventory = "";
        _dragLooseBar = null;
        _modalOverlay = false;
        _refreshAt = _reportAt = 0;
        _last = _inventorySignature = "";
        return restored;
    }
    public static void ReportRegistry()
    {
        try
        {
            var scrollHover = _scrollHoverRect != null ? PathOf(_scrollHoverRect) : "none";
            UuvrTrace.Log($"MDVR input: F8 snapshot utc={DateTime.UtcNow:O}; last hit={_last}; scroll hover={scrollHover}");
            Refresh(true, 1000);
            UuvrTrace.Log($"MDVR input: F8 complete view={_contentViewName}; candidates={Candidates.Count}; scrolls={Scrolls.Count}; standaloneBars={LooseBars.Count}");
        }
        catch(Exception ex) { Error("inventory",ex); }
    }
}
