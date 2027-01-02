using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using WebLookup.Http;

namespace WebLookup.Site;

internal static class SitemapParser
{
    private const int MaxRecursionDepth = 10;

    // The sitemaps.org protocol lets one index list at most 50,000 sitemaps. A walk that has to fetch more than that
    // many files is not following an index within the protocol, and one call must not turn a hostile or broken index
    // into an unbounded stream of requests to whatever it names.
    internal const int MaxSitemapFiles = 50_000;

    public static async Task<SitemapResult> ReadAsync(
        HttpClient httpClient,
        Uri sitemapUri,
        SitemapOptions options,
        CancellationToken cancellationToken)
    {
        var entries = new List<SitemapEntry>();
        var failures = new List<SitemapFailure>();
        var walk = new Walk(options, MaxSitemapFiles, failure =>
        {
            failures.Add(failure);
            options.OnFailure?.Invoke(failure);
        });

        await foreach (var entry in StreamCoreAsync(httpClient, sitemapUri, depth: 0, walk, cancellationToken))
        {
            entries.Add(entry);
        }

        return new SitemapResult { Entries = entries, Failures = failures };
    }

    public static IAsyncEnumerable<SitemapEntry> StreamAsync(
        HttpClient httpClient,
        Uri sitemapUri,
        SitemapOptions options,
        CancellationToken cancellationToken)
    {
        return StreamAsync(httpClient, sitemapUri, options, MaxSitemapFiles, cancellationToken);
    }

    internal static IAsyncEnumerable<SitemapEntry> StreamAsync(
        HttpClient httpClient,
        Uri sitemapUri,
        SitemapOptions options,
        int maxSitemapFiles,
        CancellationToken cancellationToken)
    {
        return StreamCoreAsync(httpClient, sitemapUri, depth: 0, new Walk(options, maxSitemapFiles, options.OnFailure), cancellationToken);
    }

    /// <summary>The state of one call: which sitemap files were already requested, how many, and when the last one was.</summary>
    private sealed class Walk(SitemapOptions options, int maxSitemapFiles, Action<SitemapFailure>? onFailure)
    {
        private readonly HashSet<string> _requested = new(StringComparer.Ordinal);
        private long? _lastRequest;

        public int MaxRetries { get; } = options.MaxRetries;
        public TimeSpan MaxRetryWait { get; } = options.MaxRetryWait;
        private readonly TimeSpan _delay = options.Delay;

        public void Report(SitemapFailure failure) => onFailure?.Invoke(failure);

        /// <summary>Waits until <see cref="SitemapOptions.Delay"/> has passed since the last request, and at least <paramref name="wait"/>.</summary>
        public async Task PaceAsync(TimeSpan wait, CancellationToken cancellationToken)
        {
            if (_lastRequest is { } last && _delay - Stopwatch.GetElapsedTime(last) is var rest && rest > wait)
                wait = rest;
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, cancellationToken);
        }

        public void Requested() => _lastRequest = Stopwatch.GetTimestamp();

        /// <summary>
        /// Whether the file was already requested. A file listed twice, or an index that lists itself or an ancestor, is
        /// read once and yields its entries once.
        /// </summary>
        public bool WasRequested(Uri uri) => _requested.Contains(Key(uri));

        /// <summary>Records <paramref name="uri"/> as requested, within the limit on files.</summary>
        public void Request(Uri uri)
        {
            _requested.Add(Key(uri));
            if (_requested.Count > maxSitemapFiles)
            {
                throw new InvalidDataException(
                    $"The sitemap index names more than {maxSitemapFiles} distinct sitemap files (the sitemaps.org limit for one index); the walk was stopped.");
            }
        }

