using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace Mochi.App.Platform;

public sealed class TrayService : IDisposable
{
    private const uint TrayCallbackMessage = NativeMethods.WmApp + 1;
    private const uint TrayIconId = 1;
    private const int HotKeyId = 1;

    private readonly NativeMethods.WndProcDelegate _wndProc;
    private readonly Action _onLeftClick;
    private readonly Action _onHotkey;
    private readonly Action<string> _onMenu;
    private readonly Action<Action> _dispatch;
    private readonly ILogger<TrayService>? _logger;
    private readonly uint _taskbarCreatedMsg;
    private readonly string _className = "MochiTrayMessageWindow";
    private readonly IntPtr _instance;
    private bool _classRegistered;
    private IntPtr _hwnd;
    private IntPtr _trayIcon;
    private bool _ownsTrayIcon;
    private bool _disposed;
    private uint _hotkeyModifiers;
    private uint _hotkeyVirtualKey;

    public TrayService(
        Action onLeftClick,
        Action onHotkey,
        Action<string> onMenu,
        Action<Action> dispatch,
        uint hotkeyModifiers = 0x0003,
        uint hotkeyVirtualKey = 0x4D,
        ILogger<TrayService>? logger = null)
    {
        _onLeftClick = onLeftClick;
        _onHotkey = onHotkey;
        _onMenu = onMenu;
        _dispatch = dispatch;
        _logger = logger;
        _hotkeyModifiers = hotkeyModifiers;
        _hotkeyVirtualKey = hotkeyVirtualKey;
        _wndProc = WindowProc;
        _taskbarCreatedMsg = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
        _instance = NativeMethods.GetModuleHandleW(null);

        var windowClass = new NativeMethods.WndClassExW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WndClassExW>(),
            lpfnWndProc = _wndProc,
            hInstance = _instance,
            lpszClassName = _className,
        };
        if (NativeMethods.RegisterClassExW(ref windowClass) != 0)
        {
            _classRegistered = true;
        }

        _hwnd = NativeMethods.CreateWindowExW(0, _className, "MochiTray", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, _instance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            if (_classRegistered)
            {
                NativeMethods.UnregisterClassW(_className, _instance);
                _classRegistered = false;
            }

            throw new InvalidOperationException("无法创建托盘消息窗口。");
        }

