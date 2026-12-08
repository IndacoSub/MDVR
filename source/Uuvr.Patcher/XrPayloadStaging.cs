using System;
using System.IO;

namespace Uuvr;

internal static class XrPayloadStaging
{
    internal static bool CopyIfMissing(string source, string destination)
    {
        if (File.Exists(destination)) return false;

        // Unity may try to load the final name on a later launch. Publish only
        // a complete copy, using a rename within the destination directory.
        var staging = destination + ".uuvr-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, staging);
            try { File.Move(staging, destination); }
            catch (IOException) when (File.Exists(destination))
            {
                return false; // Another launch installed it while we were copying.
            }
            return true;
        }
        finally
        {
            if (File.Exists(staging)) File.Delete(staging);
        }
    }
}