        // Uri has already lower-cased the scheme and host; the fragment names a place inside the document, not another one.
        private static string Key(Uri uri) => uri.GetComponents(UriComponents.AbsoluteUri & ~UriComponents.Fragment, UriFormat.UriEscaped);
    }

    private static async IAsyncEnumerable<SitemapEntry> StreamCoreAsync(
        HttpClient httpClient,
        Uri sitemapUri,
        int depth,
        Walk walk,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (walk.WasRequested(sitemapUri))
            yield break;

        if (depth > MaxRecursionDepth)
        {
            walk.Report(new SitemapFailure
            {
                Url = sitemapUri.OriginalString,
                Failure = new InvalidDataException($"The sitemap index is nested more than {MaxRecursionDepth} levels deep; this file was not requested.")
            });
            yield break;
        }

        walk.Request(sitemapUri);
        var (root, failure) = await FetchAsync(httpClient, sitemapUri, walk, cancellationToken);
        if (root is null)
        {
            walk.Report(failure!);
            yield break;
        }

        var ns = root.Name.Namespace;

        // Detect sitemapindex vs urlset
        if (root.Name.LocalName == "sitemapindex")
        {
            var childSitemapUrls = root
                .Elements(ns + "sitemap")
                .Select(e => e.Element(ns + "loc")?.Value.Trim())
                .Where(url => !string.IsNullOrEmpty(url));

            foreach (var childUrl in childSitemapUrls)
            {
                if (!IsAbsoluteWebAddress(childUrl))
                {
                    walk.Report(new SitemapFailure
                    {
                        Url = childUrl!,
                        Failure = new InvalidDataException("The index names a sitemap by something other than an absolute http or https address.")
                    });
                    continue;
                }

                var childUri = new Uri(childUrl, UriKind.Absolute);

                await foreach (var entry in StreamCoreAsync(httpClient, childUri, depth + 1, walk, cancellationToken))
                {
                    yield return entry;
                }
            }
        }
        else
        {
            foreach (var urlElement in root.Elements(ns + "url"))
            {
                var loc = urlElement.Element(ns + "loc")?.Value.Trim();
                if (!IsAbsoluteWebAddress(loc))
                    continue;

                DateTimeOffset? lastMod = null;
                var lastModStr = urlElement.Element(ns + "lastmod")?.Value;
                if (lastModStr is not null && DateTimeOffset.TryParse(lastModStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
                    lastMod = parsed;

                double? priority = null;
                var priorityStr = urlElement.Element(ns + "priority")?.Value;
                if (priorityStr is not null && double.TryParse(priorityStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedPriority))
                    priority = parsedPriority;

                yield return new SitemapEntry
                {
                    Url = loc,
                    LastModified = lastMod,
                    ChangeFrequency = urlElement.Element(ns + "changefreq")?.Value,
                    Priority = priority
                };
            }
        }
    }

    // A sitemap lists absolute http(s) addresses (the protocol requires a fully qualified, entity-escaped URL); an empty or
    // relative <loc> is not one a caller can fetch, so it is not an entry.
    private static bool IsAbsoluteWebAddress([NotNullWhen(true)] string? loc) =>
        Uri.TryCreate(loc, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    // The file's root element, or why there is none. A server that says "later" is asked again as the options allow.
    private static async Task<(XElement? Root, SitemapFailure? Failure)> FetchAsync(
        HttpClient httpClient,
        Uri uri,
        Walk walk,
        CancellationToken cancellationToken)
    {
        var wait = TimeSpan.Zero;
        for (var attempt = 0; ; attempt++)
        {
            await walk.PaceAsync(wait, cancellationToken);
            HttpStatusCode? status = null;
            try
            {
                walk.Requested();
                using var response = await httpClient.GetAsync(uri, cancellationToken);
                status = response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    var root = (await ReadXmlAsync(response, uri, cancellationToken)).Root;
                    return root?.Name.LocalName is "urlset" or "sitemapindex"
                        ? (root, null)
                        : throw new InvalidDataException($"The file is not a sitemap: its root element is <{root?.Name.LocalName}>.");
                }

                var retryAfter = RateLimitHandler.ParseRetryAfter(response);
                var mayRetry = status == HttpStatusCode.TooManyRequests
                    || (status == HttpStatusCode.ServiceUnavailable && retryAfter is not null);
                wait = retryAfter ?? TimeSpan.FromSeconds(Math.Pow(2, Math.Min(attempt, 30)));
                if (!mayRetry || attempt >= walk.MaxRetries || wait > walk.MaxRetryWait)
                    return (null, new SitemapFailure { Url = uri.OriginalString, StatusCode = status, RetryAfter = retryAfter });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The caller's own cancellation propagates. An HttpClient timeout is also an OperationCanceledException, but the
                // caller's token is not cancelled then: the file cannot be read, like any other that fails.
                throw;
            }
            catch (Exception ex)
            {
                return (null, new SitemapFailure { Url = uri.OriginalString, StatusCode = status, Failure = ex });
            }
        }
    }

    private static async Task<XDocument> ReadXmlAsync(HttpResponseMessage response, Uri uri, CancellationToken cancellationToken)
    {
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken);

        // Handle gzip-compressed sitemaps
        if (uri.AbsolutePath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ||
            response.Content.Headers.ContentEncoding.Contains("gzip"))
        {
            await using var gzipStream = new GZipStream(stream, CompressionMode.Decompress);
            return await XDocument.LoadAsync(gzipStream, LoadOptions.None, cancellationToken);
        }

        return await XDocument.LoadAsync(stream, LoadOptions.None, cancellationToken);
    }
}
