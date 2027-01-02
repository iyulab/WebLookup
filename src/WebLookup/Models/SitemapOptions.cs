namespace WebLookup;

/// <summary>How <see cref="SiteExplorer"/> walks a sitemap and the files an index names.</summary>
public sealed class SitemapOptions
{
    /// <summary>
    /// The least time between two requests of one call. Give it <see cref="RobotsInfo.CrawlDelay"/> to keep the pace the
    /// site asks for. Default: none.
    /// </summary>
    public TimeSpan Delay { get; set; }

    /// <summary>
    /// How often one file is requested again after a 429, or after a 503 that says when to come back. The wait is the
    /// answer's <c>Retry-After</c>, or 1, 2, 4 … seconds when a 429 has none. Default 3; 0 never asks again.
    /// </summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>
    /// The longest wait before a file is requested again. A server that asks for more is not waited for, and the file is
    /// reported as not read. Default 60 seconds.
    /// </summary>
    public TimeSpan MaxRetryWait { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Called for each sitemap file that could not be read, when the walk reaches it. This is how
    /// <see cref="SiteExplorer.StreamSitemapAsync(Uri, SitemapOptions, CancellationToken)"/> says that its entries are not all.
    /// </summary>
    public Action<SitemapFailure>? OnFailure { get; set; }
}
