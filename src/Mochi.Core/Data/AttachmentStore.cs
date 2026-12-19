namespace Mochi.Core.Data;

public sealed class AttachmentStore(string dataRoot)
{
    public async Task<AttachmentInput> SaveFileAsync(string sessionId, string sourcePath, CancellationToken cancellationToken = default)
    {
        var fileName = Path.GetFileName(sourcePath);
        var bytes = await File.ReadAllBytesAsync(sourcePath, cancellationToken);
        return await SaveBytesAsync(sessionId, fileName, bytes, MediaTypeFor(fileName), cancellationToken);
    }

    public async Task<AttachmentInput> SaveBytesAsync(string sessionId, string fileName, byte[] bytes, string mediaType, CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid().ToString("N");
        var extension = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(extension))
        {
            extension = ExtensionFor(mediaType);
        }

        var directory = MochiPaths.AttachmentsDirectory(dataRoot, sessionId);
        Directory.CreateDirectory(directory);
        var storedPath = Path.Combine(directory, id + extension);
        await File.WriteAllBytesAsync(storedPath, bytes, cancellationToken);
        return new AttachmentInput(id, fileName, mediaType, storedPath);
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
