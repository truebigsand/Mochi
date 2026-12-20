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

    public PathGuard(string workingRoot, IEnumerable<string>? whitelistRoots = null)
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

        AllowedRoots = roots;
        WhitelistRoots = roots.Skip(1).ToList();
    }

    public string WorkingRoot { get; }
    public IReadOnlyList<string> AllowedRoots { get; }
    public IReadOnlyList<string> WhitelistRoots { get; }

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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle hFile, StringBuilder lpszFilePath, uint cchFilePath, uint dwFlags);
}
