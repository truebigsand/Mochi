namespace Mochi.Core.Data;

public sealed class AttachmentStore(string dataRoot)
{
    public const long MaxAttachmentBytes = 50 * 1024 * 1024;

    public async Task<AttachmentInput> SaveFileAsync(string sessionId, string sourcePath, CancellationToken cancellationToken = default)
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
        var extension = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(extension))
        {
            extension = ExtensionFor(mediaType);
        }

        var directory = MochiPaths.AttachmentsDirectory(dataRoot, sessionId);
        Directory.CreateDirectory(directory);
        var storedPath = Path.Combine(directory, id + extension);
        await using (var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
        await using (var target = new FileStream(storedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }

        return new AttachmentInput(id, fileName, mediaType, storedPath);
    }

    public async Task<AttachmentInput> SaveBytesAsync(string sessionId, string fileName, byte[] bytes, string mediaType, CancellationToken cancellationToken = default)
    {
        if (bytes.LongLength > MaxAttachmentBytes)
        {
            throw new InvalidOperationException($"附件数据超过 {MaxAttachmentBytes / (1024 * 1024)} MB 上限。");
        }

        var id = Guid.NewGuid().ToString("N");
        var extension = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(extension))
        {
            extension = ExtensionFor(mediaType);
        }

        var directory = MochiPaths.AttachmentsDirectory(dataRoot, sessionId);
        Directory.CreateDirectory(directory);
        var storedPath = Path.Combine(directory, id + extension);
        await File.WriteAllBytesAsync(storedPath, bytes, cancellationToken).ConfigureAwait(false);
        return new AttachmentInput(id, fileName, mediaType, storedPath);
    }

    public void DeleteSessionDirectory(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        try
        {
            var directory = MochiPaths.AttachmentsDirectory(dataRoot, sessionId);
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void DeleteUnusedFiles(string sessionId, IEnumerable<string> keepAttachmentIds)
    {
        try
        {
            var directory = MochiPaths.AttachmentsDirectory(dataRoot, sessionId);
            if (!Directory.Exists(directory))
            {
                return;
            }

            var keep = keepAttachmentIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                var id = Path.GetFileNameWithoutExtension(file);
                if (!keep.Contains(id))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public (int RemovedDirectories, long FreedBytes) CleanupOrphanDirectories(IEnumerable<string> validSessionIds)
    {
        var root = Path.Combine(dataRoot, "attachments");
        if (!Directory.Exists(root))
        {
            return (0, 0);
        }

        var valid = validSessionIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = 0;
        long freed = 0;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(dir);
            if (valid.Contains(name))
            {
                continue;
            }

            try
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        freed += new FileInfo(file).Length;
                    }
                    catch (IOException)
                    {
                    }
                }

                Directory.Delete(dir, recursive: true);
                removed++;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return (removed, freed);
    }

    public (int OrphanDirectories, long OrphanBytes) CountOrphanDirectories(IEnumerable<string> validSessionIds)
    {
        var root = Path.Combine(dataRoot, "attachments");
        if (!Directory.Exists(root))
        {
            return (0, 0);
        }

        var valid = validSessionIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        long bytes = 0;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            if (valid.Contains(Path.GetFileName(dir)))
            {
                continue;
            }

            count++;
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        bytes += new FileInfo(file).Length;
                    }
                    catch (IOException)
                    {
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return (count, bytes);
    }

    public static string MediaTypeFor(string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension switch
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
            ".cs" or ".js" or ".ts" or ".py" or ".c" or ".cpp" or ".h" or ".java" or ".go" or ".rs" or ".xml" or ".yaml" or ".yml" or ".toml" or ".html" or ".css" or ".sh" or ".ps1" or ".sql" => "text/plain",
            ".pdf" => "application/pdf",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => "application/octet-stream",
        };
    }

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
