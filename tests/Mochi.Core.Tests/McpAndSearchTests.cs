using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Storage;
using Mochi.Core.Tools;
using Mochi.Core.Mcp;

namespace Mochi.Core.Tests;

public sealed class McpAndSearchTests
{
    [Fact]
    public void McpJsonImporterParsesValidEntriesAndRejectsInvalidSchemes()
    {
        var json = """
            {
              "mcpServers": {
                "fs-helper": {
                  "command": "node",
                  "args": ["server.js"],
                  "env": { "MODE": "test" },
                  "autoAllowTools": ["read_item"]
                },
                "remote-docs": {
                  "url": "https://mcp.example.com/mcp",
                  "headers": { "Authorization": "Bearer abc" }
                }
              }
            }
            """;

        var entries = McpJsonImporter.Parse(json);
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.Name == "fs-helper" && e.Transport == "stdio" && e.Args.SequenceEqual(["server.js"]) && e.AutoAllowTools.SequenceEqual(["read_item"]));
        Assert.Contains(entries, e => e.Name == "remote-docs" && e.Transport == "http" && e.Headers["Authorization"] == "Bearer abc");

        var invalid = """{ "mcpServers": { "bad": { "url": "file:///etc/passwd" } } }""";
        Assert.ThrowsAny<Exception>(() => McpJsonImporter.Parse(invalid));
    }

    [Fact]
    public async Task McpHostRecordsErrorsWithoutCrashingAndSanitizesNames()
    {
        Assert.Equal("my_mcp_1", McpHost.Sanitize("my mcp/1"));
        Assert.Equal("server", McpHost.Sanitize(""));

        await using var host = new McpHost();
        await host.RefreshAsync([
            new McpConnectionConfig(
                "1",
                "broken",
                "stdio",
                "definitely-nonexistent-mochi-binary-12345",
                [],
                null,
                new Dictionary<string, string>(),
                new Dictionary<string, string>(),
                Enabled: true,
                AutoAllowTools: []),
        ]);

        Assert.Empty(host.Tools);
        Assert.Single(host.Errors);
    }

    [Fact]
    public async Task WebSearchClientExposesKeyErrorAndValidatesEmptyQuery()
    {
        var secrets = new SecretBox();
        var broken = new WebSearchClient(new SearchConfig { Provider = "tavily", ApiKeyProtected = "corrupt!!!", Enabled = true }, secrets);
        Assert.NotNull(broken.KeyError);
        Assert.Contains("错误：", await broken.SearchAsync("mochi"));

        var valid = new WebSearchClient(new SearchConfig { Provider = "tavily", ApiKeyProtected = secrets.Protect("dummy-key"), Enabled = true }, secrets);
        Assert.True(valid.HasKey);
        Assert.Contains("不能为空", await valid.SearchAsync("   "));
    }
}
