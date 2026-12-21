using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Mochi.Core.Security;

public sealed class PathGuard
{
    private static readonly HashSet<string> PathSensitiveTools = new(StringComparer.Ordinal)
    {
        "list_dir", "glob", "grep", "read_file", "write_file", "replace_in_file", "delete_path", "move_path",
    };

    public PathGuard(string workingRoot, IEnumerable<string>? whitelistRoots = null, IEnumerable<string>? readOnlyFiles = null)
    {
        WorkingRoot = Normalize(workingRoot);
        var roots = new List<string> { WorkingRoot };
        foreach (var root in whitelistRoots ?? [])
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var normalized = Normalize(root);
            if (!roots.Any(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
            {
                roots.Add(normalized);
            }
        }

        var roFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in readOnlyFiles ?? [])
        {
            if (string.IsNullOrWhiteSpace(file))
            {
                continue;
            }

            try
            {
                roFiles.Add(Normalize(file));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UnauthorizedAccessException or IOException)
            {
            }
        }

        AllowedRoots = roots;
        ReadOnlyFiles = roFiles.ToList();
    }

    public string WorkingRoot { get; }
    public IReadOnlyList<string> AllowedRoots { get; }
    public IReadOnlyList<string> ReadOnlyFiles { get; }

    public static bool IsPathSensitiveTool(string toolName) => PathSensitiveTools.Contains(toolName);

    public string Resolve(string? path)
    {
        var raw = string.IsNullOrWhiteSpace(path) ? "." : path.Trim();
        raw = Environment.ExpandEnvironmentVariables(raw);
        var combined = Path.IsPathRooted(raw) ? raw : Path.Combine(WorkingRoot, raw);
        var full = Path.GetFullPath(combined);
        return ResolveRealPath(full, 0);
    }

