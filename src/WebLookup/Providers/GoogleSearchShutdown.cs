namespace WebLookup;

// TODO: remove the Google Custom Search provider in the first release after January 1, 2027, when the API ends.
internal static class GoogleSearchShutdown
{
    internal const string Message =
        "Google ends the Custom Search JSON API on January 1, 2027 and accepts no new customers. " +
        "Use another provider; this type is removed in the first release after that date.";
}
