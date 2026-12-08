using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Uuvr;

// Capture the submitted stereo scene through the existing OpenVR runtime.
internal static class MasterDuelScreenshot
{
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetInterface([MarshalAs(UnmanagedType.LPStr)] string version, ref int error);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int TakeStereo(out uint handle,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string preview,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string stereo);

    private static bool _wasDown;
    private static DateTime _nextCapture;
    private static string? _preview, _stereo;
    private static DateTime _deadline;

    internal static void Reset()
    {
        _preview = _stereo = null;
        _wasDown = false;
        _nextCapture = default;
    }

    internal static void Tick(bool vrEnabled)
    {
        bool down = (GetAsyncKeyState(0x78) & 0x8000) != 0; // F9
        bool pressed = down && !_wasDown;
        _wasDown = down;
        if (_preview != null && _stereo != null)
        {
            if (File.Exists(_preview) && File.Exists(_stereo))
            {
                UuvrTrace.Log("MD-DIAG-21: screenshot files found: " + _preview + " ; " + _stereo);
                _preview = _stereo = null;
            }
            else if (DateTime.UtcNow >= _deadline)
            {
                UuvrTrace.LogWarning("MD-DIAG-21: screenshot files not both found; preview=" + File.Exists(_preview) + "; stereo=" + File.Exists(_stereo) + "; check Steam screenshot library. Requested: " + _preview + " ; " + _stereo);
                _preview = _stereo = null;
            }
        }
        if (!pressed || !vrEnabled || DateTime.UtcNow < _nextCapture) return;
        _nextCapture = DateTime.UtcNow.AddSeconds(2);
        try
        {
            var module = GetModuleHandleW("openvr_api.dll");
            if (module == IntPtr.Zero) throw new InvalidOperationException("OpenVR module not loaded");
            var export = GetProcAddress(module, "VR_GetGenericInterface");
            if (export == IntPtr.Zero) throw new InvalidOperationException("VR_GetGenericInterface unavailable");
            var getInterface = Marshal.GetDelegateForFunctionPointer<GetInterface>(export);
            int error = 0;
            var table = getInterface("FnTable:IVRScreenshots_001", ref error);
            if (table == IntPtr.Zero || error != 0) throw new InvalidOperationException("IVRScreenshots_001 error=" + error);
            // Official IVRScreenshots_001 FnTable: TakeStereoScreenshot is slot 5.
            var fn = Marshal.ReadIntPtr(table, 5 * IntPtr.Size);
            if (fn == IntPtr.Zero) throw new InvalidOperationException("TakeStereoScreenshot unavailable");
            var capture = Marshal.GetDelegateForFunctionPointer<TakeStereo>(fn);
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "MD-VR-Screenshots");
            Directory.CreateDirectory(folder);
            var stem = Path.Combine(folder, "MD-VR-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            var preview = stem + "-preview.png";
            var stereo = stem + "-stereo.png";
            int result = capture(out uint handle, preview, stereo);
            MasterDuelUiTest.CaptureTextures(stem);
            UuvrTrace.Log($"MD-DIAG-21: F9 TakeStereoScreenshot result={result}; handle={handle}; preview={preview}; stereo={stereo}");
            if (result == 0)
            {
                _preview = preview;
                _stereo = stereo;
                _deadline = DateTime.UtcNow.AddSeconds(15);
            }
        }
        catch (Exception ex) { UuvrTrace.LogWarning("MD-DIAG-21: screenshot failed: " + ex); }
    }
}
