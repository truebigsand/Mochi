using System.ComponentModel;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Security;

namespace Mochi.Core.Tools;

public sealed class FileToolSet(AgentBuildContext context)
{
    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase) { ".git", "node_modules" };
    private static readonly RegexOptions RegexFlags = RegexOptions.CultureInvariant;
    private readonly PathPolicy _policy = context.PathPolicy;

    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return Create(nameof(ListDir), "list_dir", "列出目录内容（允许根内自动，根外询问）");
        yield return Create(nameof(Glob), "glob", "按通配符递归查找文件（如 **/*.cs、src/*.json）");
        yield return Create(nameof(Grep), "grep", "在文本文件中按正则表达式逐行搜索");
        yield return Create(nameof(ReadFile), "read_file", "读取文本文件，带行号与分段");
        yield return Create(nameof(WriteFile), "write_file", "写入或覆盖文本文件（需要审批）");
        yield return Create(nameof(ReplaceInFile), "replace_in_file", "精确替换文件中的文本（需要审批）");
        yield return Create(nameof(DeletePath), "delete_path", "删除文件或目录（需要审批）");
        yield return Create(nameof(MovePath), "move_path", "移动或重命名文件/目录（需要审批）");
    }

    private AIFunction Create(string methodName, string toolName, string description)
        => AIFunctionFactory.Create(typeof(FileToolSet).GetMethod(methodName)!, this, toolName, description);

    public string ListDir([Description("目录路径，默认当前工作区根")] string path = ".")
    {
        try
        {
            var full = _policy.Resolve(path);
            if (File.Exists(full))
            {
                return "该路径是文件，不是目录：" + full;
            }

            if (!Directory.Exists(full))
            {
                return "错误：目录不存在：" + full;
            }

            var entries = Directory.EnumerateFileSystemEntries(full)
                .Select(entry => new { Path = entry, IsDirectory = Directory.Exists(entry) })
                .OrderByDescending(entry => entry.IsDirectory)
                .ThenBy(entry => Path.GetFileName(entry.Path), StringComparer.OrdinalIgnoreCase)
                .Take(301)
                .ToList();
            var builder = new StringBuilder();
            builder.AppendLine("目录：" + full);
            var shown = 0;
            foreach (var entry in entries)
            {
                if (entry.IsDirectory)
                {
                    builder.AppendLine("[目录] " + Path.GetFileName(entry.Path) + "/");
                }
                else
                {
                    var info = new FileInfo(entry.Path);
                    builder.AppendLine($"[文件] {Path.GetFileName(entry.Path)} ({info.Length} 字节)");
                }

                shown++;
                if (shown >= 200)
                {
                    builder.AppendLine("……（条目较多，已截断）");
                    break;
                }
            }

            if (shown == 0)
            {
                builder.AppendLine("（空目录）");
            }

            return builder.ToString().TrimEnd();
        }
        catch (Exception exception)
        {
            return "错误：" + exception.Message;
        }
    }

    public string Glob([Description("通配符模式，支持 *、**、?，例如 **/*.cs")] string pattern, [Description("搜索起始目录")] string path = ".")
    {
        try
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                return "错误：模式不能为空。";
            }

            var root = _policy.Resolve(path);
            if (!Directory.Exists(root))
            {
                return "错误：目录不存在：" + root;
            }

            var normalized = pattern.Trim().Replace('\\', '/');
            var hasSlash = normalized.Contains('/');
            var regex = GlobToRegex(normalized);
            var results = new List<string>();
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            foreach (var file in Directory.EnumerateFiles(root, "*", options))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (HasSkippedSegment(relative))
                {
                    continue;
                }

                var candidate = hasSlash ? relative : Path.GetFileName(file);
                if (!regex.IsMatch(candidate))
                {
                    continue;
                }

                results.Add(relative);
                if (results.Count >= 201)
                {
                    break;
                }
            }

            if (results.Count == 0)
            {
                return "没有匹配的文件。";
            }

            var shown = results.Take(200).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
            var builder = new StringBuilder();
            builder.AppendLine($"目录：{root}，模式：{pattern}");
            foreach (var item in shown)
            {
                builder.AppendLine(item);
            }

            if (results.Count > 200)
            {
                builder.AppendLine("……（匹配过多，已截断）");
            }

            return builder.ToString().TrimEnd();
        }
        catch (Exception exception)
        {
            return "错误：" + exception.Message;
        }
    }

    public string Grep([Description("正则表达式")] string pattern, [Description("搜索起始目录")] string path = ".", [Description("文件名过滤通配符，例如 *.cs；留空搜索全部文本文件")] string include = "")
    {
        try
        {
            if (string.IsNullOrEmpty(pattern))
            {
                return "错误：搜索模式不能为空。";
            }

            var root = _policy.Resolve(path);
            if (!Directory.Exists(root))
            {
                return "错误：目录不存在：" + root;
            }

            Regex regex;
            try
            {
                regex = new Regex(pattern, RegexFlags);
            }
            catch (ArgumentException exception)
            {
                return "错误：正则表达式无效：" + exception.Message;
            }

            Regex? includeRegex = null;
            var includeHasSlash = false;
            if (!string.IsNullOrWhiteSpace(include))
            {
                var normalizedInclude = include.Trim().Replace('\\', '/');
                includeHasSlash = normalizedInclude.Contains('/');
                includeRegex = GlobToRegex(normalizedInclude);
            }

            var builder = new StringBuilder();
            builder.AppendLine($"目录：{root}，模式：{pattern}");
            var matches = 0;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            foreach (var file in Directory.EnumerateFiles(root, "*", options))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (HasSkippedSegment(relative))
                {
                    continue;
                }

                if (includeRegex is not null && !includeRegex.IsMatch(includeHasSlash ? relative : Path.GetFileName(file)))
                {
                    continue;
                }

                var info = new FileInfo(file);
                if (info.Length > 1_000_000 || IsBinary(file))
                {
                    continue;
                }

                var lineNumber = 0;
                foreach (var line in File.ReadLines(file))
                {
                    lineNumber++;
                    if (!regex.IsMatch(line))
                    {
                        continue;
                    }

                    var trimmed = line.Length <= 300 ? line : line[..300] + "…";
                    builder.AppendLine($"{relative}:{lineNumber}: {trimmed}");
                    matches++;
                    if (matches >= 100)
                    {
                        break;
                    }
                }

                if (matches >= 100)
                {
                    break;
                }
            }

            if (matches == 0)
            {
                return "没有匹配。";
            }

            if (matches >= 100)
            {
                builder.AppendLine("……（匹配过多，已截断到 100 条）");
            }

            return builder.ToString().TrimEnd();
        }
        catch (Exception exception)
        {
            return "错误：" + exception.Message;
        }
    }

    public string ReadFile([Description("文件路径")] string path, [Description("起始行号，从 1 开始")] int offset = 1, [Description("最多读取行数，1-2000")] int limit = 400)
    {
        try
        {
            var full = _policy.Resolve(path);
            if (Directory.Exists(full))
            {
                return "错误：该路径是目录。";
            }

            if (!File.Exists(full))
            {
                return "错误：文件不存在：" + full;
            }

            var info = new FileInfo(full);
            if (info.Length > 5_000_000)
            {
                return $"错误：文件过大（{info.Length} 字节），无法直接读取。";
            }

            if (IsBinary(full))
            {
                return $"错误：这是二进制文件（{info.Length} 字节），无法按文本读取。";
            }

            var text = File.ReadAllText(full);
            var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
            if (lines.Length > 1 && lines[^1].Length == 0)
            {
                lines = lines[..^1];
            }

            offset = Math.Max(1, offset);
            limit = Math.Clamp(limit, 1, 2000);
            if (offset > lines.Length)
            {
                return $"文件共 {lines.Length} 行，offset 超过总行数。";
            }

            var end = Math.Min(lines.Length, offset + limit - 1);
            var builder = new StringBuilder();
            builder.AppendLine($"文件：{full}（共 {lines.Length} 行，显示第 {offset}-{end} 行）");
            for (var index = offset - 1; index < end; index++)
            {
                var line = lines[index].Length <= 2000 ? lines[index] : lines[index][..2000] + "…";
                builder.AppendLine($"{index + 1,5}: {line}");
            }

            if (end < lines.Length)
            {
                builder.AppendLine($"……还有 {lines.Length - end} 行，可用 offset={end + 1} 继续读取。");
            }

            return builder.ToString().TrimEnd();
        }
        catch (Exception exception)
        {
            return "错误：" + exception.Message;
        }
    }

    public string WriteFile([Description("文件路径")] string path, [Description("完整的新文本内容")] string content)
    {
        try
        {
            var full = _policy.Resolve(path);
            if (Directory.Exists(full))
            {
                return "错误：该路径是目录。";
            }

            var parent = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            var bytes = new UTF8Encoding(false).GetBytes(content);
            File.WriteAllBytes(full, bytes);
            return $"已写入 {full}（{bytes.Length} 字节）。";
        }
        catch (Exception exception)
        {
            return "错误：" + exception.Message;
        }
    }

    public string ReplaceInFile([Description("文件路径")] string path, [Description("要被替换的原文本，必须精确匹配")] string oldText, [Description("替换后的新文本")] string newText, [Description("为 true 时替换全部匹配；默认只允许唯一匹配")] bool replaceAll = false)
    {
        try
        {
            if (string.IsNullOrEmpty(oldText))
            {
                return "错误：oldText 不能为空。";
            }

            var full = _policy.Resolve(path);
            if (!File.Exists(full))
            {
                return "错误：文件不存在：" + full;
            }

            if (IsBinary(full))
            {
                return "错误：二进制文件不支持文本替换。";
            }

            var text = File.ReadAllText(full);
            var first = text.IndexOf(oldText, StringComparison.Ordinal);
            if (first < 0)
            {
                return "错误：文件中没有找到要替换的文本。";
            }

            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(oldText, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += oldText.Length;
            }

            if (count > 1 && !replaceAll)
            {
                return $"错误：找到 {count} 处匹配，请提供更多上下文，或设置 replaceAll=true。";
            }

            var updated = replaceAll
                ? text.Replace(oldText, newText, StringComparison.Ordinal)
                : text[..first] + newText + text[(first + oldText.Length)..];
            File.WriteAllText(full, updated, new UTF8Encoding(false));
            return $"已替换 {count} 处，文件：{full}";
        }
        catch (Exception exception)
        {
            return "错误：" + exception.Message;
        }
    }

    public string DeletePath([Description("要删除的文件或目录路径")] string path)
    {
        try
        {
            var full = _policy.Resolve(path);
            if (IsProtectedRoot(full))
            {
                return "错误：不能删除工作区根目录、白名单根目录或它们的上级目录。";
            }

            if (File.Exists(full))
            {
                File.Delete(full);
                return "已删除文件：" + full;
            }

            if (Directory.Exists(full))
            {
                Directory.Delete(full, recursive: true);
                return "已删除目录：" + full;
            }

            return "错误：路径不存在：" + full;
        }
        catch (Exception exception)
        {
            return "错误：" + exception.Message;
        }
    }

    public string MovePath([Description("源文件或目录路径")] string from, [Description("目标路径")] string to)
    {
        try
        {
            var fullFrom = _policy.Resolve(from);
            var fullTo = _policy.Resolve(to);
            if (IsProtectedRoot(fullFrom))
            {
                return "错误：不能移动工作区根目录、白名单根目录或它们的上级目录。";
            }

            if (!File.Exists(fullFrom) && !Directory.Exists(fullFrom))
            {
                return "错误：源路径不存在：" + fullFrom;
            }

            if (File.Exists(fullTo) || Directory.Exists(fullTo))
            {
                return "错误：目标路径已存在：" + fullTo;
            }

            var parent = Path.GetDirectoryName(fullTo);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            if (Directory.Exists(fullFrom))
            {
                Directory.Move(fullFrom, fullTo);
            }
            else
            {
                File.Move(fullFrom, fullTo);
            }

            return $"已移动：{fullFrom} → {fullTo}";
        }
        catch (Exception exception)
        {
            return "错误：" + exception.Message;
        }
    }

    private bool IsProtectedRoot(string full)
    {
        var rootOfPath = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(rootOfPath) && string.Equals(Path.TrimEndingDirectorySeparator(full), Path.TrimEndingDirectorySeparator(rootOfPath), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return _policy.AllowedRoots.Any(root => PathPolicy.IsWithin(root, full));
    }

    private static bool HasSkippedSegment(string relativePath)
        => relativePath.Split('/').Any(segment => SkippedDirectories.Contains(segment));

    private static bool IsBinary(string path)
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[4096];
        var read = stream.Read(buffer, 0, buffer.Length);
        for (var index = 0; index < read; index++)
        {
            if (buffer[index] == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static Regex GlobToRegex(string pattern)
    {
        var normalized = pattern.Trim().Replace('\\', '/');
        if (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        var escaped = Regex.Escape(normalized)
            .Replace("\\*\\*/", "(?:.*/)?")
            .Replace("\\*\\*", ".*")
            .Replace("\\*", "[^/]*")
            .Replace("\\?", "[^/]");
        return new Regex("^" + escaped + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}