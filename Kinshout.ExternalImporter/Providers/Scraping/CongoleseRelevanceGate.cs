using System.Globalization;
using System.Text;

namespace Kinshout.ExternalImporter.Providers.Scraping;

/// <summary>
/// Mandatory eligibility gate for automatically discovered publications.
/// A search query, a source account, a hashtag, the French language, or
/// engagement cannot establish Congolese relevance on their own.
/// Only <see cref="CongoleseRelevanceStatus.Relevant"/> may be imported.
/// </summary>
internal static class CongoleseRelevanceGate
{
    internal enum CongoleseRelevanceStatus
    {
        Relevant,
        NotRelevant,
        Uncertain,
    }

    internal sealed record CongoleseRelevanceAssessment(
        CongoleseRelevanceStatus Status,
        string? ConnectionType,
        string? Evidence,
        IReadOnlyList<string> Entities,
        string? RejectionReason);

    public static bool MayPublish(CongoleseRelevanceAssessment assessment) =>
        assessment.Status == CongoleseRelevanceStatus.Relevant;

    public static bool Admit(string? location, string? title, string? body, int? engagementScore = null)
    {
        var assessment = Assess(title, body, location, engagementScore);
        Record(assessment, title ?? body);
        return MayPublish(assessment);
    }

    public static void Record(CongoleseRelevanceAssessment assessment, string? label)
    {
        if (assessment.Status == CongoleseRelevanceStatus.Relevant)
            return;

        var text = string.IsNullOrWhiteSpace(label) ? "(no title)" : label.Trim();
        if (text.Length > 80)
            text = text[..80];
        Console.WriteLine($"  Congolese relevance {assessment.Status} ({assessment.RejectionReason}): {text}");
    }

    public static CongoleseRelevanceAssessment Assess(
        string? title,
        string? body,
        string? location = null,
        int? engagementScore = null)
    {
        _ = engagementScore;
        var raw = string.Join(" ", new[] { location, title, body }.Where(part => !string.IsNullOrWhiteSpace(part)));
        if (string.IsNullOrWhiteSpace(raw))
            return Reject(CongoleseRelevanceStatus.Uncertain, "missing-subject");

        if (KinshasaSocialPostFilter.LooksLikeCongoBrazzaville(raw))
            return Reject(CongoleseRelevanceStatus.NotRelevant, "republic-of-congo");

        var folded = Fold(raw);
        var betting = IsBetting(folded);
        var safetyReport = betting && IsGamblingSafetyReport(folded);
        if (betting && !safetyReport)
            return Reject(CongoleseRelevanceStatus.NotRelevant, "betting");

        var matches = FindSignals(folded);
        var prose = matches.Where(match => !match.Hashtag).ToList();
        if (prose.Count == 0)
        {
            if (betting)
                return Reject(CongoleseRelevanceStatus.NotRelevant, "betting");
            if (matches.Count > 0 || CongoIsOnlyHashtag(folded))
                return Reject(CongoleseRelevanceStatus.NotRelevant, "hashtag-only");
            if (ContainsTerm(folded, "congo"))
                return Reject(CongoleseRelevanceStatus.Uncertain, "incidental-mention");
            if (ForeignSport.Any(term => ContainsTerm(folded, term)))
                return Reject(CongoleseRelevanceStatus.NotRelevant, "foreign-sport");
            if (ForeignPlaces.Any(term => ContainsTerm(folded, term)))
                return Reject(CongoleseRelevanceStatus.NotRelevant, "foreign-news");
            return Reject(CongoleseRelevanceStatus.NotRelevant, "no-congolese-connection");
        }

        if (betting)
            return Accept("public-safety", prose);

        var abroad = ForeignPlaces.Any(term => ContainsTerm(folded, term));
        var connection = prose[0].Connection;
        if (prose.Any(match => match.Connection == "city"))
            connection = "city";
        else if (ForeignSport.Any(term => ContainsTerm(folded, term)) || prose.Any(match => match.Connection == "sport"))
            connection = "sport";
        else if (abroad && prose.All(match => !match.Term.Contains("paris", StringComparison.Ordinal)))
            connection = "diaspora";

        return Accept(connection, prose);
    }

    private static CongoleseRelevanceAssessment Accept(string connection, List<SignalMatch> prose)
    {
        var entities = prose
            .Select(match => match.Term)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return new CongoleseRelevanceAssessment(
            CongoleseRelevanceStatus.Relevant,
            connection,
            prose[0].Excerpt,
            entities,
            null);
    }

    private static CongoleseRelevanceAssessment Reject(CongoleseRelevanceStatus status, string reason) =>
        new(status, null, null, [], reason);

    private readonly record struct SignalMatch(string Term, string Connection, bool Hashtag, string Excerpt);

    private static List<SignalMatch> FindSignals(string folded)
    {
        var found = new List<SignalMatch>();
        foreach (var signal in Signals)
        {
            var index = 0;
            while ((index = IndexOfTerm(folded, signal.Term, index)) >= 0)
            {
                var hashtag = index > 0 && folded[index - 1] == '#';
                var start = Math.Max(0, index - 24);
                var end = Math.Min(folded.Length, index + signal.Term.Length + 24);
                found.Add(new SignalMatch(signal.Term, signal.Connection, hashtag, folded[start..end].Trim()));
                index += signal.Term.Length;
            }
        }

        return found;
    }

