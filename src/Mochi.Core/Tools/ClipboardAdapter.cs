using System.Runtime.InteropServices;

namespace Mochi.Core.Tools;

public sealed class ClipboardAdapter : IClipboardService
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;

    public string ReadText()
    {
        var opened = false;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (OpenClipboard(IntPtr.Zero))
            {
                opened = true;
                break;
            }

            Thread.Sleep(40);
        }

        if (!opened)
        {
            throw new InvalidOperationException("无法打开剪贴板。");
        }

        try
        {
            var handle = GetClipboardData(CfUnicodeText);
            if (handle == IntPtr.Zero)
            {
                return "";
            }

            var pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero)
            {
                return "";
            }

            try
            {
                return Marshal.PtrToStringUni(pointer) ?? "";
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    public void WriteText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = (text.Length + 1) * 2;
        var handle = GlobalAlloc(GmemMoveable, (UIntPtr)bytes);
        if (handle == IntPtr.Zero)
        {
            throw new OutOfMemoryException("无法分配剪贴板内存。");
        }

        var moved = false;
        try
        {
            var pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法锁定剪贴板内存。");
            }

            try
            {
                Marshal.Copy(text.ToCharArray(), 0, pointer, text.Length);
                Marshal.WriteInt16(pointer, text.Length * 2, 0);
            }
            finally
            {
                GlobalUnlock(handle);
            }

            for (var attempt = 0; attempt < 5; attempt++)
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        EmptyClipboard();
                        if (SetClipboardData(CfUnicodeText, handle) == IntPtr.Zero)
                        {
                            throw new InvalidOperationException("写入剪贴板数据失败。");
                        }

                        moved = true;
                    }
                    finally
                    {
                        CloseClipboard();
                    }

                    break;
                }

                Thread.Sleep(40);
            }

            if (!moved)
            {
                throw new InvalidOperationException("无法写入剪贴板。");
            }
        }
        finally
        {
            if (!moved)
            {
                GlobalFree(handle);
            }
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);
}
