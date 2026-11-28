namespace Kinshout.Api.Services;

/// <summary>
/// Picks the stories for one private Kinoiserie Express from clips we already store.
/// Source views and source engagement decide the order. Simulated counts are not on the candidate.
/// </summary>
public static class ExpressEditionSelector
{
    public const int StoryCount = 5;
    public const int MinimumBeforeWidening = 4;
    public const int CategoryCap = 2;
    public const string PlaceholderBody = "Discussion partagée depuis une source externe.";

    public static ExpressSelection Select(IReadOnlyList<ExpressStoryCandidate> candidates, DateTime utcNow)
    {
        var ready = candidates.Where(CanTell).ToList();
        var day = ready.Where(item => item.ArrivedAt >= utcNow.AddHours(-24)).ToList();
        var widened = day.Count < MinimumBeforeWidening;
        var pool = widened
            ? ready.Where(item => item.ArrivedAt >= utcNow.AddHours(-48)).ToList()
            : day;

        var chosen = new List<ExpressStoryCandidate>();
        var sport = 0;
        var music = 0;
        foreach (var item in pool.OrderByDescending(item => item.SourceViews)
                     .ThenByDescending(item => item.SourceEngagement)
                     .ThenByDescending(item => item.ArrivedAt))
        {
            if (chosen.Count >= StoryCount)
                break;

            var category = CategoryOf(item);
            if (category == "sport" && sport >= CategoryCap)
                continue;
            if (category == "musique" && music >= CategoryCap)
                continue;
            if (chosen.Any(kept => ImportedStoryMatch.IsNearCopy(item.Title, item.Body, kept.Title, kept.Body)))
                continue;

            chosen.Add(item);
            if (category == "sport")
                sport++;
            if (category == "musique")
                music++;
        }

        return new ExpressSelection(widened, chosen);
    }

    public static bool CanTell(ExpressStoryCandidate item)
    {
        if (item.Blocked || item.ArrivedAt is null)
            return false;
        if (!IsHostedVideo(item.VideoUrl))
            return false;

        var body = item.Body.Trim();
        return body.Length >= 40
            && !body.Equals(PlaceholderBody, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsHostedVideo(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && url.Contains("/api/videos/", StringComparison.OrdinalIgnoreCase)
        && url.Contains("/stream", StringComparison.OrdinalIgnoreCase);

    public static string CategoryOf(ExpressStoryCandidate item)
    {
        var slug = (item.CommunitySlug ?? "")
            .Replace("k/", "", StringComparison.OrdinalIgnoreCase)
            .Trim()
            .ToLowerInvariant();
        var blob = $"{item.Title} {item.Body}".ToLowerInvariant();

        if (slug == "sport" || Has(blob, "football", "match ", "léopard", "leopard", "tp mazembe"))
            return "sport";
        if (slug == "musique" || Has(blob, "concert", "spectacle", "acoustique", "album", "clip officiel"))
            return "musique";
        if (slug == "foi" && blob.Contains("diaspora", StringComparison.Ordinal))
            return "diaspora";
        if (slug is "humour" or "ville" or "culture" or "mode" or "influence" or "foi" or "diaspora")
            return slug;
        if (blob.Contains("diaspora", StringComparison.Ordinal))
            return "diaspora";

        return slug.Length == 0 ? "societe" : slug;
    }

    public static string CategoryLabel(string category) => category switch
    {
        "musique" => "Musique",
        "sport" => "Sport",
        "humour" => "Humour",
        "ville" => "Ville",
        "culture" => "Culture",
        "mode" => "Mode",
        "diaspora" => "Diaspora",
        "influence" => "Influence",
        "foi" => "Foi",
        _ => "Société",
    };

    public static string Headline(string title)
    {
        var builder = new System.Text.StringBuilder(title.Length);
        foreach (var character in title)
        {
            if (char.IsSurrogate(character))
                continue;
            builder.Append(character);
        }

        var text = string.Join(' ', builder.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > 0 && char.IsLower(text[0]))
            text = char.ToUpper(text[0]) + text[1..];
        const int max = 86;
        if (text.Length <= max)
            return text;

        var cut = text[..max];
        var space = cut.LastIndexOf(' ');
        return (space > 40 ? cut[..space] : cut).TrimEnd() + "…";
    }

    private static bool Has(string blob, params string[] needles) =>
        needles.Any(needle => blob.Contains(needle, StringComparison.Ordinal));
}

public sealed record ExpressStoryCandidate(
    Guid Id,
    string Title,
    string Body,
    string? CommunitySlug,
    string? Author,
    string? VideoUrl,
    DateTime? ArrivedAt,
    long SourceViews,
    int SourceEngagement,
    bool Blocked = false);

public sealed record ExpressSelection(bool WidenedTo48Hours, IReadOnlyList<ExpressStoryCandidate> Stories);
