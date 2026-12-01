using System.Globalization;
using System.Text.Json;

namespace Kinshout.Api.Services.WhatsApp;

public static class ExchangeRateBulletin
{
    public static readonly int[] Amounts = [10, 20, 50, 100, 500];

    public static string Store(decimal rate, DateTime collectedAtUtc, DateTime? quotedAtUtc)
    {
        var payload = new Dictionary<string, object?>
        {
            ["base"] = "USD",
            ["quote"] = "CDF",
            ["rate"] = rate,
            ["collectedAtUtc"] = collectedAtUtc,
            ["quotedAtUtc"] = quotedAtUtc,
            ["source"] = "Google Finance",
        };
        return JsonSerializer.Serialize(payload);
    }

    public static string Format(decimal rate, DateTime localNow, DateTime? quoteLocal, DateTime collectedLocal, string destinationUrl)
    {
        var lines = new List<string>
        {
            "*💵 TAUX DU JOUR | by Kinoiserie*",
            "",
            $"📅 {WeatherBulletinComposer.FrenchDate(localNow)}",
            "",
            "Voici le taux de change indicatif du jour.",
            "",
            $"*🇺🇸 1 USD = {Francs(rate, rate == decimal.Truncate(rate) ? 0 : 2)} FC 🇨🇩*",
            "",
        };
        foreach (var amount in Amounts)
            lines.Add($"• {amount} USD = {Francs(decimal.Round(rate * amount, 0, MidpointRounding.AwayFromZero), 0)} FC");
        lines.Add("");
        lines.Add(Stamp(localNow, quoteLocal, collectedLocal));
        lines.Add("");
        lines.Add("_Le taux peut varier selon les bureaux de change._");
        lines.Add("");
        lines.Add(TrafficBulletinComposer.UtilityFooter(destinationUrl));
        return string.Join("\n", lines);
    }

    public static string Stamp(DateTime localNow, DateTime? quoteLocal, DateTime collectedLocal)
    {
        var moment = quoteLocal ?? collectedLocal;
        var clock = $"{moment.Hour:00}h{moment.Minute:00}";
        if (quoteLocal is null)
            return $"🕒 Taux relevé à {clock}.";
        if (quoteLocal.Value.Date == localNow.Date)
            return $"🕒 Cours relevé à {clock}.";
        return $"🕒 Cours du {quoteLocal.Value.Day} {Month(quoteLocal.Value)}, relevé à {clock}.";
    }

    public static string Francs(decimal amount, int decimals)
    {
        var rounded = decimal.Round(amount, decimals, MidpointRounding.AwayFromZero);
        var negative = rounded < 0;
        rounded = decimal.Abs(rounded);
        var whole = decimal.Truncate(rounded);
        var digits = whole.ToString(CultureInfo.InvariantCulture);
        var grouped = "";
        for (var i = 0; i < digits.Length; i++)
        {
            if (i > 0 && (digits.Length - i) % 3 == 0)
                grouped += " ";
            grouped += digits[i];
        }
        if (decimals == 0)
            return (negative ? "-" : "") + grouped;
        var scale = (int)decimal.Round((rounded - whole) * (decimal)Math.Pow(10, decimals), 0, MidpointRounding.AwayFromZero);
        return $"{(negative ? "-" : "")}{grouped},{scale.ToString(CultureInfo.InvariantCulture).PadLeft(decimals, '0')}";
    }

    public static bool TryRead(string? json, out decimal rate, out DateTime? quotedAtUtc, out DateTime collectedAtUtc)
    {
        rate = 0;
        quotedAtUtc = null;
        collectedAtUtc = default;
        if (string.IsNullOrWhiteSpace(json))
            return false;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("base", out var baseCurrency) || !string.Equals(baseCurrency.GetString(), "USD", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!root.TryGetProperty("quote", out var quoteCurrency) || !string.Equals(quoteCurrency.GetString(), "CDF", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!root.TryGetProperty("rate", out var rateValue) || rateValue.ValueKind != JsonValueKind.Number || !rateValue.TryGetDecimal(out rate) || rate <= 0)
                return false;
            if (!root.TryGetProperty("collectedAtUtc", out var collected) || !collected.TryGetDateTime(out collectedAtUtc))
                return false;
            if (root.TryGetProperty("quotedAtUtc", out var quoted) && quoted.ValueKind != JsonValueKind.Null && quoted.TryGetDateTime(out var quotedAt))
                quotedAtUtc = quotedAt;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string Month(DateTime local)
    {
        string[] months = ["janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre", "décembre"];
        return months[local.Month - 1];
    }
}
