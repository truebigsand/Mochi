using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Mochi.Core.Security;

public sealed class PathPolicy
{
    private static readonly HashSet<string> PathToolNames = new(StringComparer.Ordinal)
    {
        "list_dir", "glob", "grep", "read_file", "write_file", "replace_in_file", "delete_path", "move_path",
    };

    public PathPolicy(string workingRoot, IEnumerable<string>? whitelistRoots = null)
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

    public static bool IsPathSensitiveTool(string toolName) => PathToolNames.Contains(toolName);

    public string Resolve(string? path)
    {
        var raw = string.IsNullOrWhiteSpace(path) ? "." : path.Trim();
        raw = Environment.ExpandEnvironmentVariables(raw);
        var combined = Path.IsPathRooted(raw) ? raw : Path.Combine(WorkingRoot, raw);
        var full = Path.GetFullPath(combined);
        return ResolveRealPath(full, depth: 0);
    }

    public bool IsInsideAllowedRoots(string? path)
    {
        try
        {
            var resolved = Resolve(path);
            return AllowedRoots.Any(root => IsWithin(resolved, root));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public static bool IsWithin(string path, string root)
    {
        var fullPath = Path.GetFullPath(path);
        var fullRoot = Path.GetFullPath(root);
        var trimmedPath = Path.TrimEndingDirectorySeparator(fullPath);
        var trimmedRoot = Path.TrimEndingDirectorySeparator(fullRoot);
        if (string.Equals(trimmedPath, trimmedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = trimmedRoot.EndsWith(Path.DirectorySeparatorChar) ? trimmedRoot : trimmedRoot + Path.DirectorySeparatorChar;
        return trimmedPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<string> ExtractPaths(string toolName, IDictionary<string, object?>? arguments)
    {
        var paths = new List<string>();
        switch (toolName)
        {
            case "move_path":
                AddArgument("from", null);
                AddArgument("to", null);
                break;
            case "list_dir":
            case "glob":
            case "grep":
            case "read_file":
                AddArgument("path", ".");
                break;
            case "write_file":
            case "replace_in_file":
            case "delete_path":
                AddArgument("path", null);
                break;
        }

        return paths;

        void AddArgument(string name, string? fallback)
        {
            var value = GetArgument(arguments, name);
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
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            _ => value.ToString(),
        };
    }

    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim()));
        return ResolveRealPath(full, depth: 0);
    }

    private static string ResolveRealPath(string fullPath, int depth)
    {
        if (depth > 32)
        {
            throw new IOException("路径符号链接嵌套过深。");
        }

        // 先检测当前节点本身是否为符号链接/挂载点（包含目标不存在的断链）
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
            var finalPath = TryGetFinalPath(fullPath);
            if (finalPath is not null)
            {
                return finalPath;
            }

            // 存在但无法通过句柄解析最终路径时按不安全处理（fail-closed）
            throw new UnauthorizedAccessException("无法解析路径的真实位置。");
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
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException or PathTooLongException or ArgumentException or NotSupportedException)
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
            // 属于 reparse point 但无法读取目标：返回 true + targetPath=null 触发 fail-closed
            return true;
        }

        // 其他无法解析目标的 reparse point（如未知标签）：同样 fail-closed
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

        if (result.StartsWith("\\\\?\\", StringComparison.Ordinal))
        {
            return result[4..];
        }

        return result;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle hFile, StringBuilder lpszFilePath, uint cchFilePath, uint dwFlags);
}
