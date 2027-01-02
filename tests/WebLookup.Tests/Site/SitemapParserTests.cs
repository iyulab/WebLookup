using System.IO.Compression;
using System.Net;
using System.Text;
using WebLookup.Site;

namespace WebLookup.Tests.Site;

public class SitemapParserTests
{
    [Fact]
    public async Task Parse_UrlSet_ReturnsEntries()
    {
        var xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                <url>
                    <loc>https://example.com/page1</loc>
                    <lastmod>2024-01-15</lastmod>
                    <changefreq>daily</changefreq>
                    <priority>0.8</priority>
                </url>
                <url>
                    <loc>https://example.com/page2</loc>
                    <priority>0.5</priority>
                </url>
            </urlset>
            """;

        var client = new HttpClient(new MockHttpHandler(xml));
        var uri = new Uri("https://example.com/sitemap.xml");

        var results = (await SitemapParser.ReadAsync(client, uri, new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Equal(2, results.Count);
        Assert.Equal("https://example.com/page1", results[0].Url);
        Assert.Equal("daily", results[0].ChangeFrequency);
        Assert.Equal(0.8, results[0].Priority);
        Assert.Equal("https://example.com/page2", results[1].Url);
        Assert.Equal(0.5, results[1].Priority);
    }

    [Fact]
    public async Task Parse_SitemapIndex_RecursivelyFetches()
    {
        var indexXml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                <sitemap>
                    <loc>https://example.com/sitemap1.xml</loc>
                </sitemap>
            </sitemapindex>
            """;

        var childXml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                <url>
                    <loc>https://example.com/child-page</loc>
                </url>
            </urlset>
            """;

        var handler = new MockHttpHandler(request =>
        {
            var content = request.RequestUri!.AbsolutePath.Contains("sitemap1")
                ? childXml
                : indexXml;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/xml")
            });
        });

        var client = new HttpClient(handler);
        var uri = new Uri("https://example.com/sitemap.xml");

        var results = (await SitemapParser.ReadAsync(client, uri, new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Single(results);
        Assert.Equal("https://example.com/child-page", results[0].Url);
    }

    [Fact]
    public async Task Stream_YieldsEntries()
    {
        var xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                <url><loc>https://example.com/a</loc></url>
                <url><loc>https://example.com/b</loc></url>
                <url><loc>https://example.com/c</loc></url>
            </urlset>
            """;

        var client = new HttpClient(new MockHttpHandler(xml));
        var uri = new Uri("https://example.com/sitemap.xml");

        var entries = new List<SitemapEntry>();
        await foreach (var entry in SitemapParser.StreamAsync(client, uri, new SitemapOptions(), CancellationToken.None))
        {
            entries.Add(entry);
        }

        Assert.Equal(3, entries.Count);
    }

