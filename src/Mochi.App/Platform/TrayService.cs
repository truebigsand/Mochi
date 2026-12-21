using System.Runtime.InteropServices;

namespace Mochi.App.Platform;

public sealed class TrayService : IDisposable
{
    private const uint WmApp = 0x8000;
    private const uint TrayCallbackMessage = WmApp + 1;
    private const uint WmHotKey = 0x0312;
    private const uint TrayIconId = 1;
    private const int HotKeyId = 1;
    private const uint NifMessage = 0x1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;
    private const uint NimAdd = 0;
    private const uint NimDelete = 2;
    private const uint MfString = 0;
    private const uint MfSeparator = 0x800;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmReturnCmd = 0x0100;
    private const uint WmLeftButtonUp = 0x0202;
    private const uint WmRightButtonUp = 0x0205;
    private const uint ModNoRepeat = 0x4000;
    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x10;
    private const int SmCxSmIcon = 49;
    private const int SmCySmIcon = 50;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private readonly WndProcDelegate _wndProc;
    private readonly Action _onLeftClick;
    private readonly Action _onHotkey;
    private readonly Action<string> _onMenu;
    private readonly Action<Action> _dispatch;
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
        uint hotkeyVirtualKey = 0x4D)
    {
        _onLeftClick = onLeftClick;
        _onHotkey = onHotkey;
        _onMenu = onMenu;
        _dispatch = dispatch;
        _hotkeyModifiers = hotkeyModifiers;
        _hotkeyVirtualKey = hotkeyVirtualKey;
        _wndProc = WindowProc;
        _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");
        _instance = GetModuleHandleW(null);

        var windowClass = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = _wndProc,
            hInstance = _instance,
            lpszClassName = _className,
        };
        if (RegisterClassExW(ref windowClass) != 0)
        {
            _classRegistered = true;
        }

        _hwnd = CreateWindowExW(0, _className, "MochiTray", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, _instance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            if (_classRegistered)
            {
                UnregisterClassW(_className, _instance);
                _classRegistered = false;
            }

            throw new InvalidOperationException("无法创建托盘消息窗口。");
        }

        _trayIcon = LoadTrayIcon(out _ownsTrayIcon);
        AddTrayIcon();
        HotkeyRegistered = RegisterHotKey(_hwnd, HotKeyId, _hotkeyModifiers | ModNoRepeat, _hotkeyVirtualKey);
    }

    ~TrayService()
    {
        if (_ownsTrayIcon && _trayIcon != IntPtr.Zero)
        {
            DestroyIcon(_trayIcon);
            _trayIcon = IntPtr.Zero;
        }
    }

    public bool HotkeyRegistered { get; private set; }

    public bool UpdateHotkey(uint modifiers, uint virtualKey)
    {
        if (_hwnd == IntPtr.Zero)
        {
            return false;
        }

        var oldModifiers = _hotkeyModifiers;
        var oldKey = _hotkeyVirtualKey;
        UnregisterHotKey(_hwnd, HotKeyId);
        if (RegisterHotKey(_hwnd, HotKeyId, modifiers | ModNoRepeat, virtualKey))
        {
            _hotkeyModifiers = modifiers;
            _hotkeyVirtualKey = virtualKey;
            HotkeyRegistered = true;
            return true;
        }

        HotkeyRegistered = RegisterHotKey(_hwnd, HotKeyId, oldModifiers | ModNoRepeat, oldKey);
        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        GC.SuppressFinalize(this);
        try
        {
            if (_hwnd != IntPtr.Zero)
            {
                var data = new NOTIFYICONDATAW
                {
                    cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
                    hWnd = _hwnd,
                    uID = TrayIconId,
                    szTip = "",
                    szInfo = "",
                    szInfoTitle = "",
                };
                Shell_NotifyIconW(NimDelete, ref data);
                UnregisterHotKey(_hwnd, HotKeyId);
                DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }

            if (_ownsTrayIcon && _trayIcon != IntPtr.Zero)
            {
                DestroyIcon(_trayIcon);
            }

            _trayIcon = IntPtr.Zero;
            _ownsTrayIcon = false;

            if (_classRegistered)
            {
                UnregisterClassW(_className, _instance);
                _classRegistered = false;
            }
        }
        catch (Exception)
        {
        }
    }

    private void AddTrayIcon()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = TrayCallbackMessage,
            hIcon = _trayIcon,
            szTip = "Mochi 麻薯（左键打开主窗口，右键菜单）",
            szInfo = "",
            szInfoTitle = "",
        };
        Shell_NotifyIconW(NimAdd, ref data);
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
                if (mouseMessage == WmLeftButtonUp)
                {
                    _dispatch(_onLeftClick);
                    return IntPtr.Zero;
                }

                if (mouseMessage == WmRightButtonUp)
                {
                    ShowMenu();
                    return IntPtr.Zero;
                }

                return IntPtr.Zero;
            }

            if (msg == WmHotKey && wParam.ToInt64() == HotKeyId)
            {
                _dispatch(_onHotkey);
                return IntPtr.Zero;
            }
        }
        catch (Exception)
        {
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        AppendMenuW(menu, MfString, (UIntPtr)1, "显示 / 隐藏悬浮窗");
        AppendMenuW(menu, MfString, (UIntPtr)2, "打开日常");
        AppendMenuW(menu, MfString, (UIntPtr)3, "打开工作");
        AppendMenuW(menu, MfString, (UIntPtr)4, "设置");
        AppendMenuW(menu, MfString, (UIntPtr)6, "切换配色主题");
        AppendMenuW(menu, MfSeparator, UIntPtr.Zero, null);
        AppendMenuW(menu, MfString, (UIntPtr)5, "退出 Mochi");

        GetCursorPos(out var point);
        SetForegroundWindow(_hwnd);
        var cmd = TrackPopupMenuEx(menu, TpmRightButton | TpmReturnCmd, point.X, point.Y, _hwnd, IntPtr.Zero);
        PostMessageW(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);
        DestroyMenu(menu);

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

    private static IntPtr LoadTrayIcon(out bool owned)
    {
        owned = false;
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Mochi.ico");
            if (File.Exists(iconPath))
            {
                var width = Math.Max(16, GetSystemMetrics(SmCxSmIcon));
                var height = Math.Max(16, GetSystemMetrics(SmCySmIcon));
                var icon = LoadImageW(IntPtr.Zero, iconPath, ImageIcon, width, height, LrLoadFromFile);
                if (icon != IntPtr.Zero)
                {
                    owned = true;
                    return icon;
                }
            }
        }
        catch (Exception)
        {
        }

        return LoadIconW(IntPtr.Zero, new IntPtr(32512));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        [MarshalAs(UnmanagedType.FunctionPtr)]
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImageW(IntPtr hInstance, string name, uint type, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
