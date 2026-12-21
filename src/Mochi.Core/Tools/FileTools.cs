using System.ComponentModel;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Mochi.Core.Security;
using Mochi.Core.Sessions;

namespace Mochi.Core.Tools;

public sealed class FileTools(AgentBuildContext context)
{
    private const long MaxTextFileBytes = 5_000_000;
    private const long MaxGrepFileBytes = 1_000_000;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);
    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "bin", "obj",
    };

    private readonly PathGuard _guard = context.PathGuard;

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
        => AIFunctionFactory.Create(typeof(FileTools).GetMethod(methodName)!, this, toolName, description);

    public string ListDir([Description("目录路径，默认当前工作区根")] string path = ".")
    {
        try
        {
            var full = _guard.Resolve(path);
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
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
        catch (Exception ex)
        {
            return "错误：" + ex.Message;
        }
    }

    public string Glob([Description("通配符模式，支持 *、**、?，例如 **/*.cs")] string pattern, [Description("搜索起始目录")] string path = ".", CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                return "错误：模式不能为空。";
            }

            var root = _guard.Resolve(path);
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
                cancellationToken.ThrowIfCancellationRequested();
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
        catch (Exception ex)
        {
            return "错误：" + ex.Message;
        }
    }

    public string Grep([Description("正则表达式")] string pattern, [Description("搜索起始目录")] string path = ".", [Description("文件名过滤通配符，例如 *.cs")] string include = "", CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrEmpty(pattern))
            {
                return "错误：搜索模式不能为空。";
            }

            var root = _guard.Resolve(path);
            if (!Directory.Exists(root))
            {
                return "错误：目录不存在：" + root;
            }

            var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            Regex? includeRegex = string.IsNullOrWhiteSpace(include) ? null : GlobToRegex(include.Trim().Replace('\\', '/'));
            var matches = new List<string>();

            foreach (var file in EnumerateWorkspaceFiles(root))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (includeRegex is not null && !includeRegex.IsMatch(Path.GetFileName(file)))
                {
                    continue;
                }

                FileInfo info;
                try
                {
                    info = new FileInfo(file);
                    if (info.Length > MaxGrepFileBytes || IsBinary(file))
                    {
                        continue;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                var lineNo = 0;
                try
                {
                    foreach (var line in File.ReadLines(file))
                    {
                        lineNo++;
                        if ((lineNo & 0x3FF) == 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                        }

                        if (regex.IsMatch(line))
                        {
                            matches.Add($"{relative}:{lineNo}: {ToolText.Truncate(line.Trim(), 240)}");
                            if (matches.Count >= 100)
                            {
                                break;
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RegexMatchTimeoutException)
                {
                    continue;
                }

                if (matches.Count >= 100)
                {
                    break;
                }
            }

            if (matches.Count == 0)
            {
                return "没有匹配行。";
            }

            var builder = new StringBuilder();
            foreach (var match in matches)
            {
                builder.AppendLine(match);
            }

            if (matches.Count >= 100)
            {
                builder.AppendLine("……（最多显示 100 条匹配）");
            }

            return builder.ToString().TrimEnd();
        }
        catch (ArgumentException ex)
        {
            return "错误：正则表达式无效：" + ex.Message;
        }
        catch (Exception ex)
        {
            return "错误：" + ex.Message;
        }
    }

    public string ReadFile([Description("文件路径")] string path, [Description("起始行号，从 1 开始")] int startLine = 1, [Description("最多读取行数")] int maxLines = 200)
    {
        try
        {
            var full = _guard.Resolve(path);
            if (!File.Exists(full))
            {
                return "错误：文件不存在：" + full;
            }

            var info = new FileInfo(full);
            if (info.Length > MaxTextFileBytes)
            {
                return $"错误：文件过大（{info.Length} 字节），请使用 grep 或命令行分段查看。";
            }

            if (IsBinary(full))
            {
                return "错误：目标为二进制文件，不支持文本读取。";
            }

            startLine = Math.Max(1, startLine);
            maxLines = Math.Clamp(maxLines, 1, 1000);
            var builder = new StringBuilder();
            var lineNumber = 0;
            var emitted = 0;
            var truncated = false;

            foreach (var line in File.ReadLines(full))
            {
                lineNumber++;
                if (lineNumber < startLine)
                {
                    continue;
                }

                if (emitted >= maxLines)
                {
                    truncated = true;
                    break;
                }

                builder.Append(lineNumber).Append(": ").AppendLine(line);
                emitted++;
            }

            if (emitted == 0)
            {
                return $"文件：{full}（第 {startLine} 行起无内容）";
            }

            var header = $"文件：{full}（第 {startLine}–{startLine + emitted - 1} 行）\n";
            var footer = truncated ? "\n……（后续行已截断）" : "";
            return ToolText.Truncate(header + builder.ToString().TrimEnd() + footer, 20_000);
        }
        catch (Exception ex)
        {
            return "错误：" + ex.Message;
        }
    }

    public string WriteFile([Description("文件路径")] string path, [Description("完整文件内容")] string content)
    {
        try
        {
            var full = _guard.Resolve(path);
            if (IsProtectedRoot(full))
            {
                return "错误：不能写入受保护的根目录。";
            }

            var parent = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content);
            WriteAllBytesAtomic(full, bytes);
            return $"已写入：{full}（{bytes.Length} 字节）";
        }
        catch (Exception ex)
        {
            return "错误：" + ex.Message;
        }
    }

    public string ReplaceInFile([Description("文件路径")] string path, [Description("待替换的原文")] string oldText, [Description("替换后的新文本")] string newText)
    {
        try
        {
            if (string.IsNullOrEmpty(oldText))
            {
                return "错误：oldText 不能为空。";
            }

            var full = _guard.Resolve(path);
            if (!File.Exists(full))
            {
                return "错误：文件不存在：" + full;
            }

            var info = new FileInfo(full);
            if (info.Length > MaxTextFileBytes || IsBinary(full))
            {
                return "错误：不支持替换超大文件或二进制文件。";
            }

            var encoding = DetectTextEncoding(full);
            var original = ReadTextWithExactEncoding(full, encoding);
            var index = original.IndexOf(oldText, StringComparison.Ordinal);
            if (index < 0)
            {
                return "错误：未找到匹配的原文片段。";
            }

            var second = original.IndexOf(oldText, index + oldText.Length, StringComparison.Ordinal);
            if (second >= 0)
            {
                return "错误：原文片段在文件中出现多次，请提供更多上下文以精确定位。";
            }

            var updated = original[..index] + newText + original[(index + oldText.Length)..];
            WriteAllBytesAtomic(full, EncodeWithExactPreamble(updated, encoding));
            return $"已更新：{full}";
        }
        catch (Exception ex)
        {
            return "错误：" + ex.Message;
        }
    }

    public string DeletePath([Description("要删除的文件或目录路径")] string path)
    {
        try
        {
            var full = _guard.Resolve(path);
            if (IsProtectedRoot(full))
            {
                return "错误：不能删除工作区根目录、白名单根目录或它们的上级目录。";
            }

            if (Directory.Exists(full))
            {
                Directory.Delete(full, recursive: true);
                return "已删除目录：" + full;
            }

            if (File.Exists(full))
            {
                File.Delete(full);
                return "已删除文件：" + full;
            }

            return "错误：路径不存在：" + full;
        }
        catch (Exception ex)
        {
            return "错误：" + ex.Message;
        }
    }

    public string MovePath([Description("源文件或目录路径")] string from, [Description("目标路径")] string to)
    {
        try
        {
            var fullFrom = _guard.Resolve(from);
            var fullTo = _guard.Resolve(to);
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
        catch (Exception ex)
        {
            return "错误：" + ex.Message;
        }
    }

    private bool IsProtectedRoot(string full)
    {
        if (PathGuard.IsDiskRoot(full))
        {
            return true;
        }

        return _guard.AllowedRoots.Any(root => PathGuard.IsWithin(root, full))
               || _guard.ReadOnlyFiles.Any(file => PathGuard.IsWithin(file, full));
    }

    private static IEnumerable<string> EnumerateWorkspaceFiles(string root)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = 0,
        };
        return new FileSystemEnumerable<string>(
            root,
            (ref FileSystemEntry entry) => entry.ToFullPath(),
            options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                !entry.IsDirectory
                && ((entry.Attributes & FileAttributes.ReparsePoint) == 0 || !PathGuard.IsLinkReparsePoint(entry.ToFullPath())),
            ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                !SkippedDirectories.Contains(entry.FileName.ToString())
                && ((entry.Attributes & FileAttributes.ReparsePoint) == 0 || !PathGuard.IsLinkReparsePoint(entry.ToFullPath())),
        };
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

        for (var i = 0; i < read; i++)
        {
            if (buffer[i] == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static Encoding DetectTextEncoding(string path)
    {
        Span<byte> bom = stackalloc byte[4];
        int read;
        using (var stream = File.OpenRead(path))
        {
            read = stream.Read(bom);
        }

        if (read >= 4 && bom[0] == 0xFF && bom[1] == 0xFE && bom[2] == 0x00 && bom[3] == 0x00)
        {
            return new UTF32Encoding(bigEndian: false, byteOrderMark: true);
        }

        if (read >= 4 && bom[0] == 0x00 && bom[1] == 0x00 && bom[2] == 0xFE && bom[3] == 0xFF)
        {
            return new UTF32Encoding(bigEndian: true, byteOrderMark: true);
        }

        if (read >= 3 && bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF)
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        }

        if (read >= 2 && bom[0] == 0xFF && bom[1] == 0xFE)
        {
            return new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        }

        if (read >= 2 && bom[0] == 0xFE && bom[1] == 0xFF)
        {
            return new UnicodeEncoding(bigEndian: true, byteOrderMark: true);
        }

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }

    private static string ReadTextWithExactEncoding(string path, Encoding encoding)
    {
        var bytes = File.ReadAllBytes(path);
        var preamble = encoding.GetPreamble();
        var offset = preamble.Length > 0 && bytes.AsSpan().StartsWith(preamble) ? preamble.Length : 0;
        return encoding.GetString(bytes, offset, bytes.Length - offset);
    }

    private static byte[] EncodeWithExactPreamble(string text, Encoding encoding)
    {
        var preamble = encoding.GetPreamble();
        var body = encoding.GetBytes(text);
        if (preamble.Length == 0)
        {
            return body;
        }

        var combined = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, combined, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, combined, preamble.Length, body.Length);
        return combined;
    }

    private static bool HasUnicodeBom(byte[] buffer, int length)
    {
        if (length >= 4 && buffer[0] == 0xFF && buffer[1] == 0xFE && buffer[2] == 0x00 && buffer[3] == 0x00)
        {
            return true;
        }

        if (length >= 4 && buffer[0] == 0x00 && buffer[1] == 0x00 && buffer[2] == 0xFE && buffer[3] == 0xFF)
        {
            return true;
        }

        return length >= 2 && ((buffer[0] == 0xFF && buffer[1] == 0xFE) || (buffer[0] == 0xFE && buffer[1] == 0xFF));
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
