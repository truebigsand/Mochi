using Microsoft.Data.Sqlite;
using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Sessions;
using Mochi.Core.Storage;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public sealed class DailyLibraryTests
{
    [Fact]
    public void DatabaseInitializeUpgradesLegacyDailyTablesWithoutDataLoss()
    {
        using var temp = new TempDir();
        var dataRoot = temp.Child("data");
        Directory.CreateDirectory(dataRoot);
        var dbPath = AppPaths.DatabasePath(dataRoot);

        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE captures (
                    id TEXT PRIMARY KEY,
                    source TEXT NOT NULL,
                    text TEXT NOT NULL,
                    attachment_path TEXT,
                    tags TEXT,
                    created_at INTEGER NOT NULL,
                    updated_at INTEGER NOT NULL
                );
                CREATE TABLE notes (
                    id TEXT PRIMARY KEY,
                    title TEXT NOT NULL,
                    body_md TEXT NOT NULL,
                    tags TEXT,
                    source_conversation_id TEXT,
                    created_at INTEGER NOT NULL,
                    updated_at INTEGER NOT NULL
                );
                CREATE TABLE todos (
                    id TEXT PRIMARY KEY,
                    title TEXT NOT NULL,
                    details TEXT,
                    status TEXT NOT NULL,
                    due_at INTEGER,
                    tags TEXT,
                    source_conversation_id TEXT,
                    created_at INTEGER NOT NULL,
                    completed_at INTEGER
                );
                INSERT INTO captures (id, source, text, attachment_path, tags, created_at, updated_at)
                    VALUES ('c1', 'Manual', 'legacy capture', NULL, 'tag1', 100, 100);
                INSERT INTO notes (id, title, body_md, tags, source_conversation_id, created_at, updated_at)
                    VALUES ('n1', 'legacy note', 'body', 'tag2', NULL, 200, 200);
                INSERT INTO todos (id, title, details, status, due_at, tags, source_conversation_id, created_at, completed_at)
                    VALUES ('t1', 'legacy todo', 'details', 'open', NULL, 'tag3', NULL, 300, NULL);
                """;
            cmd.ExecuteNonQuery();
        }

        var db = new Database(dbPath);
        db.Initialize();
        db.Initialize(); // 幂等

        var captures = new Storage.Repositories.CaptureRepository(db);
        var notes = new Storage.Repositories.NoteRepository(db);
        var todos = new Storage.Repositories.TodoRepository(db);

        Assert.Equal("legacy capture", captures.Get("c1")?.Text);
        Assert.Equal("legacy note", notes.Get("n1")?.Title);
        Assert.Equal("legacy todo", todos.Get("t1")?.Title);
        Assert.Null(captures.Get("c1")?.AttachmentName);
        Assert.Null(notes.Get("n1")?.AttachmentPath);
        Assert.Null(todos.Get("t1")?.MediaType);
    }

    [Fact]
    public async Task AttachmentStoreLibraryPreviewAndOrphanCleanupWorkAcrossAllTables()
    {
        using var harness = new TestHarness();
        var mdSrc = harness.Root.Child("note.md");
        var binSrc = harness.Root.Child("fake.txt");
        var outsideSrc = harness.Root.Child("outside.md");
        var pdfSrc = harness.Root.Child("spec.pdf");
        await File.WriteAllTextAsync(mdSrc, "# Title\nline 2\nline 3");
        await File.WriteAllBytesAsync(binSrc, [0x41, 0x00, 0x42, 0x43]);
        await File.WriteAllTextAsync(outsideSrc, "secret outside");
        await File.WriteAllBytesAsync(pdfSrc, "%PDF-1.7\n"u8.ToArray());

        var mdSaved = await harness.Attachments.SaveLibraryFileAsync(mdSrc);
        var binSaved = await harness.Attachments.SaveLibraryFileAsync(binSrc);
        var pdfSaved = await harness.Attachments.SaveLibraryFileAsync(pdfSrc);
        var orphanSaved = await harness.Attachments.SaveLibraryBytesAsync("orphan.txt", "bye"u8.ToArray(), "text/plain");

        Assert.StartsWith(AppPaths.LibraryAttachmentsRoot(harness.DataRoot), mdSaved.StoredPath, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("# Title", harness.Attachments.TryReadTextPreview(mdSaved.StoredPath, mdSaved.FileName, mdSaved.MediaType));
        Assert.Null(harness.Attachments.TryReadTextPreview(binSaved.StoredPath, binSaved.FileName, binSaved.MediaType));
        Assert.Null(harness.Attachments.TryReadTextPreview(outsideSrc, "outside.md", "text/markdown"));

        // library 目录绝不应被对话附件目录孤儿统计删除
        Assert.Equal((0, 0L), harness.Attachments.CountOrphanDirectories([]));

        var cap = harness.Captures.Add("", CaptureSource.Drop, mdSaved.StoredPath, "doc", mdSaved.FileName, mdSaved.MediaType);
        harness.Notes.Add("归档笔记", "body", null, null, binSaved.StoredPath, binSaved.FileName, binSaved.MediaType);
        harness.Todos.Add("阅读规范", null, null, "spec", null, pdfSaved.StoredPath, pdfSaved.FileName, pdfSaved.MediaType);

        Assert.Single(harness.Captures.Search("note.md"));
        Assert.Single(harness.Notes.Search("fake.txt"));
        Assert.Single(harness.Todos.Search("spec.pdf"));

        // Capture Restore 无损还原 ID 与时间戳
        harness.Captures.Delete(cap.Id);
        Assert.Null(harness.Captures.Get(cap.Id));
        harness.Captures.Restore(cap);
        var restored = harness.Captures.Get(cap.Id);
        Assert.NotNull(restored);
        Assert.Equal(cap.CreatedAt, restored!.CreatedAt);
        Assert.Equal(mdSaved.StoredPath, restored.AttachmentPath);

        var referenced = harness.Captures.ListReferencedAttachmentPaths()
            .Concat(harness.Notes.ListReferencedAttachmentPaths())
            .Concat(harness.Todos.ListReferencedAttachmentPaths())
            .ToList();

        Assert.Equal(1, harness.Attachments.CountOrphanLibraryFiles(referenced).OrphanFiles);
        var cleanup = harness.Attachments.CleanupOrphanLibraryFiles(referenced);
        Assert.Equal(1, cleanup.RemovedFiles);
        Assert.True(File.Exists(mdSaved.StoredPath));
        Assert.True(File.Exists(binSaved.StoredPath));
        Assert.True(File.Exists(pdfSaved.StoredPath));
        Assert.False(File.Exists(orphanSaved.StoredPath));
    }

    [Fact]
    public async Task PathGuardReadOnlyFilesAllowsOnlyExactReadFile()
    {
        using var harness = new TestHarness();
        var allowedFile = (await harness.Attachments.SaveLibraryBytesAsync("ref.md", "hello"u8.ToArray(), "text/markdown")).StoredPath;
        var siblingFile = (await harness.Attachments.SaveLibraryBytesAsync("other.md", "hidden"u8.ToArray(), "text/markdown")).StoredPath;
        var dbPath = AppPaths.DatabasePath(harness.DataRoot);

        var guard = new PathGuard(harness.WorkRoot, [], [allowedFile]);

        Assert.True(guard.IsAllowedForTool("read_file", allowedFile));
        Assert.False(guard.IsAllowedForTool("read_file", siblingFile));
        Assert.False(guard.IsAllowedForTool("read_file", dbPath));
        Assert.False(guard.IsAllowedForTool("write_file", allowedFile));
        Assert.False(guard.IsAllowedForTool("delete_path", allowedFile));
        Assert.False(guard.IsAllowedForTool("move_path", allowedFile));

        var readCall = new FunctionCallContent("1", "read_file", new Dictionary<string, object?> { ["path"] = allowedFile });
        var siblingCall = new FunctionCallContent("2", "read_file", new Dictionary<string, object?> { ["path"] = siblingFile });
        var writeCall = new FunctionCallContent("3", "write_file", new Dictionary<string, object?> { ["path"] = allowedFile, ["content"] = "x" });

        Assert.True(harness.Policies.ShouldAutoApprove(readCall, guard));
        Assert.False(harness.Policies.ShouldAutoApprove(siblingCall, guard));
        Assert.False(harness.Policies.ShouldAutoApprove(writeCall, guard));
    }

    [Fact]
    public async Task PromptComposerAndInternalDataToolsIncludeAttachmentsAndTodoTags()
    {
        using var harness = new TestHarness();
        var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var imgSaved = await harness.Attachments.SaveLibraryBytesAsync("shot.png", pngBytes, "image/png");
        var pdfSaved = await harness.Attachments.SaveLibraryBytesAsync("slides.pdf", "%PDF"u8.ToArray(), "application/pdf");

        var cap = harness.Captures.Add("看这张截图", CaptureSource.Clipboard, imgSaved.StoredPath, "ui", imgSaved.FileName, imgSaved.MediaType);
        var note = harness.Notes.Add("演讲稿", "正文", "share", null, pdfSaved.StoredPath, pdfSaved.FileName, pdfSaved.MediaType);
        var todo = harness.Todos.Add("核对PPT", "重点第三页", null, "work", null, pdfSaved.StoredPath, pdfSaved.FileName, pdfSaved.MediaType);

        var composer = new PromptComposer(harness.DataRoot, harness.Captures, harness.Notes, harness.Todos, harness.Conversations);
        var guard = new PathGuard(harness.WorkRoot, [], [imgSaved.StoredPath, pdfSaved.StoredPath]);
        var msg = composer.BuildUserChatMessage(
            "分析这些内容",
            [
                new MessageReference("capture", cap.Id, "截图"),
                new MessageReference("note", note.Id, note.Title),
                new MessageReference("todo", todo.Id, todo.Title),
            ],
            [],
            guard);

        Assert.Contains(msg.Contents.OfType<DataContent>(), c => c.MediaType == "image/png" && c.Name == "shot.png");
        var promptText = string.Join("\n", msg.Contents.OfType<TextContent>().Select(t => t.Text));
        Assert.Contains("slides.pdf", promptText);
        Assert.Contains(pdfSaved.StoredPath, promptText);
        Assert.Contains("看这张截图", promptText);

        var conv = harness.Conversations.Create("test", AppMode.Daily, ConversationOrigin.Main);
        var tools = new InternalDataTools(harness.CreateBuildContext(conv.Id, AppMode.Daily));
        Assert.Contains("shot.png", tools.CapturesList());
        Assert.Contains(imgSaved.StoredPath, tools.CapturesRead(cap.Id));
        Assert.Contains(pdfSaved.StoredPath, tools.NotesRead(note.Id));
        Assert.Contains("slides.pdf", tools.TodosList());

        tools.TodosUpdate(todo.Id, tags: "urgent, demo");
        Assert.Equal("urgent, demo", harness.Todos.Get(todo.Id)?.Tags);
    }
}
