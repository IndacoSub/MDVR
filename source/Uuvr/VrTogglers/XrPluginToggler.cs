#if MODERN
using UnityEngine;
using UnityEngine.XR.Management;

namespace Uuvr.VrTogglers;

public abstract class XrPluginToggler: VrToggler
{
    private XRLoader? _loader;
    private bool _startRequested;

    protected override bool SetUp()
    {
        _loader = CreateLoader();
        return _loader.Initialize();
    }

    protected override bool EnableVr()
    {
        _startRequested = true;
        return _loader!.Start();
    }

    protected override bool DisableVr()
    {
        if (_loader == null) return true;
        if (_startRequested && !_loader.Stop()) return false;
        if (!_loader.Deinitialize()) return false;
        Object.Destroy(_loader);
        _loader = null;
        _startRequested = false;
        return true;
    }

    protected abstract XRLoader CreateLoader();
}
#endif
