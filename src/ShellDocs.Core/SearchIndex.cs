namespace ShellDocs.Core;

// One entry per page and per h2/h3. Page entries carry plain-text body for body-only hits.
public sealed class SearchIndex
{
    public IReadOnlyList<SearchEntry> Entries { get; }

    public SearchIndex(IReadOnlyList<SearchEntry> entries) => Entries = entries;

    public static SearchIndex FromGraph(NavigationGraph graph) => FromGraph(graph, readHeadings: null);

    /* readHeadings turns a page's source into its headings, ids as rendered;
       AddShellDocs passes MarkdownRenderer.ReadHeadings. Without one the source is
       parsed with Markdig's auto identifiers, the same ids, but component tags
       aren't expanded, so headings inside them can shift a duplicate's number. */
    public static SearchIndex FromGraph(NavigationGraph graph, Func<string, IReadOnlyList<Heading>>? readHeadings)
    {
        var entries = new List<SearchEntry>();
        Walk(graph.Root, section: null, entries, readHeadings ?? MarkdownHeadings.Read);
        return new SearchIndex(entries);
    }

    private static void Walk(NavigationNode node, string? section, List<SearchEntry> acc,
        Func<string, IReadOnlyList<Heading>> readHeadings)
    {
        if (node.Kind == NodeKind.Page && !string.IsNullOrEmpty(node.Url))
        {
            acc.Add(new SearchEntry(
                Url: node.Url,
                Title: node.Title,
                Description: node.Description,
                Section: section,
                Kind: SearchEntryKind.Page,
                Body: ExtractBodyFromFile(node.Path)));

            // Headings normally populate only when a page renders; read them from
            // the source so the index isn't blank at startup.
            var headings = node.Headings.Count > 0
                ? node.Headings
                : ExtractHeadingsFromFile(node.Path, readHeadings);
            foreach (var h in headings.Where(h => h.Level == 2 || h.Level == 3))
            {
                acc.Add(new SearchEntry(
                    Url: node.Url + "#" + h.Id,
                    Title: h.Text,
                    Description: null,
                    Section: node.Title,
                    Kind: SearchEntryKind.Heading));
            }
        }

        var nextSection = node.Kind == NodeKind.Section && !string.IsNullOrEmpty(node.Title)
            ? node.Title
            : section;
        foreach (var child in node.Children)
        {
            Walk(child, nextSection, acc, readHeadings);
        }
    }

    private static IReadOnlyList<Heading> ExtractHeadingsFromFile(string? path, Func<string, IReadOnlyList<Heading>> readHeadings)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Array.Empty<Heading>();
        return readHeadings(File.ReadAllText(path));
    }

    private static string? ExtractBodyFromFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        return MarkdownPlainText.Extract(File.ReadAllText(path));
    }
}

public record SearchEntry(
    string Url,
    string Title,
    string? Description,
    string? Section,
    SearchEntryKind Kind,
    string? Body = null);

public enum SearchEntryKind { Page, Heading }
