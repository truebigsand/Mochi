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
        return ResolveRealPath(full);
    }

    public bool IsInsideAllowedRoots(string? path)
    {
        try
        {
            var resolved = Resolve(path);
            return AllowedRoots.Any(root => IsWithin(resolved, root));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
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
        return ResolveRealPath(full);
    }

    private static string ResolveRealPath(string fullPath)
    {
        if (File.Exists(fullPath) || Directory.Exists(fullPath))
        {
            return TryGetFinalPath(fullPath) ?? fullPath;
        }

        var parent = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(parent) || string.Equals(parent, fullPath, StringComparison.OrdinalIgnoreCase))
        {
            return fullPath;
        }

        var resolvedParent = ResolveRealPath(parent);
        var name = Path.GetFileName(fullPath);
        return string.IsNullOrEmpty(name) ? resolvedParent : Path.Combine(resolvedParent, name);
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
