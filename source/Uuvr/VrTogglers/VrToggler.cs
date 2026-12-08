using System;

namespace Uuvr.VrTogglers;

public abstract class VrToggler
{
    public bool IsVrEnabled { get; private set; }
    internal bool RequiresRestart { get; private set; }

    private bool _needsCleanup;

    protected abstract bool SetUp();
    protected abstract bool EnableVr();
    protected abstract bool DisableVr();
    internal virtual bool? IsRunning => IsVrEnabled;

    internal bool TryStart()
    {
        if (IsVrEnabled) return true;
        if (RequiresRestart) return false;
        _needsCleanup = true;
        var stage = "setup";
        try
        {
            if (SetUp())
            {
                stage = "start";
                IsVrEnabled = EnableVr();
            }
            if (!IsVrEnabled) UuvrTrace.LogWarning($"XR provider {stage} incomplete ({GetType().Name}).");
        }
        catch (Exception exception)
        {
            UuvrTrace.LogError($"XR provider {stage} failed ({GetType().Name})", exception);
        }

        if (!IsVrEnabled) Stop();
        return IsVrEnabled;
    }

    internal void Stop()
    {
        IsVrEnabled = false;
        if (!_needsCleanup) return;
        _needsCleanup = false;

        try
        {
            RequiresRestart = !DisableVr();
            if (RequiresRestart)
                UuvrTrace.LogError($"XR provider cleanup incomplete ({GetType().Name}).");
        }
        catch (Exception exception)
        {
            RequiresRestart = true;
            UuvrTrace.LogError($"XR provider cleanup failed ({GetType().Name})", exception);
        }
    }
}
