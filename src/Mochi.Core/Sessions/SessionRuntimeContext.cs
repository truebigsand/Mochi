using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Logging;
using Mochi.Core.Domain;
using Mochi.Core.Mcp;
using Mochi.Core.Security;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;

namespace Mochi.Core.Sessions;

public sealed record SessionEngineDependencies(
    string DataRoot,
    ConversationRepository Conversations,
    ApprovalRepository Approvals,
    SettingsRepository Settings,
    ProviderRepository Providers,
    WorkspaceRepository Workspaces,
    CaptureRepository Captures,
    NoteRepository Notes,
    TodoRepository Todos,
    AttachmentStore AttachmentStore,
    SecretBox Secrets,
    IClipboardService Clipboard,
    ToolPolicyEngine ToolPolicies,
    AppEventBus Events,
    Func<AgentBuildContext, AIAgent> AgentBuilder,
    McpHost? Mcp = null,
    AgentTemplateRepository? Templates = null,
    ILogger<SessionEngine>? Logger = null);

internal sealed class SessionRuntimeContext(SessionEngineDependencies deps)
{
    private readonly Dictionary<string, GateEntry> _locks = new(StringComparer.Ordinal);
    private readonly object _locksGuard = new();
    private readonly object _activeLock = new();

    public string DataRoot => deps.DataRoot;
    public ConversationRepository Conversations => deps.Conversations;
    public ApprovalRepository Approvals => deps.Approvals;
    public SettingsRepository Settings => deps.Settings;
    public ProviderRepository Providers => deps.Providers;
    public WorkspaceRepository Workspaces => deps.Workspaces;
    public CaptureRepository Captures => deps.Captures;
    public NoteRepository Notes => deps.Notes;
    public TodoRepository Todos => deps.Todos;
    public AttachmentStore AttachmentStore => deps.AttachmentStore;
    public SecretBox Secrets => deps.Secrets;
    public IClipboardService Clipboard => deps.Clipboard;
    public ToolPolicyEngine ToolPolicies => deps.ToolPolicies;
    public AppEventBus Events => deps.Events;
    public Func<AgentBuildContext, AIAgent> AgentBuilder => deps.AgentBuilder;
    public McpHost? Mcp => deps.Mcp;
    public AgentTemplateRepository? Templates => deps.Templates;
    public ILogger<SessionEngine>? Logger => deps.Logger;
    public PromptComposer Composer { get; } = new(deps.DataRoot, deps.Captures, deps.Notes, deps.Todos, deps.Conversations);

    public ConcurrentDictionary<string, object> MessageLocks { get; } = new();
    public ConcurrentDictionary<string, MessageEntry> CurrentAssistants { get; } = new();
    public ConcurrentDictionary<string, PendingCard> PendingCards { get; } = new();
    public ConcurrentDictionary<string, HashSet<string>> SessionAllow { get; } = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _active = new();

    public void ForgetConversation(string conversationId)
    {
        lock (_activeLock)
        {
            _active.TryRemove(conversationId, out _);
        }

        CurrentAssistants.TryRemove(conversationId, out _);
        SessionAllow.TryRemove(conversationId, out _);
    }