    public bool IsInsideAllowedRoots(string? path)
    {
        try
        {
            var resolved = Resolve(path);
            return AllowedRoots.Any(root => IsWithin(resolved, root));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public bool IsAllowedForTool(string toolName, string? path)
    {
        if (IsInsideAllowedRoots(path))
        {
            return true;
        }

        if (!string.Equals(toolName, "read_file", StringComparison.Ordinal) || ReadOnlyFiles.Count == 0)
        {
            return false;
        }

        try
        {
            var resolved = Resolve(path);
            return ReadOnlyFiles.Any(file => string.Equals(resolved, file, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public static bool IsWithin(string path, string root)
    {
        var trimmedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var trimmedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (string.Equals(trimmedPath, trimmedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = trimmedRoot.EndsWith(Path.DirectorySeparatorChar) ? trimmedRoot : trimmedRoot + Path.DirectorySeparatorChar;
        return trimmedPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsDiskRoot(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        return !string.IsNullOrEmpty(root)
            && string.Equals(Path.TrimEndingDirectorySeparator(full), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<string> ExtractPaths(string toolName, IDictionary<string, object?>? arguments)
    {
        var paths = new List<string>();
        switch (toolName)
        {
            case "move_path":
                Add("from", null);
                Add("to", null);
                break;
            case "list_dir":
            case "glob":
            case "grep":
            case "read_file":
                Add("path", ".");
                break;
            case "write_file":
            case "replace_in_file":
            case "delete_path":
                Add("path", null);
                break;
        }

        return paths;

        void Add(string key, string? fallback)
        {
            var value = GetArgument(arguments, key);
            if (string.IsNullOrWhiteSpace(value))
            {
                value = fallback;
            }

            if (!string.IsNullOrWhiteSpace(value))
            {
                paths.Add(value);
            }
        }
    }

    public static string? GetArgument(IDictionary<string, object?>? arguments, string name)
    {
        if (arguments is null || !arguments.TryGetValue(name, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            string text => text,
            JsonElement { ValueKind: JsonValueKind.String } el => el.GetString(),
            _ => value.ToString(),
        };
    }

    public static string Normalize(string path)
        => ResolveRealPath(Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim())), 0);

    private static string ResolveRealPath(string fullPath, int depth)
    {
        if (depth > 32)
        {
            throw new IOException("路径符号链接嵌套过深。");
        }

        if (TryResolveLinkEntry(fullPath, out var linkTarget))
        {
            if (linkTarget is null)
            {
                throw new UnauthorizedAccessException("无法解析符号链接目标。");
            }

            return ResolveRealPath(Path.GetFullPath(linkTarget), depth + 1);
        }

        if (File.Exists(fullPath) || Directory.Exists(fullPath))
        {
            return TryGetFinalPath(fullPath) ?? throw new UnauthorizedAccessException("无法解析路径真实位置。");
        }

        var parent = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(parent) || string.Equals(parent, fullPath, StringComparison.OrdinalIgnoreCase))
        {
            return fullPath;
        }

        var resolvedParent = ResolveRealPath(parent, depth + 1);
        var name = Path.GetFileName(fullPath);
        return string.IsNullOrEmpty(name) ? resolvedParent : Path.Combine(resolvedParent, name);
    }

    private static bool TryResolveLinkEntry(string fullPath, out string? targetPath)
    {
        targetPath = null;
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(fullPath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or PathTooLongException or ArgumentException or NotSupportedException)
        {
            return false;
        }

        if ((attributes & FileAttributes.ReparsePoint) == 0)
        {
            return false;
        }

        if (!IsLinkReparsePoint(fullPath))
        {
            return false;
        }

        try
        {
            FileSystemInfo info = (attributes & FileAttributes.Directory) != 0
                ? new DirectoryInfo(fullPath)
                : new FileInfo(fullPath);
            var resolved = info.ResolveLinkTarget(returnFinalTarget: true);
            if (resolved is not null)
            {
                targetPath = resolved.FullName;
                return true;
            }

            if (!string.IsNullOrWhiteSpace(info.LinkTarget))
            {
                var parent = Path.GetDirectoryName(fullPath) ?? fullPath;
                targetPath = Path.IsPathRooted(info.LinkTarget)
                    ? Path.GetFullPath(info.LinkTarget)
                    : Path.GetFullPath(Path.Combine(parent, info.LinkTarget));
                return true;
            }
        }
        catch (Exception)
        {
            return true;
        }

        return true;
    }

    private static string? TryGetFinalPath(string path)
    {
        using var handle = CreateFileW(path, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            return null;
        }

        var buffer = new StringBuilder(1024);
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        if (length >= buffer.Capacity)
        {
            buffer.EnsureCapacity((int)length + 1);
            length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        }

        if (length == 0 || length >= buffer.Capacity)
        {
            return null;
        }

        var result = buffer.ToString(0, (int)length);
        if (result.StartsWith("\\\\?\\UNC\\", StringComparison.OrdinalIgnoreCase))
        {
            return "\\\\" + result[8..];
        }

        return result.StartsWith("\\\\?\\", StringComparison.Ordinal) ? result[4..] : result;
    }

    internal static bool IsLinkReparsePoint(string fullPath)
    {
        var queryPath = Path.TrimEndingDirectorySeparator(fullPath);
        if (string.IsNullOrEmpty(queryPath) || IsDiskRoot(fullPath))
        {
            return false;
        }

        var handle = FindFirstFileW(queryPath, out var data);
        if (handle == new IntPtr(-1))
        {
            return false;
        }

        try
        {
            if ((data.dwFileAttributes & (uint)FileAttributes.ReparsePoint) == 0)
            {
                return false;
            }

            return data.dwReserved0 is IoReparseTagMountPoint or IoReparseTagSymlink;
        }
        finally
        {
            FindClose(handle);
        }
    }

    private const uint IoReparseTagMountPoint = 0xA0000003;
    private const uint IoReparseTagSymlink = 0xA000000C;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Win32FindDataW
    {
        public uint dwFileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint dwReserved0;
        public uint dwReserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string cFileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string cAlternateFileName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFileW(string lpFileName, out Win32FindDataW lpFindFileData);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FindClose(IntPtr hFindFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle hFile, StringBuilder lpszFilePath, uint cchFilePath, uint dwFlags);
}
