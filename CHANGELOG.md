# Changelog

All notable changes to this project are documented in this file. Versions follow
[Semantic Versioning](https://semver.org/); while the major version is 0, a minor release may contain
breaking changes, and each one is marked **Breaking** with a migration note.

## [Unreleased]

### Added
- **A sitemap says which of its files were not read.** `SitemapFailure` holds the file's address, `StatusCode`, `RetryAfter` and `Failure`. `GetSitemapAsync` lists them in `SitemapResult.Failures`, `StreamSitemapAsync` passes them to `SitemapOptions.OnFailure`. When an index named a file the server refused, its pages used to be missing without a word.
- **`SitemapOptions.Delay` keeps a pause between the requests of one call**, for a site's `Crawl-delay`.

### Changed
- **Breaking: `GetSitemapAsync` returns `SitemapResult`**, not the list of entries. Migration: read `.Entries`, and look at `.IsComplete` where a missing page means something.
- **Breaking: a sitemap file answered with 429, or with a 503 that has a `Retry-After`, is requested again** up to 3 times after the time the server names, so a call can take longer. Migration: `new SitemapOptions { MaxRetries = 0 }` asks once, as before.

## [0.8.0] - 2027-01-01

### Added
- **`RobotsInfo` says why it allows or disallows everything.** `Source` is `File` (the site's own rules), `NoFile` (a 4xx status, everything allowed) or `Unreachable` (a 5xx status, 429, a failed or refused connection, a timeout: everything disallowed, as before). `StatusCode` holds the server's status and `Failure` the exception that ended the request, including one your own handler threw to refuse an address. A file that could not be read used to look the same as a site that writes `Disallow: /`.

### Removed
- **Breaking: the Google provider.** `GoogleSearchProvider`, `GoogleSearchOptions`, `GoogleSearchEngine`, `GoogleSearchBuilder` and `AddGoogle` are gone; they were obsolete since 0.7.0 because Google ends the Custom Search JSON API on January 1, 2027. Migration: use DuckDuckGo, Mojeek, SearchApi (whose default engine is Google's results) or Tavily.

### Fixed
- **A robots.txt served with a charset the process does not know is read.** `GetRobotsAsync` threw `InvalidOperationException` for one such as `text/plain; charset=euc-kr`. The file is now always read as UTF-8, as RFC 9309 says. **Breaking** by observation: another charset the server names is no longer used, which only matters for non-ASCII paths. Migration: none.

### Dependencies
- Re-pinned third-party packages: `ModelContextProtocol` 2.4.1 -> 2.5.0 (`WebLookup.Tools`).

## [0.7.0] - 2026-12-25

### Changed
- **Breaking by observation: `WebSearchClient` orders the merged results by rank instead of listing one provider after the other.** Reciprocal rank fusion: each provider gives a result `1 / (60 + its place)`, a URL several providers return adds them up, and equal sums keep the order of the providers. A caller that keeps the first few results - the `web_search` tool does - used to see only the first provider's. Which provider's copy of a duplicate URL is kept has not changed. Migration: none, unless you relied on results being grouped by provider; group by `SearchResult.Provider`.
- **Breaking: `GoogleSearchProvider` throws when every engine fails.** A rejected key or an exhausted quota came back as an empty list, the same as a query with no hits. With one engine its own exception is thrown (`HttpRequestException`), with several an `AggregateException`; an engine that fails while another answers is still skipped. Migration: catch the failure where you call the provider directly; `WebSearchClient` already handles a failing provider.

### Deprecated
- **The Google provider is obsolete: Google ends the Custom Search JSON API on January 1, 2027.** `GoogleSearchProvider`, `GoogleSearchOptions`, `GoogleSearchEngine`, `GoogleSearchBuilder` and `AddGoogle` still work and give the compiler warning CS0618; the first release after that date removes them. Google accepts no new customers for the API. Migration: use another provider (DuckDuckGo, Mojeek, SearchApi, Tavily).

### Fixed
- **A robots.txt `User-agent` line with more than one word names its first word.** `User-agent: Foo Bar` was read as an agent called "Foo Bar", so its rules never applied to `Foo`. A product token holds no white space (RFC 9309 section 2.2.1), and Google reads the line the same way. **Breaking** by observation: a path such a file disallows for `Foo` is now reported disallowed. Migration: none.

## [0.6.0] - 2026-12-17

### Added
- **New package `WebLookup.Tools`: the `web_search` tool for AI agents.** One definition is offered as an MCP server tool (`services.AddMcpServer().WithWebLookupTools()`; hints read-only, open-world, non-destructive, idempotent) and as an in-process `AIFunction` (`services.AddWebLookupTools()`, then `WebSearchTools.AsAIFunction()`), with the same name, description and parameter schema. Parameters: `query`, `maxResults` (1-20, default 10), optional `site` (the host and its subdomains; results on other hosts are dropped). It returns `WebSearchHit` (`Title`, `Url`, `Snippet`) and never reads the pages; the description tells the model that titles and snippets are untrusted text. Depends on `ModelContextProtocol`; `WebLookup` itself gains no dependency.

### Dependencies
- Re-pinned third-party packages: `Microsoft.Extensions.DependencyInjection.Abstractions` 11.0.0 -> 11.0.1.

## [0.5.0] - 2026-12-01

### Dependencies
- **Breaking: the `Microsoft.Extensions.*` 11 line.** Re-pinned `Microsoft.Extensions.DependencyInjection.Abstractions` 10.0.14 -> 11.0.0. The packages keep their `net10.0` target; on a .NET 10 runtime an app now loads the 11.0 builds of `System.Text.Json`, `System.Diagnostics.DiagnosticSource` and the other packages these depend on, app-local over the runtime's own. Migration: a consumer that pins any of these at 10.x directly gets NU1605 on restore - move those pins to 11.0.0 in the same change.

## [0.4.0] - 2026-11-09

### Added
- **Every public type and member is documented.** The `WebLookup.xml` file in the package carried no public-API documentation (only generated regex members), so an IDE showed nothing for `SiteExplorer`, `WebSearchClient`, `ISearchProvider` or `RobotsInfo`. All 24 public types and their members now have summaries (parameters, return values and the exceptions a call throws), and a public member added without `///` fails the build.
- **`RobotsInfo.UserAgents`**: the user agents the file names, including those whose group holds no rule, so `IsAllowed` can tell "this agent has a group with no rule" from "this agent is not named".

### Fixed
- **A robots.txt rule ending in `$` after a wildcard matches the way RFC 9309 says.** `RobotsInfo.IsAllowed` took the first place the last piece of a pattern occurs, so `Disallow: /*.php$` did not match `/a.php.php`, `/*a*b$` did not match `/xabab`, and a pattern that ends in `*$` (`/x*$`, `/*$`) matched nothing - the URLs were reported as allowed although the file disallows them. The last piece is now matched at the end of the path, and a trailing `*` before `$` covers the rest. **Breaking** by observation: a path that was reported allowed can now be disallowed (the file always said so). Migration: none.
- **Breaking by observation: an agent whose group holds no rule is no longer sent to the `*` group.** `User-agent: Bot` with only an empty `Disallow:` is a real group that allows everything (RFC 9309 section 2.2.1); `IsAllowed` read it as "no group" and applied the `*` rules, so a path a site had cleared for that agent came back disallowed. The same file now answers allowed for that agent.
- **Breaking by observation: robots.txt patterns and paths are compared percent-encoding normalised** (RFC 9309 section 2.2.2). `/foo/%62%61%7A` and `/foo/baz` are the same path, a non-ASCII pattern matches its escaped form, and an escaped reserved character (`%2F`, `%2A`) stays an escape. The most specific rule is picked by the octet length of the normalised pattern, not the character count. A site that wrote such patterns now blocks (or allows) the paths it meant to.
- **A `Sitemap:` line, or a record the parser does not know, between two `User-agent` lines no longer splits the group.** The first agent used to be left with no rules at all; both now share the rules that follow. Only `Allow`, `Disallow` and `Crawl-delay` lines end the run of `User-agent` lines.
- **`SiteExplorer` identifies itself.** The client it creates sent no `User-Agent` on robots.txt and sitemap requests; it now sends `WebLookup/<version>`. A client you pass to `new SiteExplorer(httpClient)` is used as it is, so that constructor is the way to send your own crawler's name (the README now says so).
- **Sitemap dates and addresses read the same on every machine.** A `lastmod` without a UTC offset (`2026-11-04`) was read in the machine's time zone (`2026-11-04T00:00:00+09:00` on a Korean machine) and is now read as UTC; an explicit offset is kept. `<loc>` is trimmed, and an entry whose `<loc>` is empty, relative or not `http`/`https` is dropped instead of being returned with an unusable `Url`. **Breaking** by observation: a caller that relied on the machine's time zone for `LastModified`, or on an empty or relative `Url` appearing among the entries, sees different values. Migration: none for sitemaps that follow the protocol.
- **Arguments no provider can use are rejected before a provider is called.** `WebSearchClient.SearchAsync` and every provider's `SearchAsync` throw `ArgumentException` for a null, empty or white-space query and `ArgumentOutOfRangeException` for a count below 1 (they used to send the request); `RobotsInfo.IsAllowed` and `AddWebLookup` throw `ArgumentNullException` for null (`AddWebLookup(null)` was a `NullReferenceException`). `IsAllowed("private")` read the path as written and allowed it against `Disallow: /private`; a path is now read as the URL's path, so a missing leading `/` is added. **Breaking** by observation for the calls above that used to go through.
- **A blocked DuckDuckGo search is an error, not "no results".** When DuckDuckGo takes a client for a bot it answers with a challenge page (HTTP 202, or a page with its "anomaly" dialog); `DuckDuckGoSearchProvider` read that as a search with no hits and returned an empty list, where a 403, 429 or 500 throws. It now throws `HttpRequestException` (with the status) for the challenge page; a normal results page with no hits still returns an empty list. Result titles, snippets and links now have their HTML entities decoded (`Tom &amp; Jerry` was returned as written).
- **`WebSearchClient` throws when every provider fails.** It returned an empty list when its only provider was refused, so a caller that shows "no results" told its user the web has nothing on the query. With several providers, results from those that answered are still returned and the failures are still not reported; if none answers it throws the provider's exception (one provider) or an `AggregateException` (several). A provider's own client timeout no longer aborts the whole search as if the caller had cancelled; only the caller's `CancellationToken` does. **Breaking** by observation: code that treated an empty list from a failing sole provider as "no results" now sees an exception. Migration: catch it where an empty list was handled, or keep a second provider.
- **A sitemap file that times out is skipped like any other that cannot be fetched.** With a client timeout (`HttpClient.Timeout`) shorter than a child sitemap's response, `GetSitemapAsync` threw `TaskCanceledException` and lost the entries of the siblings that had been read, although the README says such a file yields no entries; `StreamSitemapAsync` delivered the earlier entries and then threw. Now only the caller's own cancellation (`CancellationToken`) propagates as `OperationCanceledException`; a timeout skips that file, keeps the rest, and the call returns normally (an empty result can still mean the fetch failed, as documented). **Breaking** by observation: code that caught the timeout exception around a sitemap call no longer sees one. Migration: compare the entry count with what the site should have, or give the client a timeout long enough for its slowest sitemap.
- **A sitemap index is followed once per distinct file.** `GetSitemapAsync` / `StreamSitemapAsync` only had a depth limit, so an index that listed itself twice cost 2,047 requests (2^11 - 1) and returned nothing, two indexes listing each other were fetched five or six times each, and a child listed twice yielded its entries twice. A sitemap file is now requested and read once per call (the address compared without its fragment, with the scheme and host in lower case), so the number of requests is bounded by the number of distinct files the input names, not by its shape.
- **A call stops at 50,000 distinct sitemap files** (the sitemaps.org limit for one index) by throwing `InvalidDataException`, rather than carrying on requesting whatever a broken or hostile index names. **Breaking** by observation only for an index that names more than the protocol allows: it used to be fetched without bound, and now the call throws (entries streamed before that point were already delivered). Migration: none for an index within the protocol.
- **The package links to the repository as its project site** (`PackageProjectUrl`) — its nuget.org page had no project link.

### Changed
- **The packages carry the MIT LICENSE text** (`LICENSE` at the package root) — the license expression alone gave no notice to ship with an app.
- **The nuget.org «Release Notes» of every package link to the GitHub release of its version**, whose notes are this CHANGELOG's section for that version.

### Dependencies
- `Microsoft.Extensions.DependencyInjection(.Abstractions)` 10.0.8 -> 10.0.13.
- Re-pinned third-party packages: 2 .NET servicing pins (Microsoft.Extensions) 10.0.13 -> 10.0.14 (the 10.0.14 security servicing release).

## [0.3.0] - 2026-09-30

### Changed

- **`GetRobotsAsync` follows RFC 9309 for a robots.txt it cannot read.** A `4xx` status (`401`, `403`, `410`, …) now
  means the file is unavailable and no rules apply (everything allowed); before, only `404` did and every other `4xx`
  disallowed the whole site. A `5xx` status, `429 Too Many Requests` and a connection failure still disallow
  everything.

### Fixed

- **A robots.txt request that times out now disallows everything, like a connection failure**, instead of throwing
  `TaskCanceledException` out of `GetRobotsAsync`. Cancelling the call through its token still throws.

## [0.2.4] - 2026-09-30

### Fixed

- **Every C# example in the README now compiles against the current API, and the test suite keeps it that way.** The
  `RobotsInfo` reference no longer shows a method without a body, the dependency-injection example no longer registers
  DuckDuckGo and SearchApi twice or relies on an undeclared `config`, and the API Reference type shapes are checked
  member by member against the library.
- **The README now describes what the library actually does.** Deduplication keeps the provider passed first, not the
  fastest; rate-limit retries apply only to a provider's own `HttpClient` and `Retry-After` is not capped; robots.txt
  answers other than 404 disallow everything; sitemap failures yield no entries; `StreamSitemapAsync` loads each file in
  full; the DI abstractions package is always a dependency.
- **`robots.txt` rules now apply to every user agent of a group that names several.** In `User-agent: A` /
  `User-agent: B` / `Disallow: /x`, only `B` received the rule, so `IsAllowed("/x", "A")` returned `true`. Consecutive
  `User-agent` lines now open one group, as RFC 9309 specifies, and `Rules` holds one entry per agent named.

## [0.2.3] - 2026-09-17

This file starts at 0.2.3. Changes in earlier releases were not recorded here; the commit history is
the record for them.
