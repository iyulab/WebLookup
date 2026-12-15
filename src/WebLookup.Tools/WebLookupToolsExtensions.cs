using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace WebLookup.Tools;

/// <summary>
/// Registration of the WebLookup agent tools.
/// </summary>
public static class WebLookupToolsExtensions
{
    /// <summary>
    /// Registers <see cref="WebSearchTools"/> as a singleton over the <see cref="WebSearchClient"/> that
    /// <see cref="ServiceCollectionExtensions.AddWebLookup"/> registers. Call <c>AddWebLookup</c> too.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
    public static IServiceCollection AddWebLookupTools(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<WebSearchTools>();
        return services;
    }

    /// <summary>
    /// Offers the <c>web_search</c> tool from this MCP server (read-only, open-world), and registers
    /// <see cref="WebSearchTools"/> as with <see cref="AddWebLookupTools"/>. Call <c>AddWebLookup</c> too.
    /// </summary>
    /// <param name="builder">The MCP server builder.</param>
    /// <returns>The same builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    public static IMcpServerBuilder WithWebLookupTools(this IMcpServerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddWebLookupTools();
        return builder.WithTools<WebSearchTools>();
    }
}
