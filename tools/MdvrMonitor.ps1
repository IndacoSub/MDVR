function Initialize-MdvrMonitorWindows {
    if ('Mdvr.MonitorWindows' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Mdvr
{
    public static class MonitorWindows
    {
        private const int ExtendedStyle = -20;
        private const int NoActivate = 0x08000000;
        private const int Topmost = 0x00000008;
        private const string OriginalStyle = "MDVR.MonitorWindows.OriginalStyle";

        public sealed class Window
        {
            public readonly IntPtr Handle;
            public readonly uint ProcessId;
            public readonly string Title;
            public readonly bool PinnedByMdvr;

            internal Window(IntPtr handle, uint processId, string title, bool pinnedByMdvr)
            {
                Handle = handle;
                ProcessId = processId;
                Title = title;
                PinnedByMdvr = pinnedByMdvr;
            }
        }

        private delegate bool EnumWindowCallback(IntPtr window, IntPtr state);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EnumWindows(EnumWindowCallback callback, IntPtr state);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr window, int command);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder title, int capacity);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter,
            int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern void SetLastError(uint error);

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern int GetWindowLongW(IntPtr window, int index);

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern int SetWindowLongW(IntPtr window, int index, int style);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr GetPropW(IntPtr window, string name);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool SetPropW(IntPtr window, string name, IntPtr value);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr RemovePropW(IntPtr window, string name);

        public static Window[] Find(uint[] processIds)
        {
            var allowed = new HashSet<uint>(processIds);
            var windows = new List<Window>();
            var title = new StringBuilder(512);
            if (!EnumWindows(delegate(IntPtr window, IntPtr state)
            {
                uint processId;
                if (GetWindowThreadProcessId(window, out processId) != 0 && allowed.Contains(processId) &&
                    IsWindowVisible(window) && GetWindowText(window, title, title.Capacity) > 0)
                    windows.Add(new Window(window, processId, title.ToString(), GetPropW(window, OriginalStyle) != IntPtr.Zero));
                return true;
            }, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return windows.ToArray();
        }

        public static bool SetPinned(Window picked, bool pinned)
        {
            var window = picked.Handle;
            uint owner;
            if (GetWindowThreadProcessId(window, out owner) == 0 || owner != picked.ProcessId)
                return false;

            // The window property survives reopening the launcher and expires with the window.
            var saved = GetPropW(window, OriginalStyle);
            if (!pinned)
            {
                if (saved == IntPtr.Zero) return true;
                var previous = saved.ToInt32() - 1;
                ApplyPreviewStyle(window, (previous & NoActivate) != 0, (previous & Topmost) != 0);
                RemovePropW(window, OriginalStyle);
                return true;
            }

            var style = ReadStyle(window);
            var firstPin = saved == IntPtr.Zero;
            if (firstPin && !SetPropW(window, OriginalStyle, new IntPtr((style & (NoActivate | Topmost)) + 1)))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            try
            {
                ApplyPreviewStyle(window, true, true);
                const int showWithoutActivation = 4;
                if (IsIconic(window)) ShowWindowAsync(window, showWithoutActivation);
            }
            catch (Win32Exception pinError)
            {
                if (firstPin)
                {
                    try
                    {
                        ApplyPreviewStyle(window, (style & NoActivate) != 0, (style & Topmost) != 0);
                        RemovePropW(window, OriginalStyle);
                    }
                    catch (Win32Exception restoreError)
                    {
                        throw new AggregateException("The spectator window could not be pinned or restored.", pinError, restoreError);
                    }
                }
                throw;
            }
            return true;
        }

        private static int ReadStyle(IntPtr window)
        {
            SetLastError(0);
            var style = GetWindowLongW(window, ExtendedStyle);
            var error = Marshal.GetLastWin32Error();
            if (style == 0 && error != 0) throw new Win32Exception(error);
            return style;
        }

        private static void ApplyPreviewStyle(IntPtr window, bool passive, bool pinned)
        {
            var previous = ReadStyle(window);
            var style = passive ? previous | NoActivate : previous & ~NoActivate;
            if (style != previous)
            {
                SetLastError(0);
                var result = SetWindowLongW(window, ExtendedStyle, style);
                var error = Marshal.GetLastWin32Error();
                if (result == 0 && error != 0) throw new Win32Exception(error);
                if (((ReadStyle(window) & NoActivate) != 0) != passive)
                    throw new Win32Exception("The spectator window rejected the focus setting.");
            }

            const uint noSize = 0x0001, noMove = 0x0002, noActivate = 0x0010;
            const uint frameChanged = 0x0020, noOwnerZOrder = 0x0200, asyncPosition = 0x4000;
            var order = new IntPtr(pinned ? -1 : -2); // HWND_TOPMOST or HWND_NOTOPMOST
            var flags = noSize | noMove | noActivate | frameChanged | noOwnerZOrder | asyncPosition;
            if (!SetWindowPos(window, order, 0, 0, 0, 0, flags))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public static bool FocusGame(IntPtr window, uint processId)
        {
            uint owner;
            if (GetWindowThreadProcessId(window, out owner) == 0 || owner != processId) return false;
            if (IsGameForeground(processId)) return true;

            const int restore = 9;
            if (IsIconic(window)) ShowWindowAsync(window, restore);
            if (!SetForegroundWindow(window)) return false;
            // Activation of a window on another UI thread can complete after the call returns.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (IsGameForeground(processId)) return true;
                Thread.Sleep(30);
            }
            return IsGameForeground(processId);
        }

        private static bool IsGameForeground(uint processId)
        {
            var foreground = GetForegroundWindow();
            uint owner;
            return GetWindowThreadProcessId(foreground, out owner) != 0 && owner == processId;
        }
    }
}
'@
}

function Show-MdvrMonitorPicker([Windows.Forms.Form]$Owner, [IO.DirectoryInfo]$Game) {
    $sources = @(Get-Process -Name vrmonitor,vrcompositor,vrwebhelper,vrdashboard,obs64,obs32 -ErrorAction SilentlyContinue)
    $openView = 'Open Display VR View in SteamVR or a windowed projector in OBS, then try again.'
    if ($sources.Count -eq 0) { return $openView }

    Initialize-MdvrMonitorWindows
    $windows = @([Mdvr.MonitorWindows]::Find([uint32[]]$sources.Id))
    if ($windows.Count -eq 0) { return $openView }

    $dialog = [Windows.Forms.Form]::new()
    try {
        $dialog.Text = 'Spectator view'
        $dialog.StartPosition = 'CenterParent'
        $dialog.FormBorderStyle = 'FixedDialog'
        $dialog.MaximizeBox = $false
        $dialog.MinimizeBox = $false
        $dialog.AutoScaleMode = 'Dpi'
        $dialog.Font = $Owner.Font
        $dialog.ClientSize = [Drawing.Size]::new(575, 155)

        $help = [Windows.Forms.Label]::new()
        $help.Text = 'Choose SteamVR VR View or an OBS projector. Position and resize it before pinning it.'
        $help.SetBounds(14, 12, 547, 42)
        $picker = [Windows.Forms.ComboBox]::new()
        $picker.DropDownStyle = 'DropDownList'
        $picker.SetBounds(14, 60, 547, 28)
        foreach ($window in $windows) {
            $app = $sources.Where({ $_.Id -eq $window.ProcessId }, 'First')[0].ProcessName
            [void]$picker.Items.Add("$($window.Title) ($app)")
        }
        $pin = [Windows.Forms.Button]::new()
        $pin.Text = 'Pin above game'
        $pin.SetBounds(249, 104, 170, 35)
        $pin.DialogResult = 'Yes'
        $unpin = [Windows.Forms.Button]::new()
        $unpin.Text = 'Unpin'
        $unpin.SetBounds(427, 104, 134, 35)
        $unpin.DialogResult = 'No'
        $updateButtons = {
            $index = $picker.SelectedIndex
            $pin.Enabled = $index -ge 0
            $unpin.Enabled = $index -ge 0 -and $windows[$index].PinnedByMdvr
        }.GetNewClosure()
        $picker.Add_SelectedIndexChanged($updateButtons)
        if ($windows.Count -eq 1) { $picker.SelectedIndex = 0 }
        & $updateButtons
        $dialog.Controls.AddRange(@($help, $picker, $pin, $unpin))
        $result = $dialog.ShowDialog($Owner)
        if ($result -notin @('Yes', 'No')) { return }
        $selected = $windows[$picker.SelectedIndex]
    } finally { $dialog.Dispose() }

    $pinned = $result -eq 'Yes'
    if (-not [Mdvr.MonitorWindows]::SetPinned($selected, $pinned)) {
        return 'The selected window closed. Open it again and retry.'
    }
    if (-not $pinned) { return 'View unpinned.' }

    try {
        $gameExe = Get-OfflinePath $Game 'masterduel.exe'
        $gameProcess = Get-Process -Name masterduel -ErrorAction SilentlyContinue |
            Where-Object { $_.Path -eq $gameExe -and $_.MainWindowHandle -ne [IntPtr]::Zero } |
            Select-Object -First 1
        if ($gameProcess -and [Mdvr.MonitorWindows]::FocusGame($gameProcess.MainWindowHandle, [uint32]$gameProcess.Id)) {
            return 'View pinned. Master Duel has focus.'
        }
    } catch { Write-Verbose "Could not return focus to Master Duel. $($_.Exception.Message)" }
    'View pinned. Start the game or return to it with Alt+Tab.'
}
