using System.Runtime.InteropServices;
using System.Text;

namespace GhostOverlay;

public sealed class GhostWindowManager : IDisposable
{
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;

    private const long WS_CAPTION = 0x00C00000;
    private const long WS_THICKFRAME = 0x00040000;

    private const long WS_EX_LAYERED = 0x00080000;
    private const long WS_EX_TRANSPARENT = 0x00000020;
    private const long WS_EX_TOPMOST = 0x00000008;
    private const uint LWA_ALPHA = 0x00000002;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_ASYNCWINDOWPOS = 0x4000;

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONUP = 0x0202;

    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12; // Alt
    private const int VK_SHIFT = 0x10;

    private readonly IntPtr _selfHwnd;
    private readonly uint _selfPid;
    private readonly Dictionary<IntPtr, WindowSnapshot> _snapshots = new();
    private readonly LowLevelMouseProc _mouseProc;
    private IntPtr _mouseHook = IntPtr.Zero;

    private bool _dragging;
    private IntPtr _dragTarget = IntPtr.Zero;
    private int _dragOffsetX;
    private int _dragOffsetY;
    private int _dragWidth;
    private int _dragHeight;
    private byte _ghostAlpha = 255;

    public event Action<int>? CountChanged;
    public event Action<string, string, ToolTipIcon>? NotifyRequested;

    private sealed record WindowSnapshot(
        long OriginalExStyle,
        bool WasTopmost,
        bool WasLayered,
        uint ColorKey,
        byte Alpha,
        uint LayeredFlags,
        bool HasLayeredAttributes);

