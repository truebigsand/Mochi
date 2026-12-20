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
    private const long MaxTextFileBytes = 5_000_000;
    private const long MaxGrepFileBytes = 1_000_000;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);
    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "bin", "obj",
    };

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
                .Take(201)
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
                    try
                    {
                        var info = new FileInfo(entry.Path);
                        builder.AppendLine($"[文件] {Path.GetFileName(entry.Path)} ({info.Length} 字节)");
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        builder.AppendLine($"[文件] {Path.GetFileName(entry.Path)} (无法读取属性)");
                    }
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
            foreach (var file in EnumerateWorkspaceFiles(root))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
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
        catch (RegexMatchTimeoutException)
        {
            return "错误：通配符匹配超时。";
        }
        catch (Exception exception)
        {
            return "错误：" + exception.Message;
        }
    }

    public string Grep([Description("正则表达式")] string pattern, [Description("搜索起始目录")] string path = ".", [Description("文件名过滤通配符，例如 *.cs；留空搜索全部文本文件")] string include = "", CancellationToken cancellationToken = default)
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
                regex = new Regex(pattern, RegexOptions.CultureInvariant, RegexTimeout);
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
            foreach (var file in EnumerateWorkspaceFiles(root))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (includeRegex is not null && !includeRegex.IsMatch(includeHasSlash ? relative : Path.GetFileName(file)))
                {
                    continue;
                }

                try
                {
                    var info = new FileInfo(file);
                    if (info.Length > MaxGrepFileBytes || IsBinary(file))
                    {
                        continue;
                    }

                    var lineNumber = 0;
                    foreach (var line in File.ReadLines(file))
                    {
                        lineNumber++;
                        if (lineNumber % 256 == 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                        }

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
                }
                catch (RegexMatchTimeoutException)
                {
                    return "错误：正则搜索超时，请简化模式。";
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    continue;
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
        catch (OperationCanceledException)
        {
            return "错误：搜索已取消。";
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
            if (info.Length > MaxTextFileBytes)
            {
                return $"错误：文件过大（{info.Length} 字节），无法直接读取。";
            }

            if (IsBinary(full))
            {
                return $"错误：这是二进制文件（{info.Length} 字节），无法按文本读取。";
            }

            offset = Math.Max(1, offset);
            limit = Math.Clamp(limit, 1, 2000);
            var end = offset + limit - 1;
            var totalLines = 0;
            var selected = new List<(int Number, string Text)>();
            foreach (var line in File.ReadLines(full))
            {
                totalLines++;
                if (totalLines >= offset && totalLines <= end)
                {
                    var clipped = line.Length <= 2000 ? line : line[..2000] + "…";
                    selected.Add((totalLines, clipped));
                }
            }

            if (totalLines == 0)
            {
                return $"文件：{full}（空文件）";
            }

            if (offset > totalLines)
            {
                return $"文件共 {totalLines} 行，offset 超过总行数。";
            }

            var actualEnd = Math.Min(totalLines, end);
            var builder = new StringBuilder();
            builder.AppendLine($"文件：{full}（共 {totalLines} 行，显示第 {offset}-{actualEnd} 行）");
            foreach (var (number, line) in selected)
            {
                builder.AppendLine($"{number,5}: {line}");
            }

            if (actualEnd < totalLines)
            {
                builder.AppendLine($"……还有 {totalLines - actualEnd} 行，可用 offset={actualEnd + 1} 继续读取。");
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
            WriteAllBytesAtomic(full, bytes);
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

            var info = new FileInfo(full);
            if (info.Length > MaxTextFileBytes)
            {
                return $"错误：文件过大（{info.Length} 字节），不支持直接文本替换。";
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
            WriteAllBytesAtomic(full, new UTF8Encoding(false).GetBytes(updated));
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

    private static IEnumerable<string> EnumerateWorkspaceFiles(string root)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        var enumerable = new FileSystemEnumerable<string>(
            root,
            (ref FileSystemEntry entry) => entry.ToFullPath(),
            options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory,
            ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                (entry.Attributes & FileAttributes.ReparsePoint) == 0
                && !SkippedDirectories.Contains(entry.FileName.ToString()),
        };
        return enumerable;
    }

    private static void WriteAllBytesAtomic(string fullPath, byte[] bytes)
    {
        var tempPath = fullPath + ".mochi-tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(tempPath, bytes);
            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
            }

            throw;
        }
    }

    private static bool IsBinary(string path)
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[4096];
        var read = stream.Read(buffer, 0, buffer.Length);
        if (HasUnicodeBom(buffer, read))
        {
            return false;
        }

        for (var index = 0; index < read; index++)
        {
            if (buffer[index] == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasUnicodeBom(byte[] buffer, int length)
    {
        if (length >= 4 && buffer[0] == 0xFF && buffer[1] == 0xFE && buffer[2] == 0x00 && buffer[3] == 0x00)
        {
            return true; // UTF-32 LE
        }

        if (length >= 4 && buffer[0] == 0x00 && buffer[1] == 0x00 && buffer[2] == 0xFE && buffer[3] == 0xFF)
        {
            return true; // UTF-32 BE
        }

        if (length >= 2 && ((buffer[0] == 0xFF && buffer[1] == 0xFE) || (buffer[0] == 0xFE && buffer[1] == 0xFF)))
        {
            return true; // UTF-16 LE / BE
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
        return new Regex("^" + escaped + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
    }
}
