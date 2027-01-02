using System.Net;

namespace WebLookup;

/// <summary>What <see cref="SiteExplorer.GetSitemapAsync(Uri, CancellationToken)"/> read, and what it could not read.</summary>
public sealed record SitemapResult
{
    /// <summary>The entries of every file that was read, in document order.</summary>
    public IReadOnlyList<SitemapEntry> Entries { get; init; } = [];

    /// <summary>The sitemap files that were named but not read. Their pages are missing from <see cref="Entries"/>.</summary>
    public IReadOnlyList<SitemapFailure> Failures { get; init; } = [];

    /// <summary>
    /// Whether every sitemap file was read. When it is <see langword="false"/>, a page that is not in <see cref="Entries"/>
    /// may still be on the site.
    /// </summary>
    public bool IsComplete => Failures.Count == 0;
}

/// <summary>A sitemap file that could not be read, and why.</summary>
public sealed record SitemapFailure
{
    /// <summary>The file's address, as the index wrote it.</summary>
    public required string Url { get; init; }

    /// <summary>The status of the server's last answer; <see langword="null"/> when none came.</summary>
    public HttpStatusCode? StatusCode { get; init; }

    /// <summary>How long the server's last answer asked to wait (<c>Retry-After</c>); <see langword="null"/> when it did not say.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>
    /// What ended the reading: a connection failure, a timeout, a body that is not a sitemap, or a reason not to request the
    /// file at all. <see langword="null"/> when the status code says it.
    /// </summary>
    public Exception? Failure { get; init; }
}
