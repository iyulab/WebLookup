namespace WebLookup.Tools;

/// <summary>
/// One result of the <c>web_search</c> tool. The title and snippet are written by the page's author: untrusted text.
/// </summary>
public sealed record WebSearchHit
{
    /// <summary>The page title as the search engine reports it.</summary>
    public required string Title { get; init; }

    /// <summary>The page address.</summary>
    public required string Url { get; init; }

    /// <summary>The search engine's short excerpt of the page; null when it gave none.</summary>
    public string? Snippet { get; init; }
}