    public bool TryCancelActive(string conversationId)
    {
        lock (_activeLock)
        {
            if (!_active.TryGetValue(conversationId, out var active))
            {
                return false;
            }

            foreach (var pending in PendingCards.Values.Where(card => card.ConversationId == conversationId))
            {
                pending.Completion.TrySetCanceled();
            }

            try
            {
                active.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            return true;
        }
    }

    public void RegisterActive(string conversationId, CancellationTokenSource cts)
    {
        lock (_activeLock)
        {
            _active[conversationId] = cts;
        }
    }

    public void UnregisterActive(string conversationId, CancellationTokenSource cts)
    {
        lock (_activeLock)
        {
            if (_active.TryGetValue(conversationId, out var current) && ReferenceEquals(current, cts))
            {
                _active.TryRemove(conversationId, out _);
            }
        }
    }

    public async Task<GateLease> AcquireRunGateAsync(string conversationId, CancellationToken cancellationToken)
    {
        var entry = RentGate(conversationId);
        var entered = false;
        try
        {
            entered = await entry.Semaphore.WaitAsync(0, cancellationToken);
            if (!entered)
            {
                throw new InvalidOperationException("该对话正在运行，请等待当前回合结束。");
            }

            return new GateLease(this, conversationId, entry);
        }
        catch
        {
            if (entered)
            {
                entry.Semaphore.Release();
            }

            ReturnGate(conversationId, entry);
            throw;
        }
    }

    public async Task<GateLease?> TryAcquireGateAsync(string conversationId)
    {
        var entry = RentGate(conversationId);
        if (!await entry.Semaphore.WaitAsync(0))
        {
            ReturnGate(conversationId, entry);
            return null;
        }

        return new GateLease(this, conversationId, entry);
    }

    public async Task<GateLease> AcquireEditGateAsync(string conversationId, CancellationToken cancellationToken)
    {
        var lease = await AcquireRunGateAsync(conversationId, cancellationToken);
        if (Approvals.ListPending(conversationId).Count > 0)
        {
            lease.Dispose();
            throw new InvalidOperationException("该对话有待审批的操作，请先允许或拒绝。");
        }

        return lease;
    }

    public object GetMessageLock(string messageId) => MessageLocks.GetOrAdd(messageId, _ => new object());

    public void Publish(AppEvent appEvent) => Events.Publish(appEvent);

    public void PublishMessage(MessageEntry source) => Events.Publish(new MessageUpsertedEvent(CloneMessage(source)));

    public (ProviderProfile Profile, string ApiKey) ResolveProvider(Conversation conv, string? requestedId)
    {
        var targetId = requestedId ?? conv.ProviderId;
        ProviderProfile? profile = null;
        if (!string.IsNullOrWhiteSpace(targetId))
        {
            profile = Providers.Get(targetId);
        }

        profile ??= Providers.GetDefault() ?? Providers.List().FirstOrDefault();
        if (profile is null)
        {
            throw new InvalidOperationException("尚未配置模型，请先在设置 → 模型中添加。");
        }

        var apiKey = Providers.GetApiKey(profile.Id);
        return (profile, apiKey);
    }

    public PathGuard CreatePathGuard(Conversation conv, IReadOnlyList<MessageReference>? extraReferences = null)
    {
        var workspace = conv.WorkspaceId is null ? null : Workspaces.Get(conv.WorkspaceId);
        var root = workspace?.RootPath ?? Settings.GetDefaultWorkingDirectory();
        var readOnlyFiles = CollectReferencedLibraryFiles(conv.Id, extraReferences);
        return new PathGuard(root, Settings.GetWhitelistDirectories(), readOnlyFiles);
    }

    private HashSet<string> CollectReferencedLibraryFiles(string conversationId, IReadOnlyList<MessageReference>? extraReferences)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string libRoot;
        try
        {
            libRoot = PathGuard.Normalize(AppPaths.LibraryAttachmentsRoot(DataRoot));
        }
        catch (Exception)
        {
            return result;
        }

        void TryAddFromRef(string? kind, string? id)
        {
            if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(id))
            {
                return;
            }

            var path = kind.ToLowerInvariant() switch
            {
                "capture" => Captures.Get(id)?.AttachmentPath,
                "note" => Notes.Get(id)?.AttachmentPath,
                "todo" => Todos.Get(id)?.AttachmentPath,
                _ => null,
            };
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                var normalized = PathGuard.Normalize(path);
                if (PathGuard.IsWithin(normalized, libRoot) && File.Exists(normalized))
                {
                    result.Add(normalized);
                }
            }
            catch (Exception)
            {
            }
        }

        foreach (var message in Conversations.GetMessages(conversationId))
        {
            foreach (var block in message.Blocks)
            {
                if (block.Kind == BlockKind.Reference)
                {
                    TryAddFromRef(block.RefKind, block.RefId);
                }
            }
        }

        if (extraReferences is not null)
        {
            foreach (var reference in extraReferences)
            {
                TryAddFromRef(reference.Kind, reference.Id);
            }
        }

        return result;
    }

    public HashSet<string>? GetSessionAllowSnapshot(string conversationId)
    {
        if (!SessionAllow.TryGetValue(conversationId, out var set))
        {
            return null;
        }

        lock (set)
        {
            return set.Count == 0 ? null : new HashSet<string>(set, StringComparer.Ordinal);
        }
    }

    public void TryWhitelistReadApproval(Conversation conv, ApprovalEntry approval)
    {
        if (approval.ToolName is not ("list_dir" or "glob" or "grep" or "read_file"))
        {
            return;
        }

        try
        {
            var args = ParseArguments(approval.ArgsJson);
            var guard = CreatePathGuard(conv);
            foreach (var rawPath in PathGuard.ExtractPaths(approval.ToolName, args))
            {
                var resolved = guard.Resolve(rawPath);
                var candidate = approval.ToolName == "read_file" ? Path.GetDirectoryName(resolved) : resolved;
                if (string.IsNullOrWhiteSpace(candidate))
                {
                    continue;
                }

                var normalized = PathGuard.Normalize(candidate);
                var normalizedDataRoot = PathGuard.Normalize(DataRoot);
                if (PathGuard.IsDiskRoot(normalized)
                    || PathGuard.IsWithin(normalized, normalizedDataRoot)
                    || PathGuard.IsWithin(normalizedDataRoot, normalized))
                {
                    continue;
                }

                Settings.AddWhitelistDirectory(normalized);
            }
        }
        catch (Exception ex)
        {
            Logger?.LogWarning(ex, "自动加入只读白名单失败：{ToolName}", approval.ToolName);
        }
    }

    public void DisposeAll(List<IDisposable> disposables)
    {
        foreach (var disposable in disposables)
        {
            try
            {
                disposable.Dispose();
            }
            catch (Exception ex)
            {
                Logger?.LogDebug(ex, "释放回合资源失败。");
            }
        }

        disposables.Clear();
    }

    public static string SerializeArgs(IDictionary<string, object?>? arguments)
        => JsonSerializer.Serialize(arguments ?? new Dictionary<string, object?>(), JsonDefaults.Options);

    public static Dictionary<string, object?> ParseArguments(string json)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in document.RootElement.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.Clone();
            }
        }

        return dict;
    }

    public static MessageEntry CloneMessage(MessageEntry source)
        => source with { Blocks = CloneBlocks(source.Blocks) };

    public static List<MessageBlock> CloneBlocks(List<MessageBlock> blocks)
        => blocks.Select(b => new MessageBlock
        {
            Kind = b.Kind,
            Text = b.Text,
            CallId = b.CallId,
            ToolName = b.ToolName,
            ToolRisk = b.ToolRisk,
            ArgsJson = b.ArgsJson,
            Result = b.Result,
            Status = b.Status,
            IsError = b.IsError,
            RequestId = b.RequestId,
            Decision = b.Decision,
            Scope = b.Scope,
            Reason = b.Reason,
            CardJson = b.CardJson,
            RefKind = b.RefKind,
            RefId = b.RefId,
            AttachmentId = b.AttachmentId,
            FileName = b.FileName,
            MediaType = b.MediaType,
            StoredPath = b.StoredPath,
            ErrorMessage = b.ErrorMessage,
        }).ToList();

    public static string NewId() => Guid.NewGuid().ToString("N");

    private GateEntry RentGate(string conversationId)
    {
        lock (_locksGuard)
        {
            if (!_locks.TryGetValue(conversationId, out var entry))
            {
                entry = new GateEntry();
                _locks[conversationId] = entry;
            }

            entry.RefCount++;
            return entry;
        }
    }

    private void ReturnGate(string conversationId, GateEntry entry)
    {
        var dispose = false;
        lock (_locksGuard)
        {
            entry.RefCount--;
            if (entry.RefCount == 0 && _locks.TryGetValue(conversationId, out var current) && ReferenceEquals(current, entry))
            {
                _locks.Remove(conversationId);
                dispose = true;
            }
        }

        if (dispose)
        {
            entry.Semaphore.Dispose();
        }
    }

    internal sealed class GateEntry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);
        public int RefCount { get; set; }
    }

    internal sealed class GateLease(SessionRuntimeContext owner, string conversationId, GateEntry entry) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                entry.Semaphore.Release();
                owner.ReturnGate(conversationId, entry);
            }
        }
    }

    internal sealed class PendingCard(string conversationId, MessageEntry assistant, MessageBlock block)
    {
        public string ConversationId { get; } = conversationId;
        public MessageEntry Assistant { get; } = assistant;
        public MessageBlock Block { get; } = block;
        public TaskCompletionSource<string> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
