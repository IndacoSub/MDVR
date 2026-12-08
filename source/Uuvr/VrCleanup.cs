using System;

namespace Uuvr;

// Each operation releases a separately owned resource. A failed operation
// must leave the following restoration steps free to run.
internal sealed class VrCleanup
{
    internal bool Failed { get; private set; }

    internal void Run(string step, Action restore)
    {
        try { restore(); }
        catch (Exception exception)
        {
            Failed = true;
            UuvrTrace.LogError($"XR cleanup failed ({step})", exception);
        }
    }

    internal void Check(string step, bool restored)
    {
        if (restored) return;
        Failed = true;
        UuvrTrace.LogError($"XR cleanup incomplete ({step}).");
    }
}