    [Fact]
    public async Task Parse_GzipCompressed_Decompresses()
    {
        var xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                <url><loc>https://example.com/compressed</loc></url>
            </urlset>
            """;

        var bytes = Encoding.UTF8.GetBytes(xml);
        using var ms = new MemoryStream();
        await using (var gzip = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        {
            await gzip.WriteAsync(bytes, TestContext.Current.CancellationToken);
        }
        ms.Position = 0;
        var gzipBytes = ms.ToArray();

        var handler = new MockHttpHandler(request =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(gzipBytes)
            };
            return Task.FromResult(response);
        });

        var client = new HttpClient(handler);
        var uri = new Uri("https://example.com/sitemap.xml.gz");

        var results = (await SitemapParser.ReadAsync(client, uri, new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Single(results);
        Assert.Equal("https://example.com/compressed", results[0].Url);
    }

    [Fact]
    public async Task Parse_InvalidXml_ReturnsEmpty()
    {
        var client = new HttpClient(new MockHttpHandler("not valid xml"));
        var uri = new Uri("https://example.com/sitemap.xml");

        var results = (await SitemapParser.ReadAsync(client, uri, new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Empty(results);
    }

    [Fact]
    public async Task Parse_CancellationToken_Throws()
    {
        var handler = new MockHttpHandler(async _ =>
        {
            await Task.Delay(5000);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var client = new HttpClient(handler);
        var uri = new Uri("https://example.com/sitemap.xml");

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => SitemapParser.ReadAsync(client, uri, new SitemapOptions(), cts.Token));
    }

    [Fact]
    public async Task Parse_PriorityWithDecimalComma_ParsesCorrectly()
    {
        // Priority values in XML sitemaps use "." as decimal separator per spec
        var xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                <url>
                    <loc>https://example.com/page1</loc>
                    <priority>0.9</priority>
                </url>
            </urlset>
            """;

        var client = new HttpClient(new MockHttpHandler(xml));
        var uri = new Uri("https://example.com/sitemap.xml");

        var results = (await SitemapParser.ReadAsync(client, uri, new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Single(results);
        Assert.Equal(0.9, results[0].Priority);
    }

    [Fact]
    public async Task Parse_HttpError_ReturnsEmpty()
    {
        var handler = new MockHttpHandler(HttpStatusCode.InternalServerError, "error");
        var client = new HttpClient(handler);
        var uri = new Uri("https://example.com/sitemap.xml");

        var results = (await SitemapParser.ReadAsync(client, uri, new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Empty(results);
    }

    [Fact]
    public async Task Parse_NoNamespace_ReturnsEntries()
    {
        var xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <urlset>
                <url>
                    <loc>https://example.com/no-ns-page</loc>
                    <priority>0.7</priority>
                </url>
            </urlset>
            """;

        var client = new HttpClient(new MockHttpHandler(xml));
        var uri = new Uri("https://example.com/sitemap.xml");

        var results = (await SitemapParser.ReadAsync(client, uri, new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Single(results);
        Assert.Equal("https://example.com/no-ns-page", results[0].Url);
        Assert.Equal(0.7, results[0].Priority);
    }

    [Fact]
    public async Task Parse_DeepRecursion_StopsAtMaxDepth()
    {
        // Every request returns a sitemap index pointing to another index
        var handler = new MockHttpHandler(request =>
        {
            var xml = """
                <?xml version="1.0" encoding="UTF-8"?>
                <sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                    <sitemap>
                        <loc>https://example.com/deeper.xml</loc>
                    </sitemap>
                </sitemapindex>
                """;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(xml, Encoding.UTF8, "application/xml")
            });
        });

        var client = new HttpClient(handler);
        var uri = new Uri("https://example.com/sitemap.xml");

        // Should not hang — recursion depth is limited
        var results = (await SitemapParser.ReadAsync(client, uri, new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Empty(results);
    }

    // A sitemap index is followed once per distinct file: before, only a depth limit stopped a walk, so an index that
    // listed itself twice cost 2,047 requests (2^11 - 1) for no entries, and a child listed twice yielded its entries twice.
    private static string Index(params string[] children) =>
        "<?xml version=\"1.0\"?><sitemapindex xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">"
        + string.Concat(children.Select(c => $"<sitemap><loc>{c}</loc></sitemap>")) + "</sitemapindex>";

    private static string UrlSet(params string[] pages) =>
        "<?xml version=\"1.0\"?><urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">"
        + string.Concat(pages.Select(p => $"<url><loc>{p}</loc></url>")) + "</urlset>";

    private static (HttpClient Client, List<string> Requests) Site(Dictionary<string, string> files)
    {
        var requests = new List<string>();
        var handler = new MockHttpHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            requests.Add(path);
            return Task.FromResult(files.TryGetValue(path, out var xml)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(xml, Encoding.UTF8, "application/xml") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        return (new HttpClient(handler), requests);
    }

    [Fact]
    public async Task Parse_IndexListingItselfTwice_RequestsEachFileOnce()
    {
        var self = "https://example.com/self.xml";
        var (client, requests) = Site(new() { ["/self.xml"] = Index(self, self) });

        var results = (await SitemapParser.ReadAsync(client, new Uri(self), new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Empty(results);
        Assert.Equal(["/self.xml"], requests);
    }

    [Fact]
    public async Task Parse_IndexListingItselfOnce_RequestsOnce()
    {
        var self = "https://example.com/self.xml";
        var (client, requests) = Site(new() { ["/self.xml"] = Index(self) });

        await SitemapParser.ReadAsync(client, new Uri(self), new SitemapOptions(), CancellationToken.None);

        Assert.Single(requests);
    }

    [Fact]
    public async Task Parse_CyclicIndexes_RequestEachFileOnce_AndYieldTheLeafOnce()
    {
        var (client, requests) = Site(new()
        {
            ["/a.xml"] = Index("https://example.com/b.xml", "https://example.com/leaf.xml"),
            ["/b.xml"] = Index("https://example.com/a.xml", "https://example.com/leaf.xml"),
            ["/leaf.xml"] = UrlSet("https://example.com/p1", "https://example.com/p2")
        });

        var results = (await SitemapParser.ReadAsync(client, new Uri("https://example.com/a.xml"), new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Equal(["https://example.com/p1", "https://example.com/p2"], results.Select(e => e.Url));
        Assert.Equal(["/a.xml", "/b.xml", "/leaf.xml"], requests.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Parse_ChildListedTwice_YieldsItsEntriesOnce()
    {
        var child = "https://example.com/child.xml";
        var (client, requests) = Site(new()
        {
            ["/index.xml"] = Index(child, child),
            ["/child.xml"] = UrlSet("https://example.com/p1", "https://example.com/p2", "https://example.com/p3")
        });

        var results = (await SitemapParser.ReadAsync(client, new Uri("https://example.com/index.xml"), new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Equal(3, results.Count);
        Assert.Equal(["/index.xml", "/child.xml"], requests);
    }

    [Fact]
    public async Task Parse_SameFileSpelledWithAFragmentOrUpperCaseHost_IsTheSameFile()
    {
        var (client, requests) = Site(new()
        {
            ["/index.xml"] = Index("https://example.com/c.xml", "HTTPS://EXAMPLE.COM/c.xml#again", "https://example.com/c.xml#other"),
            ["/c.xml"] = UrlSet("https://example.com/p1")
        });

        var results = (await SitemapParser.ReadAsync(client, new Uri("https://example.com/index.xml"), new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Single(results);
        Assert.Equal(2, requests.Count);
    }

    [Fact]
    public async Task Parse_FilesWithDifferentQueryStrings_AreDifferentFiles()
    {
        var (client, requests) = Site(new()
        {
            ["/index.xml"] = Index("https://example.com/c.xml?page=1", "https://example.com/c.xml?page=2"),
            ["/c.xml"] = UrlSet("https://example.com/p1")
        });

        var results = (await SitemapParser.ReadAsync(client, new Uri("https://example.com/index.xml"), new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Equal(2, results.Count);
        Assert.Equal(3, requests.Count);
    }

    [Fact]
    public async Task Stream_AnIndexNamingMoreDistinctFilesThanTheLimit_StopsAndSaysSo()
    {
        var children = Enumerable.Range(1, 6).Select(i => $"https://example.com/c{i}.xml").ToArray();
        var files = new Dictionary<string, string> { ["/index.xml"] = Index(children) };
        foreach (var i in Enumerable.Range(1, 6))
        {
            files[$"/c{i}.xml"] = UrlSet($"https://example.com/p{i}");
        }
        var (client, requests) = Site(files);

        // The index plus five children fit in a limit of 6 files; the sixth child does not.
        var ex = await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var _ in SitemapParser.StreamAsync(client, new Uri("https://example.com/index.xml"), new SitemapOptions(), 6, CancellationToken.None))
            {
            }
        });

        Assert.Contains("more than 6", ex.Message, StringComparison.Ordinal);
        Assert.Equal(6, requests.Count);
    }

    [Fact]
    public async Task Stream_AnIndexWithinTheLimit_IsNotStopped()
    {
        var children = Enumerable.Range(1, 5).Select(i => $"https://example.com/c{i}.xml").ToArray();
        var files = new Dictionary<string, string> { ["/index.xml"] = Index(children) };
        foreach (var i in Enumerable.Range(1, 5))
        {
            files[$"/c{i}.xml"] = UrlSet($"https://example.com/p{i}");
        }
        var (client, _) = Site(files);

        var entries = new List<SitemapEntry>();
        await foreach (var e in SitemapParser.StreamAsync(client, new Uri("https://example.com/index.xml"), new SitemapOptions(), 6, CancellationToken.None))
        {
            entries.Add(e);
        }

        Assert.Equal(5, entries.Count);
    }

    // A client timeout is one way a sitemap "cannot be fetched" (the README says such a file yields no entries): the
    // siblings' entries survive. Only the caller's own cancellation propagates, as it does everywhere else in this tree.
    private static HttpClient ClientWhere(string slowPath, Dictionary<string, string> files) =>
        new(new MockHttpHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == slowPath)
            {
                // What HttpClient.Timeout throws: a TaskCanceledException whose inner exception is a TimeoutException,
                // while the caller's token is not cancelled.
                throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(files[path], Encoding.UTF8, "application/xml")
            });
        }));

    [Fact]
    public async Task Parse_ChildThatTimesOut_IsSkipped_AndItsSiblingsEntriesSurvive()
    {
        var client = ClientWhere("/slow.xml", new()
        {
            ["/index.xml"] = Index("https://example.com/fast.xml", "https://example.com/slow.xml", "https://example.com/fast2.xml"),
            ["/fast.xml"] = UrlSet("https://example.com/p1", "https://example.com/p2"),
            ["/fast2.xml"] = UrlSet("https://example.com/p3")
        });

        var results = (await SitemapParser.ReadAsync(client, new Uri("https://example.com/index.xml"), new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Equal(["https://example.com/p1", "https://example.com/p2", "https://example.com/p3"], results.Select(e => e.Url));
    }

    [Fact]
    public async Task Parse_RootThatTimesOut_YieldsNoEntriesInsteadOfThrowing()
    {
        var client = ClientWhere("/index.xml", []);

        var results = (await SitemapParser.ReadAsync(client, new Uri("https://example.com/index.xml"), new SitemapOptions(), CancellationToken.None)).Entries;

        Assert.Empty(results);
    }

    [Fact]
    public async Task Parse_CallerCancellationDuringAChild_StillPropagates()
    {
        using var cts = new CancellationTokenSource();
        var handler = new MockHttpHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/child.xml")
            {
                cts.Cancel();
                throw new TaskCanceledException("canceled by the caller", null, cts.Token);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Index("https://example.com/child.xml"), Encoding.UTF8, "application/xml")
            });
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => SitemapParser.ReadAsync(new HttpClient(handler), new Uri("https://example.com/index.xml"), new SitemapOptions(), cts.Token));
    }

}
