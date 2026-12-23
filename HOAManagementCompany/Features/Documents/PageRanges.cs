using System.Globalization;

namespace HOAManagementCompany.Features.Documents;

/// <summary>Parses page lists such as "3-5,9" (033).</summary>
public static class PageRanges
{
    /// <summary>
    /// The distinct pages in order, at most <paramref name="max"/> of them, or null when the text isn't a
    /// page list. Pages past <paramref name="pageCount"/> are dropped.
    /// </summary>
    public static IReadOnlyList<int>? Parse(string text, int pageCount, int max)
    {
        var pages = new SortedSet<int>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || !Page(ends[0], out var from))
                return null;
            var to = from;
            if (ends.Length == 2 && !Page(ends[1], out to))
                return null;
            if (to < from)
                (from, to) = (to, from);
            for (var page = from; page <= Math.Min(to, pageCount) && pages.Count < max; page++)
                pages.Add(page);
        }
        return pages.ToList();
    }

    private static bool Page(string text, out int page) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out page) && page >= 1;
}
