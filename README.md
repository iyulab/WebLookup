# WebLookup

[![NuGet](https://img.shields.io/nuget/v/WebLookup)](https://www.nuget.org/packages/WebLookup)
[![NuGet Downloads](https://img.shields.io/nuget/dt/WebLookup)](https://www.nuget.org/packages/WebLookup)
[![Build](https://github.com/iyulab/WebLookup/actions/workflows/publish.yml/badge.svg)](https://github.com/iyulab/WebLookup/actions/workflows/publish.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

A lightweight .NET library for fast URL discovery across multiple search providers with built-in rate limiting, automatic fallback, and site exploration.

**WebLookup is a URL search engine, not a content parser.** It collects URLs and metadata (title, description) from search APIs and sitemaps, then hands them off to your crawler or parser of choice.

## Packages

| Package | Use |
|---|---|
| `WebLookup` | Multi-provider web search (`WebSearchClient`, `ISearchProvider`) and site exploration (`SiteExplorer`: robots.txt, sitemaps) |
| `WebLookup.Tools` | The `web_search` tool for AI agents: one definition as an MCP server tool and as an in-process `AIFunction` (`WebSearchTools`) |

## Features

| Feature | Entry point | How to turn it on |
|---|---|---|
| Multi-provider search — DuckDuckGo (no API key), Mojeek, SearchApi, Tavily (see [Providers](#providers)) | `DuckDuckGoSearchProvider`, `MojeekSearchProvider`, `SearchApiProvider`, `TavilySearchProvider` (all `ISearchProvider.SearchAsync`) | Construct a provider with its options (API key where needed); or `AddDuckDuckGo()` / `AddMojeek(...)` / `AddSearchApi(...)` / `AddTavily(...)` inside `AddWebLookup` |
| Parallel search, merged by rank with duplicate URLs removed | `WebSearchClient.SearchAsync` | `new WebSearchClient(providers...)`, or inject it after `AddWebLookup`; `WebSearchOptions.MaxResultsPerProvider` (10) per client or per call |
| Fallback — a failing provider contributes no results, the others are still returned (the failure is not reported; if all fail the call throws) | `WebSearchClient` | Always on in `WebSearchClient` while at least one provider answers; a provider called directly throws |
| Rate limit handling — retries HTTP 429 with exponential backoff, honours `Retry-After` | Built into each provider's own `HttpClient` | On when the provider creates its own `HttpClient`; off when you pass yours |
| robots.txt (RFC 9309) | `SiteExplorer.GetRobotsAsync` → `RobotsInfo` (`Rules`, `UserAgents`, `Sitemaps`, `CrawlDelay`, `IsAllowed(path, userAgent)`) | `new SiteExplorer()`, or inject it after `AddWebLookup` |
| Sitemaps, including sitemap indexes and gzip | `SiteExplorer.GetSitemapAsync` → `SitemapResult` (`Entries`, `Failures`) / `StreamSitemapAsync` → `SitemapEntry` | Same `SiteExplorer` |
| Dependency injection | `services.AddWebLookup(options => ...)` | Registers `WebSearchClient` (with the providers you add) and `SiteExplorer` as singletons |
| Agent search tool `web_search` (`query`, `maxResults` 1-20, optional `site`) → title, URL, snippet; never reads the pages | `WebSearchTools.SearchAsync` / `AsAIFunction()` (package `WebLookup.Tools`) | MCP server: `services.AddMcpServer().WithWebLookupTools()`; in process: `services.AddWebLookupTools()` then `AsAIFunction()` into `ChatOptions.Tools`. Both need `AddWebLookup` |

Built on `System.Net.Http`, `System.Text.Json` and `System.Xml.Linq`; the one package dependency of `WebLookup` is `Microsoft.Extensions.DependencyInjection.Abstractions`. `WebLookup.Tools` adds `ModelContextProtocol`.

## Installation

```bash
dotnet add package WebLookup
```

## Quick Start

All types are in the `WebLookup` namespace; the examples below assume `using WebLookup;`.

### Zero-config search (no API key needed)

```csharp
using WebLookup;

// DuckDuckGo requires no API key
var provider = new DuckDuckGoSearchProvider();
var results = await provider.SearchAsync("dotnet web search", count: 5);
```

### Search across multiple providers

```csharp
using var client = new WebSearchClient(
    new DuckDuckGoSearchProvider(),  // No API key needed
    new MojeekSearchProvider(new() { ApiKey = "..." }),
    new SearchApiProvider(new() { ApiKey = "..." }),
    new TavilySearchProvider(new() { ApiKey = "..." })
);

var results = await client.SearchAsync("dotnet web search library");

foreach (var item in results)
{
    Console.WriteLine($"[{item.Provider}] {item.Title}");
    Console.WriteLine($"  {item.Url}");
    Console.WriteLine($"  {item.Description}");
}
```

Providers run in parallel and `SearchAsync` returns once every provider has answered or failed. A provider that throws
contributes no results, so a rate-limited or misconfigured provider does not stop the others — and does not raise an
error either: a short list can mean a provider failed. A query that is empty or only white space, or a
`MaxResultsPerProvider` / `count` below 1, throws (`ArgumentException`, `ArgumentOutOfRangeException`) before any provider is called. When **every** provider fails the call throws (the provider's own
exception when there is one provider, an `AggregateException` of all of them otherwise), so a blocked or misconfigured
search is not mistaken for a search with no hits. Disposing the client disposes its providers.

### Response format

`SearchAsync` returns `IReadOnlyList<SearchResult>`:

```
[DuckDuckGo] Apache Lucene.NET is a powerful open source .NET search library
  https://lucenenet.apache.org/
  Apache Lucene.Net is a .NET full-text search engine framework...

[DuckDuckGo] GitHub - apache/lucenenet: Apache Lucene.NET
  https://github.com/apache/lucenenet
  Apache Lucene.Net is a high performance search library for .NET...

[Tavily] WebLookup - NuGet Gallery
  https://www.nuget.org/packages/WebLookup
  A lightweight .NET library for fast URL discovery...

[Tavily] Azure Cognitive Search Documentation
  https://learn.microsoft.com/en-us/azure/search/
  Cloud search service with built-in AI capabilities...
```

Each `SearchResult` contains:

| Field | Type | Description |
|---|---|---|
| `Url` | `string` | The URL as the provider returned it |
| `Title` | `string` | Page title |
| `Description` | `string?` | Snippet or summary (may be null) |
| `Provider` | `string?` | Source provider name (`"DuckDuckGo"`, `"Mojeek"`, `"SearchApi"`, `"Tavily"`) |

`WebSearchClient` **merges the providers by rank**: each provider gives a result `1 / (60 + its place)`, a URL several
providers return adds them up, and the highest sum comes first (reciprocal rank fusion; equal sums keep the order of the
providers). Keeping the first few results therefore keeps every provider's best ones.

It also **deduplicates by URL**: two URLs are the same when they differ only in letter case (anywhere in the
URL, path and query included), a `#fragment`, a default port or a trailing slash. When several providers return the same
URL, the result from the provider passed **first** to the constructor is kept — the order of the providers, not the order
in which they answer. The kept result's `Url` is not rewritten.

### Use a single provider

```csharp
// Tavily
var tavily = new TavilySearchProvider(new() { ApiKey = "YOUR_API_KEY" });

var results = await tavily.SearchAsync("query", count: 5);
```

A single provider called directly **does** throw on failure (`HttpRequestException` for a rejected key or an HTTP error);
only `WebSearchClient` turns one provider's failure into an empty contribution (and throws when none answers).
`DuckDuckGoSearchProvider` needs no key but is a scraped page: when DuckDuckGo takes a client for a bot and answers with its
challenge page (HTTP 202), the search throws `HttpRequestException` instead of returning an empty list; heavy or repeated
use can trigger it.

### Explore a site

```csharp
using var explorer = new SiteExplorer();

// Read robots.txt (always from the site root: https://example.com/robots.txt)
var robots = await explorer.GetRobotsAsync(new Uri("https://example.com"));
Console.WriteLine($"Crawl-Delay: {robots.CrawlDelay}");
Console.WriteLine($"Sitemaps: {string.Join(", ", robots.Sitemaps)}");

foreach (var rule in robots.Rules)
{
    Console.WriteLine($"[{rule.UserAgent}] {rule.Type}: {rule.Path}");
}

// Read a sitemap (a sitemap index is followed into its child sitemaps)
var sitemap = await explorer.GetSitemapAsync(new Uri("https://example.com/sitemap.xml"));

foreach (var entry in sitemap.Entries)
{
    Console.WriteLine($"{entry.Url} (modified: {entry.LastModified}, priority: {entry.Priority})");
}

// The files that could not be read: their pages are missing from the entries, not from the site
foreach (var failure in sitemap.Failures)
{
    Console.WriteLine($"Not read: {failure.Url} ({failure.StatusCode?.ToString() ?? failure.Failure?.Message})");
}

// Stream the entries instead of collecting them into a list, at the pace the site asks for
var options = new SitemapOptions
{
    Delay = robots.CrawlDelay ?? TimeSpan.Zero,
    OnFailure = failure => Console.WriteLine($"Not read: {failure.Url}")
};
await foreach (var entry in explorer.StreamSitemapAsync(new Uri("https://example.com/sitemap.xml"), options))
{
    Console.WriteLine(entry.Url);
}
```

How `SiteExplorer` treats what the server returns:

- **robots.txt** — follows RFC 9309: a `4xx` status (`404`, `401`, `403`, …) means the file is unavailable and no
  rules apply (everything allowed). A `5xx` status, `429 Too Many Requests`, a connection failure and a client
  timeout mean the file is unreachable and everything is disallowed. Cancelling the call throws as usual.
  `IsAllowed` compares patterns and paths percent-encoding normalised (`/foo/%62%61%7A` is `/foo/baz`), picks the most specific
  rule, and treats an agent the file names with no rule (`UserAgents`) as allowed everywhere rather than falling back to `*`.
- **Sitemaps** — a `<sitemapindex>` is followed into its child sitemaps (up to 10 levels deep); each distinct file
  is requested and read once per call, however many times an index lists it (a file that lists itself, or two indexes
  that list each other, end the walk instead of looping), and a call that would need more than 50,000 distinct sitemap
  files (the protocol's limit for one index) throws `InvalidDataException` instead of continuing; `.gz` files and
  `Content-Encoding: gzip` responses are decompressed. A file that cannot be read (a status other than success, a connection
  failure, a timeout, a body that is not a sitemap) does not throw: it is listed in `SitemapResult.Failures` with its
  address, `StatusCode`, `RetryAfter` and `Failure`, and passed to `SitemapOptions.OnFailure`. `IsComplete` is true when there
  is none; check it before you take a missing page for a removed one. `StreamSitemapAsync` without `OnFailure` leaves such a
  file out silently.
- **Busy servers** — a file answered with `429`, or with a `503` that has a `Retry-After`, is requested again up to 3 times
  (`SitemapOptions.MaxRetries`) after the time the server names, or after 1, 2, 4 seconds when a `429` names none. A wait
  over 60 seconds (`MaxRetryWait`) is not waited for: the file is reported. `SitemapOptions.Delay` keeps a pause between all
  requests of a call; `robots.CrawlDelay` is the value to give it.
- **Streaming** — `StreamSitemapAsync` yields entries as each
  sitemap file is parsed; each file is still loaded in full, so streaming saves memory across the files of an index,
  not within one large file.
- **Crawl-Delay** — `CrawlDelay` is the last `Crawl-delay` line in the file, whichever user-agent group it sits in.
- **Who is asking** — `new SiteExplorer()` creates its own `HttpClient` and sends `User-Agent: WebLookup/<version>` on every
  robots.txt and sitemap request. To identify your crawler, pass your own client: `new SiteExplorer(httpClient)` uses it as it
  is (your `User-Agent`, timeout and handler; the explorer does not dispose it), and `IsAllowed(path, "MyBot")` then applies the
  rules written for that name.
- **Sitemap values** — an entry's `Url` is its `<loc>` with surrounding whitespace removed; a `<loc>` that is empty, relative
  or not `http`/`https` is not an entry. `LastModified` reads a `lastmod` without a UTC offset (`2026-11-04`,
  `2026-11-04T10:30:00`) as UTC, so it is the same on every machine; an explicit offset is kept.

### Filter URLs with robots.txt rules

```csharp
var robots = await explorer.GetRobotsAsync(new Uri("https://example.com"));

// Check if a path is allowed for your bot
bool allowed = robots.IsAllowed("/admin/page", userAgent: "MyBot");
```

`IsAllowed` follows RFC 9309: the rules of the group naming your user agent apply (the `*` group only when no group
names it), the longest matching path wins, and `Allow` wins a tie; `*` and `$` in paths are supported. The parser is tested against Google's own published robots.txt
tests: 135 of the 140 checks taken from them agree, and the five that differ are recorded with the reason (percent-encoding is compared as
the RFC says, and two readings only Google has). The user agent is
compared with the group's name as a whole token, ignoring case — pass `"MyBot"`, not `"MyBot/1.0"`. A path is the URL's path
(and query), which starts with `/`: `private` is read as `/private`. A `null` path or user agent throws `ArgumentNullException`.

When the file cannot be read, everything is disallowed, as RFC 9309 asks. `Source` tells that apart from a site that disallows
everything itself:

```csharp
var robots = await explorer.GetRobotsAsync(new Uri("https://example.com"));

var why = robots.Source switch
{
    RobotsSource.File => "the site's robots.txt says so",
    RobotsSource.NoFile => "the site has no robots.txt, so everything is allowed",
    _ => $"robots.txt could not be read: {robots.StatusCode?.ToString() ?? robots.Failure?.Message}"
};
```

`Failure` is the exception your own handler threw when it refused the address, so you can recognise it.

## Providers

| Provider | Class | Auth | API Docs |
|---|---|---|---|
| DuckDuckGo | `DuckDuckGoSearchProvider` | None | [HTML version](https://html.duckduckgo.com/html/) |
| Mojeek | `MojeekSearchProvider` | API Key | [Mojeek Search API](https://www.mojeek.com/services/search/web-search-api/) |
| SearchApi | `SearchApiProvider` | API Key (Bearer) | [SearchApi](https://www.searchapi.io/) |
| Tavily | `TavilySearchProvider` | API Key | [Tavily](https://tavily.com/) |

Every provider also has a constructor that takes your own `HttpClient` (for example one from `IHttpClientFactory`):

```csharp
var provider = new MojeekSearchProvider(new MojeekSearchOptions { ApiKey = "..." }, new HttpClient());
```

A provider you give an `HttpClient` uses it as is: the built-in rate limit handling below is not added, and the provider
does not dispose it.

### Provider options

**DuckDuckGo** — accepts an optional region code:

```csharp
var provider = new DuckDuckGoSearchProvider(new DuckDuckGoSearchOptions { Region = "us-en" });
```

**SearchApi** — defaults to `Engine = "google"`, override with any engine name the SearchApi service supports:

```csharp
var provider = new SearchApiProvider(new SearchApiOptions { ApiKey = "...", Engine = "bing" });
```

## Rate Limiting

A provider that creates its own `HttpClient` (every constructor without an `HttpClient` parameter) handles HTTP 429
responses itself:

1. **Detection** — an HTTP 429 response is retried; a `Retry-After` header (seconds or a date) sets the wait before the next attempt
2. **Backoff** — otherwise the wait doubles per consecutive 429 from the same host: 1s → 2s → 4s …, at most 30s
3. **Retry** — up to 3 retries per request; after that the provider sees the 429 as a failed request (`HttpRequestException`)
4. **Fallback** — in a `WebSearchClient`, a provider that still fails contributes no results and the others' results are returned

`WebSearchClient.SearchAsync` waits for every provider, so a throttled provider's retries delay the whole call. The
`Retry-After` wait is taken as the server sends it; it is not capped at 30s.

## Dependency Injection

```csharp
using Microsoft.Extensions.DependencyInjection;
using WebLookup;

services.AddWebLookup(options =>
{
    options.AddDuckDuckGo();              // No API key needed; or AddDuckDuckGo("us-en") for a region
    options.AddMojeek("YOUR_MOJEEK_API_KEY");
    options.AddSearchApi("YOUR_SEARCHAPI_API_KEY");     // engine "google"; or AddSearchApi(key, "bing")
    options.AddTavily("YOUR_TAVILY_API_KEY");
});

// Inject wherever needed
public class MyService(WebSearchClient search, SiteExplorer explorer) { }
```

`AddWebLookup` registers two singletons: `WebSearchClient` (with every provider added above, in that order) and
`SiteExplorer`. The providers themselves are not registered as `ISearchProvider`; each `Add…` call adds one provider, so
calling `AddDuckDuckGo()` twice queries DuckDuckGo twice. The API key arguments must be non-empty; otherwise the call throws.

## Agent Tool (`WebLookup.Tools`)

`web_search` lets an agent find pages: it returns a title, a URL and, when the search engine gives one, a snippet for each
result, and it never opens the pages (read a page with a page-reading tool). The same definition is offered two ways - as
an MCP server tool, with the hints read-only, open-world, non-destructive and idempotent, and as an `AIFunction` for a
chat client in the same process - so the name, description and parameter schema are the same on both.

```bash
dotnet add package WebLookup.Tools
dotnet add package Microsoft.Extensions.DependencyInjection   # BuildServiceProvider in the example; a Generic Host app has it
```

```csharp
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using WebLookup;
using WebLookup.Tools;

var services = new ServiceCollection();
services.AddWebLookup(options => options.AddDuckDuckGo());

// From an MCP server (add your transport, for example .WithStdioServerTransport())
services.AddMcpServer().WithWebLookupTools();

// Or in process, in a chat client's tool list
services.AddWebLookupTools();
using var provider = services.BuildServiceProvider();
AIFunction webSearch = provider.GetRequiredService<WebSearchTools>().AsAIFunction();
var chatOptions = new ChatOptions { Tools = [webSearch] };
```

Parameters: `query` (required), `maxResults` (default 10; a value outside 1-20 is moved into that range) and `site` (only
results on that host and its subdomains - the query gets `site:host` and the results are filtered by host, since a
search engine treats `site:` as a hint; a URL is reduced to its host, anything else that is not a host name is refused).
The result is a list of `WebSearchHit` (`Title`, `Url`, `Snippet`); titles and snippets are written by the pages'
authors, and the tool description tells the model to treat them as data, not instructions.

## API Reference

The blocks below show each type's public shape (checked against the library by the test suite).

### SearchResult

```csharp
public record SearchResult
{
    public required string Url { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public string? Provider { get; init; }
}
```

### WebSearchOptions

Controls behavior of `WebSearchClient`. Set via `client.Options` or pass an instance to the `SearchAsync` overload.

```csharp
public class WebSearchOptions
{
    public int MaxResultsPerProvider { get; set; } = 10;
}
```

```csharp
var client = new WebSearchClient(provider);
client.Options.MaxResultsPerProvider = 5;

// or per-call
var results = await client.SearchAsync("query", new WebSearchOptions { MaxResultsPerProvider = 3 });
```

`MaxResultsPerProvider` is passed to each provider as its `count`, so a merged result can hold up to that many results per
provider before deduplication.

### ISearchProvider

```csharp
public interface ISearchProvider
{
    string Name { get; }
    Task<IReadOnlyList<SearchResult>> SearchAsync(
        string query, int count = 10,
        CancellationToken cancellationToken = default);
}
```

### RobotsInfo

```csharp
public record RobotsInfo
{
    public RobotsSource Source { get; init; }           // File, NoFile (4xx: all allowed), Unreachable (all disallowed)
    public HttpStatusCode? StatusCode { get; init; }    // null when no answer came
    public Exception? Failure { get; init; }            // connection failure, refusal or timeout
    public IReadOnlyList<RobotsRule> Rules { get; init; } = [];
    public IReadOnlyList<string> Sitemaps { get; init; } = [];
    public TimeSpan? CrawlDelay { get; init; }
}
```

plus `bool IsAllowed(string path, string userAgent = "*")` — see [Filter URLs with robots.txt rules](#filter-urls-with-robotstxt-rules).

### SitemapResult

```csharp
public sealed record SitemapResult
{
    public IReadOnlyList<SitemapEntry> Entries { get; init; } = [];
    public IReadOnlyList<SitemapFailure> Failures { get; init; } = [];   // files that could not be read
    public bool IsComplete { get; }                                      // no failures
}

public sealed record SitemapFailure
{
    public required string Url { get; init; }
    public HttpStatusCode? StatusCode { get; init; }    // null when no answer came
    public TimeSpan? RetryAfter { get; init; }
    public Exception? Failure { get; init; }            // connection failure, timeout, not a sitemap
}
```

### SitemapEntry

```csharp
public record SitemapEntry
{
    public required string Url { get; init; }
    public DateTimeOffset? LastModified { get; init; }
    public string? ChangeFrequency { get; init; }
    public double? Priority { get; init; }
}
```

## Requirements

- .NET 10.0+
- `Microsoft.Extensions.DependencyInjection.Abstractions` (installed with the package; used by `AddWebLookup`)

## License

MIT
