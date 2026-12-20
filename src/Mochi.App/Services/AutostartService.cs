using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Mochi.App.Services;

public static class AutostartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Mochi";
    private const int AppModelErrorNoPackage = 15700;

    public static bool IsPackaged()
    {
        uint length = 0;
        var result = GetCurrentPackageFullName(ref length, null);
        return result != AppModelErrorNoPackage;
    }

    public static bool IsEnabled()
    {
        if (IsPackaged())
        {
            return false;
        }

        var configured = ReadConfiguredPath();
        var current = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(configured) || string.IsNullOrWhiteSpace(current))
        {
            return false;
        }

        return string.Equals(NormalizePath(configured), NormalizePath(current), StringComparison.OrdinalIgnoreCase);
    }

    public static string? GetStaleConfiguredPath()
    {
        if (IsPackaged())
        {
            return null;
        }

        var configured = ReadConfiguredPath();
        var current = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(configured) || string.IsNullOrWhiteSpace(current))
        {
            return null;
        }

        return string.Equals(NormalizePath(configured), NormalizePath(current), StringComparison.OrdinalIgnoreCase)
            ? null
            : configured;
    }

    public static void SetEnabled(bool enabled)
    {
        if (IsPackaged())
        {
            throw new InvalidOperationException("MSIX 安装版本不支持写入注册表启动项，请在系统「设置 → 应用 → 启动」中管理。");
        }

        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath) ?? throw new InvalidOperationException("无法打开当前用户的启动项注册表");
        if (enabled)
        {
            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable))
            {
                throw new InvalidOperationException("无法确定程序路径");
            }

            key.SetValue(ValueName, $"\"{executable}\"");
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    private static string? ReadConfiguredPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            if (key?.GetValue(ValueName) is not string raw || string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            return raw.Trim().Trim('"');
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim().Trim('"'));
        }
        catch (Exception)
        {
            return path.Trim().Trim('"');
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, char[]? packageFullName);
}
