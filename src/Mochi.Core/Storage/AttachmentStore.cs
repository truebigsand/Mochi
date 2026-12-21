using Mochi.Core.Domain;

namespace Mochi.Core.Storage;

public sealed class AttachmentStore(string dataRoot)
{
    public const long MaxAttachmentBytes = 50 * 1024 * 1024;

    public async Task<AttachmentInput> SaveFileAsync(string conversationId, string sourcePath, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(sourcePath);
        if (!info.Exists)
        {
            throw new FileNotFoundException("找不到附件文件。", sourcePath);
        }

        if (info.Length > MaxAttachmentBytes)
        {
            throw new InvalidOperationException($"附件文件超过 {MaxAttachmentBytes / (1024 * 1024)} MB 上限。");
        }

        var id = Guid.NewGuid().ToString("N");
        var fileName = info.Name;
        var mediaType = MediaTypeFor(fileName);
        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(ext))
        {
            ext = ExtensionFor(mediaType);
        }

        var dir = AppPaths.ConversationAttachmentsDirectory(dataRoot, conversationId);
        Directory.CreateDirectory(dir);
        var storedPath = Path.Combine(dir, id + ext);
        try
        {
            await using var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            await using var dst = new FileStream(storedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await src.CopyToAsync(dst, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                if (File.Exists(storedPath))
                {
                    File.Delete(storedPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            throw;
        }

        return new AttachmentInput(id, fileName, mediaType, storedPath);
    }

    public async Task<AttachmentInput> SaveBytesAsync(string conversationId, string fileName, byte[] bytes, string mediaType, CancellationToken cancellationToken = default)
    {
        if (bytes.LongLength > MaxAttachmentBytes)
        {
            throw new InvalidOperationException($"附件数据超过 {MaxAttachmentBytes / (1024 * 1024)} MB 上限。");
        }

        var id = Guid.NewGuid().ToString("N");
        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(ext))
        {
            ext = ExtensionFor(mediaType);
        }

        var dir = AppPaths.ConversationAttachmentsDirectory(dataRoot, conversationId);
        Directory.CreateDirectory(dir);
        var storedPath = Path.Combine(dir, id + ext);
        await File.WriteAllBytesAsync(storedPath, bytes, cancellationToken).ConfigureAwait(false);
        return new AttachmentInput(id, fileName, mediaType, storedPath);
    }

    public void DeleteConversationDirectory(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
        {
            return;
        }

        try
        {
            var dir = AppPaths.ConversationAttachmentsDirectory(dataRoot, conversationId);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void DeleteUnusedFiles(string conversationId, IEnumerable<string> keepAttachmentIds)
    {
        try
        {
            var dir = AppPaths.ConversationAttachmentsDirectory(dataRoot, conversationId);
            if (!Directory.Exists(dir))
            {
                return;
            }

            var keep = keepAttachmentIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                if (!keep.Contains(Path.GetFileNameWithoutExtension(file)))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public (int OrphanDirectories, long OrphanBytes) CountOrphanDirectories(IEnumerable<string> validConversationIds)
    {
        var root = AppPaths.AttachmentsRoot(dataRoot);
        if (!Directory.Exists(root))
        {
            return (0, 0);
        }

        var valid = validConversationIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        long bytes = 0;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            if (valid.Contains(Path.GetFileName(dir)))
            {
                continue;
            }

            count++;
            bytes += MeasureDirectory(dir);
        }

        return (count, bytes);
    }

    public (int RemovedDirectories, long FreedBytes) CleanupOrphanDirectories(IEnumerable<string> validConversationIds)
    {
        var root = AppPaths.AttachmentsRoot(dataRoot);
        if (!Directory.Exists(root))
        {
            return (0, 0);
        }

        var valid = validConversationIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = 0;
        long freed = 0;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            if (valid.Contains(Path.GetFileName(dir)))
            {
                continue;
            }

            var size = MeasureDirectory(dir);
            try
            {
                Directory.Delete(dir, recursive: true);
                removed++;
                freed += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return (removed, freed);
    }

    private static long MeasureDirectory(string dir)
    {
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return total;
    }

    public static string MediaTypeFor(string fileName)
        => Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            ".txt" or ".log" => "text/plain",
            ".md" => "text/markdown",
            ".json" => "application/json",
            ".csv" => "text/csv",
            ".cs" or ".js" or ".ts" or ".py" or ".c" or ".cpp" or ".h" or ".java" or ".go" or ".rs"
                or ".xml" or ".yaml" or ".yml" or ".toml" or ".html" or ".css" or ".sh" or ".ps1" or ".sql" => "text/plain",
            ".pdf" => "application/pdf",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => "application/octet-stream",
        };

    private static string ExtensionFor(string mediaType) => mediaType switch
    {
        "image/png" => ".png",
        "image/jpeg" => ".jpg",
        "image/gif" => ".gif",
        "image/webp" => ".webp",
        "image/bmp" => ".bmp",
        _ => "",
    };
}
