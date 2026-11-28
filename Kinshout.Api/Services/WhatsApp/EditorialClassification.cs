namespace Kinshout.Api.Services.WhatsApp;

/// <summary>
/// Supplementary labels for WhatsApp selection. They do not replace the stored topic or community.
/// </summary>
public static class EditorialClassification
{
    public static IReadOnlySet<string> Labels(string? topic, string? community, string? title)
    {
        var labels = new HashSet<string>(StringComparer.Ordinal);
        AddTopic(labels, topic);
        AddTopic(labels, community);
        AddTitle(labels, title);
        return labels;
    }

    public static bool Matches(string category, IReadOnlySet<string> labels) => category switch
    {
        "essentiel" => Overlaps(labels, "city", "transport", "education", "business", "sport", "health", "technology", "news"),
        "buzz" => Overlaps(labels, "buzz", "humour", "insolite"),
        "insolite" => Overlaps(labels, "humour", "insolite"),
        "musique" => Overlaps(labels, "music", "culture", "sport", "entertainment"),
        "fierte" => Overlaps(labels, "pride"),
        "culture" => Overlaps(labels, "culture", "entertainment", "music"),
        _ => false,
    };

    public static TimeSpan Preferred(string category) => category switch
    {
        "essentiel" => TimeSpan.FromHours(24),
        "buzz" => TimeSpan.FromHours(48),
        "insolite" => TimeSpan.FromHours(72),
        "fierte" => TimeSpan.FromDays(7),
        _ => TimeSpan.FromDays(7),
    };

    public static TimeSpan FallbackWindow(string category) => category switch
    {
        "essentiel" => TimeSpan.FromHours(48),
        "buzz" => TimeSpan.FromHours(72),
        "insolite" => TimeSpan.FromDays(7),
        "fierte" => TimeSpan.FromDays(30),
        _ => TimeSpan.FromDays(14),
    };

    /// <summary>Formatter key used when the requested category has no candidate of its own.</summary>
    public static string? FallbackFormatter(string category) => category switch
    {
        "essentiel" => "musique",
        "buzz" => "musique",
        "insolite" => "musique",
        "fierte" => "musique",
        _ => null,
    };

    public static bool IsOutsideTheCongo(string? title)
    {
        var text = (title ?? "").ToLowerInvariant();
        var foreign = Contains(text, "paris", "france", "bruxelles", "belgique", "nba");
        var local = Contains(text, "kinshasa", "congo", "rdc", "congol", "kinois", "lubumbashi", "goma", "kisangani", "mbuji");
        return foreign && !local;
    }

    private static void AddTopic(HashSet<string> labels, string? value)
    {
        switch (Normalize(value))
        {
            case "ville": labels.Add("city"); break;
            case "education": labels.Add("education"); break;
            case "transport": labels.Add("transport"); break;
            case "economie": labels.Add("business"); break;
            case "sport": labels.Add("sport"); break;
            case "sante": labels.Add("health"); break;
            case "societe": labels.Add("news"); break;
            case "tech": labels.Add("technology"); break;
            case "musique":
            case "classiques": labels.Add("music"); break;
            case "culture":
                labels.Add("culture");
                labels.Add("entertainment");
                break;
            case "humour":
                labels.Add("humour");
                labels.Add("insolite");
                break;
            case "influence": labels.Add("buzz"); break;
            case "mode": labels.Add("entertainment"); break;
            case "diaspora-fr":
            case "diaspora-us":
            case "diaspora-ca":
            case "diaspora-za":
                labels.Add("pride");
                break;
        }
    }

    private static void AddTitle(HashSet<string> labels, string? title)
    {
        var text = (title ?? "").ToLowerInvariant();
        if (Contains(text, "humour", "blague", "sketch", "comédie", "comedie"))
        {
            labels.Add("humour");
            labels.Add("insolite");
        }
        if (Contains(text, "insolite", "incroyable", "jamais vu"))
            labels.Add("insolite");
        if (Contains(text, "buzz", "viral"))
            labels.Add("buzz");
        if (Contains(text, "félicit", "felicite", "champion", "réussite", "reussite", "fierté", "fierte"))
            labels.Add("pride");
    }

    private static string Normalize(string? value)
    {
        var text = (value ?? "").Trim().ToLowerInvariant();
        return text.StartsWith("k/", StringComparison.Ordinal) ? text[2..] : text;
    }

    private static bool Overlaps(IReadOnlySet<string> labels, params string[] required)
    {
        foreach (var label in required)
        {
            if (labels.Contains(label))
                return true;
        }
        return false;
    }

    private static bool Contains(string text, params string[] needles)
    {
        foreach (var needle in needles)
        {
            if (text.Contains(needle, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
