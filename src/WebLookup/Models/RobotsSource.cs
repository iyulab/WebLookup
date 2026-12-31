namespace WebLookup;

/// <summary>
/// Where the rules of a <see cref="RobotsInfo"/> come from.
/// </summary>
public enum RobotsSource
{
    /// <summary>The site's robots.txt was read; the rules are the site's own.</summary>
    File = 0,

    /// <summary>The site has no robots.txt (a 4xx status other than 429), so everything is allowed.</summary>
    NoFile = 1,

    /// <summary>
    /// The robots.txt could not be read (a 5xx status, 429, a failed or refused connection, a timeout). RFC 9309 asks a crawler
    /// to stay away then, so everything is disallowed, but the site did not say so.
    /// </summary>
    Unreachable = 2
}