        _trayIcon = LoadTrayIcon(out _ownsTrayIcon);
        AddTrayIcon();
        HotkeyRegistered = NativeMethods.RegisterHotKey(_hwnd, HotKeyId, _hotkeyModifiers | NativeMethods.ModNoRepeat, _hotkeyVirtualKey);
    }

    ~TrayService()
    {
        if (_ownsTrayIcon && _trayIcon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_trayIcon);
            _trayIcon = IntPtr.Zero;
        }
    }

    public bool HotkeyRegistered { get; private set; }

    public bool UpdateHotkey(uint modifiers, uint virtualKey)
    {
        if (_hwnd == IntPtr.Zero) return false;

        var oldModifiers = _hotkeyModifiers;
        var oldKey = _hotkeyVirtualKey;
        NativeMethods.UnregisterHotKey(_hwnd, HotKeyId);
        if (NativeMethods.RegisterHotKey(_hwnd, HotKeyId, modifiers | NativeMethods.ModNoRepeat, virtualKey))
        {
            _hotkeyModifiers = modifiers;
            _hotkeyVirtualKey = virtualKey;
            HotkeyRegistered = true;
            return true;
        }

        HotkeyRegistered = NativeMethods.RegisterHotKey(_hwnd, HotKeyId, oldModifiers | NativeMethods.ModNoRepeat, oldKey);
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);
        try
        {
            if (_hwnd != IntPtr.Zero)
            {
                var data = new NativeMethods.NotifyIconDataW
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.NotifyIconDataW>(),
                    hWnd = _hwnd,
                    uID = TrayIconId,
                    szTip = "",
                    szInfo = "",
                    szInfoTitle = "",
                };
                NativeMethods.Shell_NotifyIconW(NativeMethods.NimDelete, ref data);
                NativeMethods.UnregisterHotKey(_hwnd, HotKeyId);
                NativeMethods.DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }

            if (_ownsTrayIcon && _trayIcon != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(_trayIcon);
            }

            _trayIcon = IntPtr.Zero;
            _ownsTrayIcon = false;

            if (_classRegistered)
            {
                NativeMethods.UnregisterClassW(_className, _instance);
                _classRegistered = false;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "释放托盘资源失败。");
        }
    }

    private void AddTrayIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        var data = new NativeMethods.NotifyIconDataW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NotifyIconDataW>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = NativeMethods.NifMessage | NativeMethods.NifIcon | NativeMethods.NifTip,
            uCallbackMessage = TrayCallbackMessage,
            hIcon = _trayIcon,
            szTip = "Mochi 麻薯（左键打开主窗口，右键菜单）",
            szInfo = "",
            szInfoTitle = "",
        };
        NativeMethods.Shell_NotifyIconW(NativeMethods.NimAdd, ref data);
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (_taskbarCreatedMsg != 0 && msg == _taskbarCreatedMsg)
            {
                AddTrayIcon();
                return IntPtr.Zero;
            }

            if (msg == TrayCallbackMessage)
            {
                var mouseMessage = (uint)(lParam.ToInt64() & 0xFFFF);
                if (mouseMessage == NativeMethods.WmLeftButtonUp)
                {
                    _dispatch(_onLeftClick);
                    return IntPtr.Zero;
                }

                if (mouseMessage == NativeMethods.WmRightButtonUp)
                {
                    ShowMenu();
                    return IntPtr.Zero;
                }

                return IntPtr.Zero;
            }

            if (msg == NativeMethods.WmHotKey && wParam.ToInt64() == HotKeyId)
            {
                _dispatch(_onHotkey);
                return IntPtr.Zero;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "处理托盘消息失败。");
        }

        return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = NativeMethods.CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        NativeMethods.AppendMenuW(menu, NativeMethods.MfString, (UIntPtr)1, "显示 / 隐藏悬浮窗");
        NativeMethods.AppendMenuW(menu, NativeMethods.MfString, (UIntPtr)2, "打开日常");
        NativeMethods.AppendMenuW(menu, NativeMethods.MfString, (UIntPtr)3, "打开工作");
        NativeMethods.AppendMenuW(menu, NativeMethods.MfString, (UIntPtr)4, "设置");
        NativeMethods.AppendMenuW(menu, NativeMethods.MfString, (UIntPtr)6, "切换配色主题");
        NativeMethods.AppendMenuW(menu, NativeMethods.MfSeparator, UIntPtr.Zero, null);
        NativeMethods.AppendMenuW(menu, NativeMethods.MfString, (UIntPtr)5, "退出 Mochi");

        NativeMethods.GetCursorPos(out var point);
        NativeMethods.SetForegroundWindow(_hwnd);
        var cmd = NativeMethods.TrackPopupMenuEx(menu, NativeMethods.TpmRightButton | NativeMethods.TpmReturnCmd, point.X, point.Y, _hwnd, IntPtr.Zero);
        NativeMethods.PostMessageW(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);
        NativeMethods.DestroyMenu(menu);

        var action = cmd switch
        {
            1 => "toggleOverlay",
            2 => "daily",
            3 => "work",
            4 => "settings",
            6 => "togglePalette",
            5 => "exit",
            _ => "",
        };
        if (action.Length > 0)
        {
            _dispatch(() => _onMenu(action));
        }
    }

    private IntPtr LoadTrayIcon(out bool owned)
    {
        owned = false;
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Mochi.ico");
            if (File.Exists(iconPath))
            {
                var width = Math.Max(16, NativeMethods.GetSystemMetrics(NativeMethods.SmCxSmIcon));
                var height = Math.Max(16, NativeMethods.GetSystemMetrics(NativeMethods.SmCySmIcon));
                var icon = NativeMethods.LoadImageW(IntPtr.Zero, iconPath, NativeMethods.ImageIcon, width, height, NativeMethods.LrLoadFromFile);
                if (icon != IntPtr.Zero)
                {
                    owned = true;
                    return icon;
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "加载托盘图标失败，回退默认图标。");
        }

        return NativeMethods.LoadIconW(IntPtr.Zero, new IntPtr(NativeMethods.IdiApplication));
    }
}
