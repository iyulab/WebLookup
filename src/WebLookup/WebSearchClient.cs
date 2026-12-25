using System.Runtime.ExceptionServices;

namespace WebLookup;

/// <summary>
/// Searches several providers at once and merges their results without duplicates. One failing provider leaves the others' results; when every provider fails the search throws.
/// </summary>
public sealed class WebSearchClient : IDisposable
{
    // The constant of reciprocal rank fusion: large enough that the first places of one provider do not outweigh
    // an address several providers agree on.
    private const double RankConstant = 60;

    private readonly ISearchProvider[] _providers;

    /// <summary>
    /// The options used by the <see cref="SearchAsync(string, CancellationToken)"/> overload.
    /// </summary>
    public WebSearchOptions Options { get; set; } = new();

    /// <summary>
    /// Creates a client over the providers.
    /// </summary>
    /// <param name="providers">The providers to search; none gives an empty result.</param>
    public WebSearchClient(params ISearchProvider[] providers)
    {
        _providers = providers;
    }

    /// <summary>
    /// Searches every provider with <see cref="Options"/>.
    /// </summary>
    /// <param name="query">The search text; must contain something other than white space.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>The merged results (best first by the providers' ranks combined, duplicates by address removed).</returns>
    /// <exception cref="ArgumentException"><paramref name="query"/> is null, empty or white space.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The options ask for fewer than 1 result per provider.</exception>
    /// <exception cref="AggregateException">Every provider failed (several providers); with one provider its own exception is thrown.</exception>
    public async Task<IReadOnlyList<SearchResult>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        return await SearchAsync(query, Options, cancellationToken);
    }

    /// <summary>
    /// Searches every provider.
    /// </summary>
    /// <param name="query">The search text; must contain something other than white space.</param>
    /// <param name="options">The options for this search; <see cref="Options"/> when null.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>The merged results (best first by the providers' ranks combined, duplicates by address removed).</returns>
    /// <exception cref="ArgumentException"><paramref name="query"/> is null, empty or white space.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The options ask for fewer than 1 result per provider.</exception>
    /// <exception cref="AggregateException">Every provider failed (several providers); with one provider its own exception is thrown.</exception>
    public async Task<IReadOnlyList<SearchResult>> SearchAsync(
        string query,
        WebSearchOptions? options,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        options ??= Options;
        var count = options.MaxResultsPerProvider;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1, nameof(options));

        var tasks = _providers.Select(provider =>
            SafeSearchAsync(provider, query, count, cancellationToken));

        var outcomes = await Task.WhenAll(tasks);

        // One provider failing leaves the others' results; every provider failing is a failed search, not a search with
        // no hits - an empty list would tell the caller the web has nothing on the query.
        if (outcomes.Length > 0 && outcomes.All(o => o.Error is not null))
        {
            var errors = outcomes.Select(o => o.Error!).ToArray();
            if (errors.Length == 1)
            {
                ExceptionDispatchInfo.Capture(errors[0]).Throw();
            }

            throw new AggregateException("Every search provider failed.", errors);
        }

        return MergeByRank(outcomes.Select(o => o.Results));
    }

    // Reciprocal rank fusion. Listing one provider after the other would leave the later ones out of any caller that keeps
    // the first few results; the providers' own scores are not comparable, their ranks are.
    private static List<SearchResult> MergeByRank(IEnumerable<IReadOnlyList<SearchResult>> lists)
    {
        var merged = new Dictionary<string, (SearchResult Result, double Score)>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();

        foreach (var list in lists)
        {
            var inThisList = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var result in list)
            {
                var address = NormalizeUrl(result.Url);
                if (!inThisList.Add(address))
                    continue;

                var score = 1 / (RankConstant + inThisList.Count);
                if (merged.TryGetValue(address, out var known))
                {
                    merged[address] = (known.Result, known.Score + score);
                }
                else
                {
                    merged[address] = (result, score);
                    order.Add(address);
                }
            }
        }

        // A stable sort: equal scores keep the order of the providers.
        return order
            .Select(address => merged[address])
            .OrderByDescending(entry => entry.Score)
            .Select(entry => entry.Result)
            .ToList();
    }

    private static async Task<(IReadOnlyList<SearchResult> Results, Exception? Error)> SafeSearchAsync(
        ISearchProvider provider,
        string query,
        int count,
        CancellationToken cancellationToken)
    {
        try
        {
            return (await provider.SearchAsync(query, count, cancellationToken), null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Only the caller's own cancellation ends the search. A provider's HttpClient timeout is an
            // OperationCanceledException too, and is that provider failing.
            throw;
        }
        catch (Exception ex)
        {
            return ([], ex);
        }
    }

    internal static string NormalizeUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return url.ToLowerInvariant();

        var scheme = uri.Scheme.ToLowerInvariant();
        var host = uri.Host.ToLowerInvariant();
        var port = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
        var path = uri.AbsolutePath.TrimEnd('/');
        var query = uri.Query;

        return $"{scheme}://{host}{port}{path}{query}";
    }

    /// <summary>
    /// Disposes the providers.
    /// </summary>
    public void Dispose()
    {
        foreach (var provider in _providers)
        {
            if (provider is IDisposable disposable)
                disposable.Dispose();
        }
    }
}
