namespace Mochi.Core.Storage;

public static class AppPaths
{
    public static string DefaultDataRoot
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mochi");

    public static string DefaultWorkingDirectory
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Mochi");

    public static string DatabasePath(string dataRoot) => Path.Combine(dataRoot, "mochi.db");
    public static string LogFilePath(string dataRoot) => Path.Combine(dataRoot, "mochi.log");
    public static string AttachmentsRoot(string dataRoot) => Path.Combine(dataRoot, "attachments");
    public static string ConversationAttachmentsDirectory(string dataRoot, string conversationId) => Path.Combine(AttachmentsRoot(dataRoot), conversationId);
    public static string LibraryAttachmentsRoot(string dataRoot) => Path.Combine(AttachmentsRoot(dataRoot), "library");
    public static string SkillsDirectory(string dataRoot) => Path.Combine(dataRoot, "skills");
}
