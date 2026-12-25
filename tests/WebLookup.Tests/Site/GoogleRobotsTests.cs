using WebLookup.Site;

namespace WebLookup.Tests.Site;

/// <summary>
/// Google's published robots.txt tests (<c>google/robotstxt</c>), one row per check. A row with a note is one where this
/// library answers otherwise on purpose; it must keep differing, so the note cannot outlive the difference.
/// </summary>
public class GoogleRobotsTests
{
    private sealed record Row(string Id, string Robots, string Agent, string Path, string Expected, string Note);

    private static readonly Lazy<List<Row>> Rows = new(Load);

    private static List<Row> Load()
    {
        var rows = new List<Row>();
        foreach (var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Site", "google-robotstxt.tsv")))
        {
            if (line.StartsWith('#') || line.StartsWith("id\t", StringComparison.Ordinal))
                continue;

            var cells = line.Split('\t');
            Assert.True(cells.Length == 6, $"row '{cells[0]}' has the columns id, robots, agent, path, expected, note");
            rows.Add(new Row(cells[0], cells[1].Replace("\\r", "\r").Replace("\\n", "\n"), cells[2], cells[3], cells[4], cells[5]));
        }

        return rows;
    }

    public static TheoryData<string> Ids() => new(Rows.Value.Select(r => r.Id));

    [Theory]
    [MemberData(nameof(Ids))]
    public void Answers_as_Google_does_unless_the_row_says_why_not(string id)
    {
        var row = Rows.Value.Single(r => r.Id == id);

        var answer = RobotsParser.Parse(row.Robots).IsAllowed(row.Path, row.Agent) ? "allow" : "disallow";

        if (row.Note.Length == 0)
            Assert.Equal(row.Expected, answer);
        else
            Assert.NotEqual(row.Expected, answer);
    }

    /// <summary>The numbers the README states.</summary>
    [Fact]
    public void The_counts_are_the_ones_the_README_states()
    {
        Assert.Equal(140, Rows.Value.Count);
        Assert.Equal(5, Rows.Value.Count(r => r.Note.Length > 0));
        Assert.All(Rows.Value.Where(r => r.Note.Length > 0), r => Assert.StartsWith("choice:", r.Note, StringComparison.Ordinal));
    }

    [Fact]
    public void A_user_agent_line_names_the_word_before_the_first_space()
    {
        var robots = RobotsParser.Parse("User-agent: Foo Bar\nDisallow: /x");

        Assert.Equal(["Foo"], robots.UserAgents);
        Assert.False(robots.IsAllowed("/x", "Foo"));
    }
}
