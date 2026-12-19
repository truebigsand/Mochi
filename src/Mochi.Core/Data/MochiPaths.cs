namespace Mochi.Core.Data;

public static class MochiPaths
{
    public static string DefaultDataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mochi");

    public static string DefaultWorkingDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Mochi");

    public static string DatabasePath(string dataRoot) => Path.Combine(dataRoot, "mochi.db");

    public static string AttachmentsDirectory(string dataRoot, string sessionId) => Path.Combine(dataRoot, "attachments", sessionId);

    public static string SkillsDirectory(string dataRoot) => Path.Combine(dataRoot, "skills");
}