    private static bool IsBetting(string folded) =>
        BettingTerms.Any(term => ContainsTerm(folded, term));

    private static bool IsGamblingSafetyReport(string folded)
    {
        if (PromotionalTerms.Any(term => ContainsTerm(folded, term)))
            return false;
        return SafetyTerms.Any(term => ContainsTerm(folded, term));
    }

    private static bool CongoIsOnlyHashtag(string folded)
    {
        var index = 0;
        var saw = false;
        while ((index = IndexOfTerm(folded, "congo", index)) >= 0)
        {
            saw = true;
            if (index == 0 || folded[index - 1] != '#')
                return false;
            index += "congo".Length;
        }

        return saw;
    }

    private static bool ContainsTerm(string folded, string term) =>
        IndexOfTerm(folded, term, 0) >= 0;

    private static int IndexOfTerm(string folded, string term, int start)
    {
        var index = start;
        while ((index = folded.IndexOf(term, index, StringComparison.Ordinal)) >= 0)
        {
            var before = index == 0 || !char.IsLetterOrDigit(folded[index - 1]);
            var afterIndex = index + term.Length;
            var after = afterIndex >= folded.Length || !char.IsLetterOrDigit(folded[afterIndex]);
            if (before && after)
                return index;
            index += term.Length;
        }

        return -1;
    }

    private static string Fold(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString();
    }

    private static readonly (string Term, string Connection)[] Signals =
    [
        ("american in paris", "culture"),
        ("americain a paris", "culture"),
        ("republique democratique du congo", "country"),
        ("democratic republic of the congo", "country"),
        ("republique democratique", "country"),
        ("congo-kinshasa", "country"),
        ("congo kinshasa", "country"),
        ("au congo", "country"),
        ("en congo", "country"),
        ("du congo", "country"),
        ("ferre gola", "culture"),
        ("koffi olomide", "culture"),
        ("jb mpiana", "culture"),
        ("rumba congolaise", "culture"),
        ("congolaises", "community"),
        ("congolaise", "community"),
        ("congolais", "community"),
        ("kinoises", "community"),
        ("kinoise", "community"),
        ("kinois", "community"),
        ("kinshasa", "city"),
        ("lubumbashi", "city"),
        ("kisangani", "city"),
        ("mbuji-mayi", "city"),
        ("mbuji mayi", "city"),
        ("kolwezi", "city"),
        ("mbandaka", "city"),
        ("goma", "city"),
        ("bukavu", "city"),
        ("kananga", "city"),
        ("matadi", "city"),
        ("kikwit", "city"),
        ("bunia", "city"),
        ("uvira", "city"),
        ("butembo", "city"),
        ("gombe", "city"),
        ("limete", "city"),
        ("ngaliema", "city"),
        ("masina", "city"),
        ("ndjili", "city"),
        ("matonge", "city"),
        ("kimbanseke", "city"),
        ("bandalungwa", "city"),
        ("kasa-vubu", "city"),
        ("lingala", "language"),
        ("kikongo", "language"),
        ("tshiluba", "language"),
        ("ciluba", "language"),
        ("ndombolo", "culture"),
        ("sapologie", "culture"),
        ("sapeur", "culture"),
        ("la sape", "culture"),
        ("ipupa", "culture"),
        ("fally", "culture"),
        ("werrason", "culture"),
        ("innoss", "culture"),
        ("kuminga", "sport"),
        ("mudiay", "sport"),
        ("biyombo", "sport"),
        ("rd congo", "country"),
        ("rdc", "country"),
        ("drc", "country"),
    ];

    private static readonly string[] ForeignPlaces =
    [
        "paris",
        "parisiens",
        "parisien",
        "parisienne",
        "bruxelles",
        "bruxellois",
        "belgique",
        "montreal",
        "johannesburg",
        "londres",
        "lyon",
        "marseille",
    ];

    private static readonly string[] ForeignSport =
    [
        "nba",
        "psg",
        "ligue 1",
        "premier league",
    ];

    private static readonly string[] BettingTerms =
    [
        "pari sportif",
        "paris sportifs",
        "pari gagnant",
        "parier",
        "parieur",
        "parieurs",
        "teamparieur",
        "bookmaker",
        "casino",
        "betting",
        "1xbet",
        "bet365",
        "betwinner",
        "melbet",
        "pronostic",
        "code promo",
    ];

    private static readonly string[] PromotionalTerms =
    [
        "code promo",
        "a la cle",
        "poses",
        "parieur",
        "bookmaker",
        "1xbet",
        "bet365",
        "cliquez",
        "gagnez",
    ];

    private static readonly string[] SafetyTerms =
    [
        "mise en garde",
        "met en garde",
        "arnaque",
        "escroquerie",
        "addiction",
        "mineurs",
        "illegaux",
        "illegal",
        "interdits",
        "interdit",
        "reglementation",
    ];
}
