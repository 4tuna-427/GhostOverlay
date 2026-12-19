using System.Runtime.InteropServices;

namespace GhostOverlay;

public sealed class GhostOverlayContext : ApplicationContext
{
    private const int HOTKEY_TOGGLE_ID = 1;
    private const int HOTKEY_RESTORE_ALL_ID = 2;

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;

    private const int VK_G = 0x47;
    private const int VK_ESCAPE = 0x1B;
    private const int WM_HOTKEY = 0x0312;

    private readonly NotifyIcon _trayIcon;
    private readonly HotkeyMessageWindow _hotkeyWindow;
    private readonly GhostWindowManager _manager;
    private readonly ToolStripMenuItem _statusItem;

    public GhostOverlayContext()
    {
        _hotkeyWindow = new HotkeyMessageWindow(OnHotkeyPressed);
        _manager = new GhostWindowManager(_hotkeyWindow.Handle);
        _manager.CountChanged += OnCountChanged;
        _manager.NotifyRequested += OnNotifyRequested;

        _statusItem = new ToolStripMenuItem("ゴースト中: 0 枚") { Enabled = false };

        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("アクティブ窓をゴースト切替 (Ctrl+Alt+G)", null, (_, _) =>
            _manager.ToggleGhostForegroundWindow()
        );
        menu.Items.Add("すべて解除 (Ctrl+Alt+Esc)", null, (_, _) => _manager.RestoreAll());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("終了", null, (_, _) => ExitThread());

        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "GhostOverlay",
            ContextMenuStrip = menu,
            Visible = true,
        };

        RegisterHotkeys();
    }

    private void RegisterHotkeys()
    {
        var failedKeys = new List<string>();

        if (
            !RegisterHotKey(
                _hotkeyWindow.Handle,
                HOTKEY_TOGGLE_ID,
                MOD_CONTROL | MOD_ALT | MOD_NOREPEAT,
                VK_G
            )
        )
        {
            failedKeys.Add($"Ctrl+Alt+G (Win32Error={Marshal.GetLastWin32Error()})");
        }

        if (
            !RegisterHotKey(
                _hotkeyWindow.Handle,
                HOTKEY_RESTORE_ALL_ID,
                MOD_CONTROL | MOD_ALT | MOD_NOREPEAT,
                VK_ESCAPE
            )
        )
        {
            failedKeys.Add($"Ctrl+Alt+Esc (Win32Error={Marshal.GetLastWin32Error()})");
        }

        if (failedKeys.Count > 0)
        {
            string message =
                "以下のホットキー登録に失敗しました（他アプリと競合の可能性があります）:\n"
                + string.Join("\n", failedKeys);
            _trayIcon.ShowBalloonTip(
                5000,
                "GhostOverlay - ホットキー競合",
                message,
                ToolTipIcon.Warning
            );
        }
    }

    private void OnHotkeyPressed(int id)
    {
        switch (id)
        {
            case HOTKEY_TOGGLE_ID:
                _manager.ToggleGhostForegroundWindow();
                break;
            case HOTKEY_RESTORE_ALL_ID:
                _manager.RestoreAll();
                break;
        }
    }

    private void OnCountChanged(int count)
    {
        if (_trayIcon.ContextMenuStrip?.InvokeRequired == true)
        {
            _trayIcon.ContextMenuStrip.Invoke(() => UpdateStatusText(count));
            return;
        }
        UpdateStatusText(count);
    }

    private void UpdateStatusText(int count)
    {
        _statusItem.Text = $"ゴースト中: {count} 枚";
        _trayIcon.Text = count > 0 ? $"GhostOverlay ({count}枚透過中)" : "GhostOverlay";
    }

    private void OnNotifyRequested(string title, string message, ToolTipIcon icon)
    {
        if (_trayIcon.ContextMenuStrip?.InvokeRequired == true)
        {
            _trayIcon.ContextMenuStrip.Invoke(() =>
                _trayIcon.ShowBalloonTip(3500, title, message, icon)
            );
            return;
        }
        _trayIcon.ShowBalloonTip(3500, title, message, icon);
    }

    protected override void ExitThreadCore()
    {
        UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_TOGGLE_ID);
        UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_RESTORE_ALL_ID);

        _manager.CountChanged -= OnCountChanged;
        _manager.NotifyRequested -= OnNotifyRequested;
        _manager.Dispose();

        _hotkeyWindow.DestroyHandle();

        _trayIcon.Visible = false;
        _trayIcon.Dispose();

        base.ExitThreadCore();
    }

    private sealed class HotkeyMessageWindow : NativeWindow
    {
        private readonly Action<int> _onHotkey;

        public HotkeyMessageWindow(Action<int> onHotkey)
        {
            _onHotkey = onHotkey;
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                _onHotkey(m.WParam.ToInt32());
            }
            base.WndProc(ref m);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
