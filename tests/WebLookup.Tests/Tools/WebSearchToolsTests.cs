using System.IO.Pipelines;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WebLookup.Tools;

namespace WebLookup.Tests.Tools;

public class WebSearchToolsTests
{
    private static readonly SearchResult[] Sample =
    [
        new() { Url = "https://learn.microsoft.com/a", Title = "A", Description = "about a" },
        new() { Url = "https://docs.example.org/b", Title = "B", Description = "  " },
        new() { Url = "https://sub.learn.microsoft.com/c", Title = "C" },
        new() { Url = "https://notlearn.microsoft.com.evil.test/d", Title = "D" },
    ];

    [Fact]
    public async Task Search_returns_title_url_and_snippet_and_drops_a_blank_snippet()
    {
        var tools = new WebSearchTools(new WebSearchClient(new RecordingProvider(Sample)));

        var hits = await tools.SearchAsync("dotnet", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(4, hits.Count);
        Assert.Equal(new WebSearchHit { Title = "A", Url = "https://learn.microsoft.com/a", Snippet = "about a" }, hits[0]);
        Assert.Null(hits[1].Snippet);
        Assert.Null(hits[2].Snippet);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(3, 3)]
    [InlineData(500, WebSearchTools.MaxResultsLimit)]
    public async Task MaxResults_is_moved_into_1_to_the_limit_and_asked_of_every_provider(int asked, int expected)
    {
        var many = Enumerable.Range(0, 40)
            .Select(i => new SearchResult { Url = $"https://example.com/{i}", Title = $"T{i}" })
            .ToArray();
        var provider = new RecordingProvider(many);
        var tools = new WebSearchTools(new WebSearchClient(provider));

        var hits = await tools.SearchAsync("q", asked, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(expected, provider.LastCount);
        Assert.Equal(expected, hits.Count);
    }

    [Fact]
    public async Task Site_narrows_the_query_and_keeps_only_that_host_and_its_subdomains()
    {
        var provider = new RecordingProvider(Sample);
        var tools = new WebSearchTools(new WebSearchClient(provider));

        var hits = await tools.SearchAsync("dotnet", site: "https://Learn.Microsoft.com/en-us/", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("dotnet site:learn.microsoft.com", provider.LastQuery);
        Assert.Equal(["https://learn.microsoft.com/a", "https://sub.learn.microsoft.com/c"], hits.Select(h => h.Url));
    }

    [Theory]
    [InlineData("not a host")]
    [InlineData("")]
    [InlineData("ftp://example.com")]
    public async Task A_site_that_is_not_a_host_name_is_refused_before_searching(string site)
    {
        var provider = new RecordingProvider(Sample);
        var tools = new WebSearchTools(new WebSearchClient(provider));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            tools.SearchAsync("dotnet", site: site, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(provider.LastQuery);
    }

    [Fact]
    public async Task The_AIFunction_has_the_tool_name_and_runs_the_search()
    {
        var tools = new WebSearchTools(new WebSearchClient(new RecordingProvider(Sample)));
        var function = tools.AsAIFunction();

        Assert.Equal(WebSearchTools.ToolName, function.Name);
        Assert.Contains("untrusted", function.Description, StringComparison.Ordinal);

        var result = await function.InvokeAsync(
            new AIFunctionArguments { ["query"] = "dotnet", ["maxResults"] = 2 },
            TestContext.Current.CancellationToken);

        var json = JsonSerializer.SerializeToElement(result);
        Assert.Equal(2, json.GetArrayLength());
        Assert.Equal("https://learn.microsoft.com/a", json[0].GetProperty("url").GetString());
    }

    // The MCP path registered through DI: a client lists the tool, sees the hints, and calls it.
    [Fact]
    public async Task An_MCP_client_finds_web_search_read_only_and_open_world_and_gets_the_results()
    {
        var ct = TestContext.Current.CancellationToken;
        Pipe clientToServer = new(), serverToClient = new();

        var services = new ServiceCollection();
        services.AddSingleton(new WebSearchClient(new RecordingProvider(Sample)));
        services.AddMcpServer()
            .WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream())
            .WithWebLookupTools();
        await using var provider = services.BuildServiceProvider();
        var server = provider.GetRequiredService<McpServer>();
        using var stopServer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = server.RunAsync(stopServer.Token);

        await using (var client = await McpClient.CreateAsync(
            new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()),
            cancellationToken: ct))
        {
            var listed = await client.ListToolsAsync(cancellationToken: ct);
            var tool = Assert.Single(listed);
            Assert.Equal(WebSearchTools.ToolName, tool.Name);
            Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
            Assert.True(tool.ProtocolTool.Annotations?.OpenWorldHint);
            Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint);

            // The same definition reaches both paths: name, description and parameter schema are the AIFunction's.
            var function = provider.GetRequiredService<WebSearchTools>().AsAIFunction();
            Assert.Equal(function.Description, tool.Description);
            Assert.True(JsonElement.DeepEquals(function.JsonSchema, tool.JsonSchema),
                $"MCP schema {tool.JsonSchema} differs from AIFunction schema {function.JsonSchema}");

            var call = await client.CallToolAsync(
                WebSearchTools.ToolName,
                new Dictionary<string, object?> { ["query"] = "dotnet", ["site"] = "learn.microsoft.com" },
                cancellationToken: ct);

            Assert.NotEqual(true, call.IsError);
            var text = Assert.IsType<TextContentBlock>(Assert.Single(call.Content)).Text;
            var hits = JsonElement.Parse(text);
            Assert.Equal(2, hits.GetArrayLength());
            Assert.Equal("A", hits[0].GetProperty("title").GetString());
        }

        await stopServer.CancelAsync();
        await running.WaitAsync(TimeSpan.FromSeconds(5), ct);
    }

    [Fact]
    public void AddWebLookupTools_registers_one_singleton_over_the_registered_client()
    {
        var services = new ServiceCollection();
        services.AddWebLookup(o => o.AddDuckDuckGo());
        services.AddWebLookupTools();
        services.AddWebLookupTools();

        using var provider = services.BuildServiceProvider();
        Assert.Single(services, d => d.ServiceType == typeof(WebSearchTools));
        Assert.Same(provider.GetRequiredService<WebSearchTools>(), provider.GetRequiredService<WebSearchTools>());
    }

    private sealed class RecordingProvider(IReadOnlyList<SearchResult> results) : ISearchProvider
    {
        public string Name => "recording";

        public string? LastQuery { get; private set; }

        public int LastCount { get; private set; }

        public Task<IReadOnlyList<SearchResult>> SearchAsync(string query, int count = 10, CancellationToken cancellationToken = default)
        {
            LastQuery = query;
            LastCount = count;
            return Task.FromResult<IReadOnlyList<SearchResult>>(results.Take(count).ToArray());
        }
    }
}
