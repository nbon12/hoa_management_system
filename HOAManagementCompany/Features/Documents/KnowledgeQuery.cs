namespace HOAManagementCompany.Features.Documents;

/// <summary>
/// Turns what someone typed into Postgres full-text queries (033 FR-005): common words dropped, each
/// remaining word widened with the words that mean the same here. Only letters and digits survive, each
/// inside quotes, so search operators in the input are plain text and can't break the query.
/// </summary>
/// <param name="AnyOf">Matches a page with any of the words.</param>
/// <param name="AllOf">Matches a page with all of them; such pages rank first.</param>
public sealed record KnowledgeQuery(string AnyOf, string AllOf)
{
    public const int MaxLength = 400;
    private const int MaxConcepts = 16;

    /// <summary>
    /// Words that mean the same in most associations. Kept to true equivalents: a loose group makes
    /// every search worse.
    /// </summary>
    public static readonly string[][] BuiltInGroups =
    [
        ["assessment", "assessments", "dues", "hoa fee", "hoa fees"],
        ["declaration", "ccr", "ccrs", "cc r", "cc rs", "covenants"],
        ["limited common element", "limited common elements", "lce"],
        ["common element", "common elements", "common area", "common areas"],
        ["trash", "garbage", "refuse", "waste"],
        ["fence", "fencing"],
        ["clubhouse", "community center"],
        ["leasing", "lease", "rental", "rent", "tenant"],
        ["pet", "dog", "cat", "animal"],
        ["parking", "vehicle", "towing"],
        ["landscaping", "landscape", "mowing", "lawn"],
        ["roof", "roofing", "shingle"],
        ["stormwater", "drainage", "retention pond"],
        ["architectural", "arc", "acc"],
        ["fine", "fines", "penalty"],
        ["insurance", "insure", "coverage"],
        ["snow", "ice removal"],
        ["sign", "signage"],
    ];

    // Words that say nothing about the subject. Postgres drops most of these itself; the question
    // words are here so "who pays for the fence" is a search for pay and fence.
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "about", "an", "and", "any", "are", "as", "at", "be", "been", "by", "can", "could", "did", "do", "does",
        "for", "from", "had", "has", "have", "he", "her", "his", "how", "i", "if", "in", "into", "is", "it", "its",
        "may", "me", "my", "no", "not", "of", "on", "or", "our", "s", "she", "should", "so", "t", "tell", "than",
        "that", "the", "their", "them", "then", "there", "these", "they", "this", "those", "to", "us", "was", "we",
        "were", "what", "when", "where", "which", "who", "whom", "whose", "why", "will", "with", "would", "you", "your",
    };

    /// <summary>Null when nothing searchable is left.</summary>
    public static KnowledgeQuery? Parse(string? text, IEnumerable<IReadOnlyList<string>>? communityGroups = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var (words, joined) = Split(text.Length > MaxLength ? text[..MaxLength] : text);
        if (words.Count == 0)
            return null;

        var groups = BuiltInGroups.Concat(communityGroups ?? [])
            .Select(g => g.Select(term => (IReadOnlyList<string>)Words(term)).Where(t => t.Count > 0).ToList())
            .Where(g => g.Count > 1)
            .ToList();

        var concepts = new List<string>();
        for (var i = 0; i < words.Count && concepts.Count < MaxConcepts;)
        {
            // The longest group term starting here wins, so "common area" beats "common".
            var matches = groups
                .SelectMany(g => g.Where(term => StartsAt(words, i, term)).Select(term => (Group: g, term.Count)))
                .ToList();
            var length = matches.Count == 0 ? 1 : matches.Max(m => m.Count);
            if (matches.Count == 0)
            {
                // A number such as 3.2 or 1,500 is one thing to look for.
                var end = i + 1;
                while (end < words.Count && joined[end])
                    end++;
                if (!StopWords.Contains(words[i]))
                    concepts.Add(end - i == 1 ? Phrase([words[i]]) : $"({Phrase(words.GetRange(i, end - i))})");
                i = end;
                continue;
            }

            var alternatives = matches.Where(m => m.Count == length).SelectMany(m => m.Group)
                .Append(words.GetRange(i, length))
                .Select(Phrase).Distinct(StringComparer.Ordinal);
            concepts.Add($"({string.Join(" | ", alternatives)})");
            i += length;
        }

        concepts = concepts.Distinct(StringComparer.Ordinal).ToList();
        return concepts.Count == 0
            ? null
            : new KnowledgeQuery(string.Join(" | ", concepts), string.Join(" & ", concepts));
    }

    private static bool StartsAt(List<string> words, int index, IReadOnlyList<string> term) =>
        index + term.Count <= words.Count && term.Select((w, k) => SameWord(words[index + k], w)).All(same => same);

    /// <summary>"shingles" finds the group that says "shingle", and the other way round. "Due" isn't one of the dues.</summary>
    private static bool SameWord(string a, string b) => a == b || ((a == b + "s" || b == a + "s") && a != "due" && b != "due");

    private static string Phrase(IReadOnlyList<string> words) => string.Join(" <-> ", words.Select(w => $"'{w}'"));

    /// <summary>Lower-case runs of letters and digits.</summary>
    public static List<string> Words(string text) => Split(text).Words;

    /// <summary>The words, and for each whether it continues a number after a single point or comma.</summary>
    private static (List<string> Words, List<bool> Joined) Split(string text)
    {
        var words = new List<string>();
        var joined = new List<bool>();
        for (var i = 0; i < text.Length;)
        {
            if (!char.IsLetterOrDigit(text[i]))
            {
                i++;
                continue;
            }
            var start = i;
            while (i < text.Length && char.IsLetterOrDigit(text[i]))
                i++;
            words.Add(text[start..i].ToLowerInvariant());
            joined.Add(start >= 2 && text[start - 1] is ('.' or ',') && char.IsAsciiDigit(text[start - 2]) && char.IsAsciiDigit(text[start]));
        }
        return (words, joined);
    }
}
