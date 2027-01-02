using System.Globalization;
using ShellDocs.Core;

namespace ShellDocs.Components;

// The "Edit this page" link and "Last updated" date shown under a docs page (DocsPageMeta).
internal static class PageMetadata
{
    public const string PathToken = "{path}";
    public const string EditUrlKey = "editUrl";
    public const string LastUpdatedKey = "lastUpdated";

    // Unambiguous ISO 8601 forms only, so "01/12/2026" never means two different days.
    private static readonly string[] DateFormats =
    {
        "yyyy-MM-dd",
        "yyyy-MM-ddTHH:mm",
        "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-ddTHH:mm:ss.FFFFFFF",
        "yyyy-MM-ddTHH:mmK",
        "yyyy-MM-ddTHH:mm:ssK",
        "yyyy-MM-ddTHH:mm:ss.FFFFFFFK",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd HH:mm:ssK",
    };

    // The page's file relative to the content root, with forward slashes ("docs/v2.0/intro.md").
    public static string? SourcePath(string contentRoot, string? filePath)
    {
        if (string.IsNullOrEmpty(filePath) || string.IsNullOrEmpty(contentRoot)) return null;
        var relative = Path.GetRelativePath(Path.GetFullPath(contentRoot), Path.GetFullPath(filePath));
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return null;
        return relative.Replace('\\', '/');
    }

    // Replaces {path} with the source path, each segment URL-escaped.
    public static string FormatEditUrl(string template, string sourcePath)
    {
        var escaped = string.Join('/', sourcePath.Split('/').Select(Uri.EscapeDataString));
        return template.Replace(PathToken, escaped, StringComparison.Ordinal);
    }

    // Frontmatter `editUrl` wins: false hides the link, a URL replaces the template.
    public static string? EditUrl(string? template, string contentRoot, NavigationNode node)
    {
        if (node.Kind != NodeKind.Page) return null;
        var sourcePath = SourcePath(contentRoot, node.Path);
        if (node.Frontmatter.TryGetValue(EditUrlKey, out var raw) && raw is not null)
        {
            var value = Convert.ToString(raw, CultureInfo.InvariantCulture)?.Trim();
            if (IsFalse(value)) return null;
            if (!string.IsNullOrEmpty(value))
                return sourcePath is null ? value : FormatEditUrl(value, sourcePath);
        }
        if (string.IsNullOrWhiteSpace(template) || sourcePath is null) return null;
        return FormatEditUrl(template.Trim(), sourcePath);
    }

    // Hidden: `lastUpdated: false`. Date: a valid ISO date; anything else is ignored.
    public static (bool Hidden, DateTimeOffset? Date) FrontmatterLastUpdated(IReadOnlyDictionary<string, object?> frontmatter)
    {
        if (!frontmatter.TryGetValue(LastUpdatedKey, out var raw) || raw is null) return (false, null);
        switch (raw)
        {
            case DateTimeOffset dto: return (false, dto);
            case DateTime dt: return (false, new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc)));
        }
        var value = Convert.ToString(raw, CultureInfo.InvariantCulture)?.Trim();
        if (IsFalse(value)) return (true, null);
        return (false, ParseDate(value));
    }

    public static DateTimeOffset? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return DateTimeOffset.TryParseExact(value.Trim(), DateFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var date)
            ? date
            : null;
    }

    // The page's own date: frontmatter first, then git (if enabled and known).
    public static DateTimeOffset? LastUpdated(NavigationNode node, string contentRoot, IReadOnlyDictionary<string, DateTimeOffset>? gitDates)
    {
        if (node.Kind != NodeKind.Page) return null;
        var (hidden, date) = FrontmatterLastUpdated(node.Frontmatter);
        if (hidden) return null;
        if (date is not null) return date;
        if (gitDates is null || SourcePath(contentRoot, node.Path) is not { } sourcePath) return null;
        return gitDates.TryGetValue(sourcePath, out var git) ? git : null;
    }

    // "1 December 2026", whatever the server's culture. The day is the one in the date's own offset.
    public static string FormatDate(DateTimeOffset date)
        => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    // The <time datetime> value.
    public static string DateTimeAttribute(DateTimeOffset date)
        => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static bool IsFalse(string? value) => string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);
}
