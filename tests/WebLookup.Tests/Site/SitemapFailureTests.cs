using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace WebLookup.Tests.Site;

/// <summary>A sitemap that was read only in part says so, and a busy server is asked again.</summary>
public class SitemapFailureTests
{
    private const string Ns = "xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\"";
    private static readonly Uri s_index = new("https://example.com/index.xml");
    private static readonly SitemapOptions s_noRetry = new() { MaxRetries = 0 };

    private readonly List<string> _requests = [];

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static HttpResponseMessage Busy(HttpStatusCode status, TimeSpan? retryAfter)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent("") };
        if (retryAfter is { } wait)
            response.Headers.RetryAfter = new RetryConditionHeaderValue(wait);
        return response;
    }

    private static string Index(params string[] urls) =>
        $"<sitemapindex {Ns}>{string.Concat(urls.Select(u => $"<sitemap><loc>{u}</loc></sitemap>"))}</sitemapindex>";

    private static string Pages(string prefix, int count) =>
        $"<urlset {Ns}>{string.Concat(Enumerable.Range(0, count).Select(i => $"<url><loc>https://example.com/{prefix}/{i}</loc></url>"))}</urlset>";

    /// <summary>An index of two files with 1,000 pages each; <paramref name="second"/> answers the n-th request (from 1) for the second.</summary>
    private SiteExplorer Explorer(Func<int, HttpResponseMessage> second) => Site(path => path switch
    {
        "/index.xml" => Ok(Index("https://example.com/1.xml", "https://example.com/2.xml")),
        "/1.xml" => Ok(Pages("a", 1000)),
        _ => second(_requests.Count(p => p == "/2.xml"))
    });

    private SiteExplorer Site(Func<string, HttpResponseMessage> answer) =>
        new(new HttpClient(new MockHttpHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            _requests.Add(path);
            return Task.FromResult(answer(path));
        })));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AllFilesRead_IsComplete()
    {
        using var explorer = Explorer(_ => Ok(Pages("b", 1000)));

        var result = await explorer.GetSitemapAsync(s_index, Token);

        Assert.Equal(2000, result.Entries.Count);
        Assert.True(result.IsComplete);
    }

    [Fact]
    public async Task ABusyFile_IsAskedForAgain_AfterTheTimeTheServerNames()
    {
        using var explorer = Explorer(n => n == 1 ? Busy(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(1)) : Ok(Pages("b", 1000)));

        var started = Stopwatch.GetTimestamp();
        var result = await explorer.GetSitemapAsync(s_index, Token);

        Assert.Equal(2000, result.Entries.Count);
        Assert.True(result.IsComplete);
        Assert.True(Stopwatch.GetElapsedTime(started) > TimeSpan.FromMilliseconds(900));
    }

    [Fact]
    public async Task AFileThatStaysBusy_IsReported_AfterTheRetries()
    {
        using var explorer = Explorer(_ => Busy(HttpStatusCode.ServiceUnavailable, TimeSpan.Zero));

        var result = await explorer.GetSitemapAsync(s_index, new SitemapOptions { MaxRetries = 2 }, Token);

        Assert.Equal(1000, result.Entries.Count);
        var failure = Assert.Single(result.Failures);
        Assert.Equal("https://example.com/2.xml", failure.Url);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        Assert.Equal(TimeSpan.Zero, failure.RetryAfter);
        Assert.Equal(3, _requests.Count(p => p == "/2.xml"));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)] // without Retry-After: an outage, not a "come back in"
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ARefusedFile_IsReportedAtOnce(HttpStatusCode status)
    {
        using var explorer = Explorer(_ => Busy(status, null));

        var result = await explorer.GetSitemapAsync(s_index, Token);

        Assert.Equal(1000, result.Entries.Count);
        Assert.False(result.IsComplete);
        Assert.Equal(status, Assert.Single(result.Failures).StatusCode);
        Assert.Single(_requests, "/2.xml");
    }

    [Fact]
    public async Task AWaitOverTheLimit_IsNotWaitedFor()
    {
        using var explorer = Explorer(_ => Busy(HttpStatusCode.TooManyRequests, TimeSpan.FromHours(1)));

        var result = await explorer.GetSitemapAsync(s_index, Token);

        Assert.Equal(TimeSpan.FromHours(1), Assert.Single(result.Failures).RetryAfter);
        Assert.Single(_requests, "/2.xml");
    }

    [Fact]
    public async Task TheStream_TellsTheCallback_AndKeepsGoing()
    {
        using var explorer = Site(path => path switch
        {
            "/index.xml" => Ok(Index("https://example.com/gone.xml", "https://example.com/1.xml")),
            "/1.xml" => Ok(Pages("a", 2)),
            _ => throw new HttpRequestException("no route")
        });
        var failures = new List<SitemapFailure>();

        var entries = new List<SitemapEntry>();
        await foreach (var entry in explorer.StreamSitemapAsync(s_index, new SitemapOptions { OnFailure = failures.Add }, Token))
            entries.Add(entry);

        Assert.Equal(2, entries.Count);
        var failure = Assert.Single(failures);
        Assert.Null(failure.StatusCode);
        Assert.IsType<HttpRequestException>(failure.Failure);
    }

    [Theory]
    [InlineData("<html><body>Please sign in</body></html>")]
    [InlineData("not xml")]
    public async Task ABodyThatIsNoSitemap_IsReported(string body)
    {
        using var explorer = Explorer(_ => Ok(body));

        var failure = Assert.Single((await explorer.GetSitemapAsync(s_index, s_noRetry, Token)).Failures);

        Assert.Equal(HttpStatusCode.OK, failure.StatusCode);
        Assert.NotNull(failure.Failure);
    }

    [Fact]
    public async Task AnIndexThatNamesARelativeAddress_ReportsIt()
    {
        using var explorer = Site(path => Ok(Index("/child.xml")));

        Assert.Equal("/child.xml", Assert.Single((await explorer.GetSitemapAsync(s_index, Token)).Failures).Url);
    }

    [Fact]
    public async Task AnIndexNestedTooDeep_IsReported_AndALoopIsNot()
    {
        // /0.xml names /1.xml and so on; each also names the first one again.
        using var explorer = Site(path =>
        {
            var n = path == "/index.xml" ? 0 : int.Parse(path.AsSpan(1, path.Length - 5), System.Globalization.CultureInfo.InvariantCulture);
            return Ok(Index("https://example.com/index.xml", $"https://example.com/{n + 1}.xml"));
        });

        var failure = Assert.Single((await explorer.GetSitemapAsync(s_index, Token)).Failures);

        Assert.Equal("https://example.com/11.xml", failure.Url);
        Assert.Equal(11, _requests.Count);
    }

    [Fact]
    public async Task TheDelay_IsKeptBetweenRequests()
    {
        using var explorer = Explorer(_ => Ok(Pages("b", 1)));

        var started = Stopwatch.GetTimestamp();
        await explorer.GetSitemapAsync(s_index, new SitemapOptions { Delay = TimeSpan.FromMilliseconds(300) }, Token);

        // Three requests, two pauses.
        Assert.True(Stopwatch.GetElapsedTime(started) > TimeSpan.FromMilliseconds(550));
    }

    [Fact]
    public async Task CancellingDuringAWait_EndsTheCall()
    {
        using var explorer = Explorer(_ => Busy(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(30)));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => explorer.GetSitemapAsync(s_index, cts.Token));
    }
}