    public GhostWindowManager(IntPtr selfHwnd)
    {
        _selfHwnd = selfHwnd;
        _ = GetWindowThreadProcessId(selfHwnd, out _selfPid);
        _mouseProc = MouseHookCallback;
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, GetModuleHandle(null), 0);
    }

    public void ToggleGhostForegroundWindow()
    {
        IntPtr target = GetForegroundWindow();
        if (target == IntPtr.Zero || !IsWindow(target))
            return;

        if (_snapshots.ContainsKey(target))
        {
            RestoreAndActivate(target);
            return;
        }

        if (!TryValidateTarget(target, out string? reason))
        {
            if (!string.IsNullOrEmpty(reason))
                NotifyRequested?.Invoke("GhostOverlay", reason, ToolTipIcon.Info);
            return;
        }

        SetGhost(target);
    }

    private bool TryValidateTarget(IntPtr hwnd, out string? rejectReason)
    {
        rejectReason = null;

        if (hwnd == _selfHwnd)
            return false;

        _ = GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == _selfPid)
            return false;

        string className = GetClassNameSafe(hwnd);
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            rejectReason = $"対象ウィンドウ（{className}）は保護されているためゴースト化できません。";
            return false;
        }

        if (IsFullScreenWindow(hwnd))
        {
            rejectReason = "全画面ウィンドウを検出したため誤ゴースト化を防止しました。ボーダーレス表示でお試しください。";
            return false;
        }

        return true;
    }

    private static bool IsFullScreenWindow(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out RECT rect))
            return false;

        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
            return false;

        const int tolerance = 2; // 枠線・DPI丸め誤差の許容値
        int winWidth = rect.Right - rect.Left;
        int winHeight = rect.Bottom - rect.Top;
        int monWidth = info.rcMonitor.Right - info.rcMonitor.Left;
        int monHeight = info.rcMonitor.Bottom - info.rcMonitor.Top;

        bool coversMonitor =
            Math.Abs(rect.Left - info.rcMonitor.Left) <= tolerance &&
            Math.Abs(rect.Top - info.rcMonitor.Top) <= tolerance &&
            Math.Abs(winWidth - monWidth) <= tolerance &&
            Math.Abs(winHeight - monHeight) <= tolerance;

        if (!coversMonitor)
            return false;

        long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        bool hasStandardFrame = (style & (WS_CAPTION | WS_THICKFRAME)) != 0;

        return !hasStandardFrame || (winWidth >= monWidth && winHeight >= monHeight);
    }

    public void SetGhost(IntPtr hwnd)
    {
        if (!IsWindow(hwnd) || _snapshots.ContainsKey(hwnd))
            return;

        long originalExStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        bool wasTopmost = (originalExStyle & WS_EX_TOPMOST) != 0;
        bool wasLayered = (originalExStyle & WS_EX_LAYERED) != 0;

        uint colorKey = 0;
        byte alpha = 255;
        uint layeredFlags = 0;
        bool hasLayeredAttr = false;

        if (wasLayered)
        {
            hasLayeredAttr = GetLayeredWindowAttributes(hwnd, out colorKey, out alpha, out layeredFlags);
        }

        var snapshot = new WindowSnapshot(
            OriginalExStyle: originalExStyle,
            WasTopmost: wasTopmost,
            WasLayered: wasLayered,
            ColorKey: colorKey,
            Alpha: alpha,
            LayeredFlags: layeredFlags,
            HasLayeredAttributes: hasLayeredAttr);

        _snapshots[hwnd] = snapshot;

        long newExStyle = originalExStyle | WS_EX_TOPMOST | WS_EX_LAYERED | WS_EX_TRANSPARENT;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(newExStyle));

        if (_ghostAlpha < 255)
        {
            SetLayeredWindowAttributes(hwnd, 0, _ghostAlpha, LWA_ALPHA);
        }
        else if (wasLayered && hasLayeredAttr && layeredFlags != 0)
        {
            SetLayeredWindowAttributes(hwnd, colorKey, alpha, layeredFlags);
        }

        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);

        CleanupClosedWindows();
        CountChanged?.Invoke(_snapshots.Count);
    }

    public void AdjustGhostOpacity(int delta)
    {
        _ghostAlpha = (byte)Math.Clamp(_ghostAlpha + delta, 51, 255);
        CleanupClosedWindows();

        foreach (var hwnd in _snapshots.Keys)
        {
            if (IsWindow(hwnd))
            {
                SetLayeredWindowAttributes(hwnd, 0, _ghostAlpha, LWA_ALPHA);
            }
        }
    }

    public void RestoreAndActivate(IntPtr hwnd)
    {
        if (_dragTarget == hwnd)
        {
            _dragging = false;
            _dragTarget = IntPtr.Zero;
        }

        if (!_snapshots.TryGetValue(hwnd, out WindowSnapshot? snapshot))
            return;

        if (IsWindow(hwnd))
        {
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(snapshot.OriginalExStyle));

            if (snapshot.WasLayered && snapshot.HasLayeredAttributes && snapshot.LayeredFlags != 0)
            {
                SetLayeredWindowAttributes(hwnd, snapshot.ColorKey, snapshot.Alpha, snapshot.LayeredFlags);
            }

            IntPtr insertAfter = snapshot.WasTopmost ? HWND_TOPMOST : HWND_NOTOPMOST;
            SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);

            SetForegroundWindow(hwnd);
        }

        _snapshots.Remove(hwnd);
        CountChanged?.Invoke(_snapshots.Count);
    }

    public void RestoreAll()
    {
        foreach (var hwnd in _snapshots.Keys.ToList())
        {
            RestoreAndActivate(hwnd);
        }
    }

    private void CleanupClosedWindows()
    {
        var closed = _snapshots.Keys.Where(h => !IsWindow(h)).ToList();
        foreach (var h in closed)
        {
            if (_dragTarget == h)
            {
                _dragging = false;
                _dragTarget = IntPtr.Zero;
            }
            _snapshots.Remove(h);
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _snapshots.Count > 0)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            int msg = wParam.ToInt32();

            bool alt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
            bool ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
            bool shift = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;

            if (msg == WM_LBUTTONDOWN)
            {
                IntPtr hit = HitTestGhostWindow(info.pt);
                if (hit != IntPtr.Zero)
                {
                    // 解除＋アクティブ復帰: Ctrl + Alt + Shift + 左クリック
                    if (ctrl && alt && shift)
                    {
                        RestoreAndActivate(hit);
                        return (IntPtr)1;
                    }

                    // ゴースト中移動: Alt + 左ドラッグ（クリックを背後に流さない）
                    if (alt && !ctrl && !shift && GetWindowRect(hit, out RECT r))
                    {
                        _dragging = true;
                        _dragTarget = hit;
                        _dragOffsetX = r.Left - info.pt.x;
                        _dragOffsetY = r.Top - info.pt.y;
                        _dragWidth = r.Right - r.Left;
                        _dragHeight = r.Bottom - r.Top;
                        return (IntPtr)1;
                    }
                }
            }
            else if (msg == WM_MOUSEMOVE && _dragging && _dragTarget != IntPtr.Zero)
            {
                if (!alt)
                {
                    _dragging = false;
                    _dragTarget = IntPtr.Zero;
                    return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                }

                if (!IsWindow(_dragTarget))
                {
                    _dragging = false;
                    _dragTarget = IntPtr.Zero;
                    return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                }

                int targetX = info.pt.x + _dragOffsetX;
                int targetY = info.pt.y + _dragOffsetY;

                SetWindowPos(
                    _dragTarget,
                    HWND_TOPMOST,
                    targetX,
                    targetY,
                    _dragWidth,
                    _dragHeight,
                    SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);

                return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }
            else if (msg == WM_LBUTTONUP && _dragging)
            {
                _dragging = false;
                _dragTarget = IntPtr.Zero;
                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr HitTestGhostWindow(POINT pt)
    {
        foreach (var hwnd in _snapshots.Keys)
        {
            if (IsWindow(hwnd) && GetWindowRect(hwnd, out RECT r))
            {
                if (pt.x >= r.Left && pt.x <= r.Right && pt.y >= r.Top && pt.y <= r.Bottom)
                    return hwnd;
            }
        }
        return IntPtr.Zero;
    }

    private static string GetClassNameSafe(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        int len = GetClassName(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    public void Dispose()
    {
        RestoreAll();
        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData, flags, time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint pcrKey, out byte pbAlpha, out uint pdwFlags);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandle(string? lpModuleName);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")] private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLong")] private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}