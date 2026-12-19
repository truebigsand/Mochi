using Mochi.Core.Data;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public class StoreAndSecurityTests
{
    [Fact]
    public void SecretProtectorRoundTrips()
    {
        Assert.Equal("", SecretProtector.Protect(""));
        Assert.Equal("", SecretProtector.Unprotect(""));
        var plain = "sk-测试-1234567890";
        var encrypted = SecretProtector.Protect(plain);
        Assert.NotEqual(plain, encrypted);
        Assert.Equal(plain, SecretProtector.Unprotect(encrypted));
    }

    [Fact]
    public void ProviderStoreEncryptsKeyAndSupportsCrud()
    {
        using var temp = new TempDb();
        var store = new ProviderStore(temp.Db);
        var profile = store.Add("DeepSeek", ProviderKind.OpenAICompatible, "https://api.deepseek.com/v1", "deepseek-chat", "sk-secret");
        Assert.NotEqual("sk-secret", profile.ApiKeyProtected);
        Assert.Equal("sk-secret", store.GetApiKey(profile.Id));
        Assert.Single(store.List());

        profile.Name = "DeepSeek 2";
        profile.Model = "deepseek-reasoner";
        store.Update(profile, "sk-secret-2");
        var loaded = store.Get(profile.Id)!;
        Assert.Equal("DeepSeek 2", loaded.Name);
        Assert.Equal("deepseek-reasoner", loaded.Model);
        Assert.Equal("sk-secret-2", store.GetApiKey(profile.Id));

        store.Delete(profile.Id);
        Assert.Null(store.Get(profile.Id));
        Assert.Empty(store.List());
    }

    [Fact]
    public void SettingsUseFallbacksAndPersist()
    {
        using var temp = new TempDb();
        var settings = new SettingsService(temp.Db, temp.Root);
        Assert.Equal(42, settings.Get("missing", 42));
        Assert.Null(settings.GetDefaultModelProfileId());
        Assert.Equal(MochiPaths.DefaultWorkingDirectory, settings.GetDefaultWorkingDirectory());
        settings.SetDefaultModelProfileId("profile-1");
        settings.SetDefaultWorkingDirectory(@"C:\work");
        Assert.Equal("profile-1", settings.GetDefaultModelProfileId());
        Assert.Equal(@"C:\work", settings.GetDefaultWorkingDirectory());
        settings.SetDefaultModelProfileId(null);
        Assert.Null(settings.GetDefaultModelProfileId());
    }

    [Fact]
    public void ToolPolicyServiceOverridesCatalogDefaults()
    {
        using var temp = new TempDb();
        var service = new ToolPolicyService(new ToolPolicyStore(temp.Db));
        Assert.Equal(ToolPolicyKind.Allow, service.GetEffective("get_current_time"));
        Assert.Equal(ToolPolicyKind.Ask, service.GetEffective("unknown_tool"));
        service.SetOverride("get_current_time", ToolPolicyKind.Ask);
        Assert.Equal(ToolPolicyKind.Ask, service.GetEffective("get_current_time"));
        service.SetOverride("unknown_tool", ToolPolicyKind.Allow);
        Assert.Equal(ToolPolicyKind.Allow, service.GetEffective("unknown_tool"));
        service.SetOverride("get_current_time", null);
        Assert.Equal(ToolPolicyKind.Allow, service.GetEffective("get_current_time"));
        Assert.Single(new ToolPolicyStore(temp.Db).ListOverrides());
    }

    [Fact]
    public void WorkspaceStoreRoundTrips()
    {
        using var temp = new TempDb();
        var store = new WorkspaceStore(temp.Db);
        var workspace = store.Add("项目", temp.Root);
        Assert.Equal(Path.GetFullPath(temp.Root), workspace.RootPath);
        Assert.Equal("项目", store.Get(workspace.Id)!.Name);
        store.Update(workspace with { Name = "改名" });
        Assert.Equal("改名", store.List().Single().Name);
        store.Delete(workspace.Id);
        Assert.Empty(store.List());
    }
}
