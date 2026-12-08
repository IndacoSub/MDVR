using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Uuvr;

internal static class OpenVrPreflight
{
    private const string LibraryName = "openvr_api.dll";
    private const uint SearchDllLoadDirectory = 0x100;
    private const uint SearchDefaultDirectories = 0x1000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr reserved, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetModuleHandleExW(uint flags, string name, out IntPtr module);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr module);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool Probe();

    internal static bool HasHeadset(string pluginDirectory, out string reason)
    {
        try
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
            {
                reason = "OpenVR preflight is unavailable on this platform";
                return false;
            }

            var servers = Process.GetProcessesByName("vrserver");
            try
            {
                if (servers.Length == 0)
                {
                    reason = "SteamVR is closed";
                    return false;
                }
            }
            finally
            {
                foreach (var server in servers) server.Dispose();
            }

            if (!GetModuleHandleExW(0, LibraryName, out var module))
            {
                module = IntPtr.Zero;
                var path = Path.GetFullPath(Path.Combine(pluginDirectory, LibraryName));
                if (File.Exists(path))
                {
                    module = LoadLibraryExW(path, IntPtr.Zero, SearchDllLoadDirectory | SearchDefaultDirectories);
                    if (module == IntPtr.Zero)
                    {
                        reason = $"{LibraryName} could not be loaded (Windows error {Marshal.GetLastWin32Error()})";
                        return false;
                    }
                }
            }

            if (module == IntPtr.Zero)
            {
                reason = "OpenVR library unavailable";
                return false;
            }

            try
            {
                if (!TryProbe(module, "VR_IsRuntimeInstalled"))
                {
                    reason = "no compatible OpenVR runtime";
                    return false;
                }

                // Valve's passive query can load vrclient to ask its driver about the HMD.
                // It does not initialize an OpenVR client, compositor, or Unity subsystem.
                if (!TryProbe(module, "VR_IsHmdPresent"))
                {
                    reason = "no headset reported by OpenVR";
                    return false;
                }

                reason = "OpenVR reports a headset";
                return true;
            }
            finally
            {
                FreeLibrary(module);
            }
        }
        catch (Exception exception)
        {
            reason = $"OpenVR preflight unavailable ({exception.GetType().Name}: {exception.Message})";
            return false;
        }
    }

    private static bool TryProbe(IntPtr module, string name)
    {
        var export = GetProcAddress(module, name);
        if (export == IntPtr.Zero) throw new EntryPointNotFoundException(name);
        return ((Probe)Marshal.GetDelegateForFunctionPointer(export, typeof(Probe)))();
    }
}
