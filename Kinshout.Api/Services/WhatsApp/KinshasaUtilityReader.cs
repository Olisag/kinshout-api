using Kinshout.Api.Data;
using Kinshout.Api.Models;
using Kinshout.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Kinshout.Api.Services.WhatsApp;

public sealed record KinshasaUtilitiesView(
    KinshasaWeatherView? Weather,
    KinshasaTrafficView? Traffic,
    KinshasaExchangeView? ExchangeRate);

public sealed record KinshasaWeatherView(
    int Minimum,
    int Maximum,
    string Advice,
    IReadOnlyList<KinshasaWeatherPeriodView> Periods,
    string Date,
    bool ForToday);

public sealed record KinshasaWeatherPeriodView(string Title, int Minimum, int Maximum, string Label, int RainPercent);

public sealed record KinshasaTrafficView(
    string Period,
    string ObservedClock,
    bool Fresh,
    IReadOnlyList<KinshasaTrafficRouteView> Routes);

public sealed record KinshasaTrafficRouteView(
    string Road,
    string? Direction,
    string Severity,
    int? Minutes,
    int? UsualMinutes,
    int? DelayMinutes);

public sealed record KinshasaExchangeView(
    decimal Rate,
    string CollectedClock,
    string? QuoteClock,
    IReadOnlyList<KinshasaExchangeAmountView> Amounts);

public sealed record KinshasaExchangeAmountView(int Usd, long Cdf);

/// <summary>Reads the snapshots already stored for the channel. It does not call a provider.</summary>
public static class KinshasaUtilityReader
{
    public static async Task<KinshasaUtilitiesView> ReadAsync(KinshoutDbContext db, DateTime utc, int maxTrafficAgeMinutes, CancellationToken ct)
    {
        var local = Local(utc);
        var day = local.ToString("yyyy-MM-dd");
        var previous = local.Date.AddDays(-1).ToString("yyyy-MM-dd");
        var rows = await db.WhatsAppPublications
            .Where(row => row.Purpose == WhatsAppPublicationPurpose.Retrieve
                && row.Status == WhatsAppPublicationStatus.Ready
                && (row.LocalDate == day || (row.LocalDate == previous && row.Slot == "weather-retrieve")))
            .ToListAsync(ct);
        return new KinshasaUtilitiesView(
            Weather(rows, local.Date),
            Traffic(rows, local, maxTrafficAgeMinutes),
            Exchange(rows, local));
    }

    private static KinshasaWeatherView? Weather(IReadOnlyList<WhatsAppPublication> rows, DateTime localDate)
    {
        var today = localDate.ToString("yyyy-MM-dd");
        var row = rows.Where(item => item.Slot == "weather-retrieve" && item.LocalDate == today).OrderByDescending(item => item.CreatedAtUtc).FirstOrDefault()
            ?? rows.Where(item => item.Slot == "weather-retrieve").OrderByDescending(item => item.CreatedAtUtc).FirstOrDefault();
        var day = WeatherBulletinComposer.Restore(row?.TraceJson);
        if (day is null || day.LocalDate.ToString("yyyy-MM-dd") != row!.LocalDate)
            return null;
        return new KinshasaWeatherView(
            WeatherBulletinComposer.Whole(day.Minimum),
            WeatherBulletinComposer.Whole(day.Maximum),
            WeatherBulletinComposer.DailyAdvice(day),
            WeatherBulletinComposer.Describe(day)
                .Select(period => new KinshasaWeatherPeriodView(period.Title, period.Minimum, period.Maximum, period.Label, period.RainPercent))
                .ToList(),
            day.LocalDate.ToString("yyyy-MM-dd"),
            day.LocalDate.Date == localDate.Date);
    }

    private static KinshasaTrafficView? Traffic(IReadOnlyList<WhatsAppPublication> rows, DateTime localNow, int maxAgeMinutes)
    {
        var row = rows
            .Where(item => item.Slot.StartsWith("traffic-", StringComparison.Ordinal) && item.Slot.EndsWith("-retrieve", StringComparison.Ordinal))
            .OrderByDescending(item => item.ObservedAtUtc ?? item.CreatedAtUtc)
            .FirstOrDefault();
        var observations = TrafficBulletinComposer.Restore(row?.TraceJson);
        if (observations.Count == 0 || row is null)
            return null;
        var fresh = TrafficBulletinComposer.Ranked(observations, localNow, maxAgeMinutes, 16, freshOnly: true);
        var shown = fresh.Count > 0
            ? fresh
            : TrafficBulletinComposer.Ranked(observations, localNow, maxAgeMinutes, 16, freshOnly: false);
        if (shown.Count == 0)
            return null;
        var newest = shown.Max(item => item.ObservedAtUtc);
        var observed = Local(newest);
        return new KinshasaTrafficView(
            TrafficBulletinComposer.PeriodName(row.Slot),
            Clock(observed),
            fresh.Count > 0,
            shown.Select(Route).ToList());
    }

    private static KinshasaTrafficRouteView Route(TrafficObservation observation)
    {
        var delay = TrafficBulletinComposer.ExtraMinutes(observation);
        var minutes = observation.CurrentSeconds is null ? (int?)null : TrafficBulletinComposer.WholeMinutes(observation.CurrentSeconds.Value);
        int? usual = delay is null || observation.ReferenceSeconds is null
            ? null
            : TrafficBulletinComposer.WholeMinutes(observation.ReferenceSeconds.Value);
        return new KinshasaTrafficRouteView(
            observation.RoadName,
            string.IsNullOrWhiteSpace(observation.Segment) ? null : observation.Segment,
            TrafficBulletinComposer.Classify(observation).ToString().ToLowerInvariant(),
            minutes,
            usual,
            delay);
    }

    private static KinshasaExchangeView? Exchange(IReadOnlyList<WhatsAppPublication> rows, DateTime localNow)
    {
        var row = rows.Where(item => item.Slot == "exchange-retrieve").OrderByDescending(item => item.CreatedAtUtc).FirstOrDefault();
        if (!ExchangeRateBulletin.TryRead(row?.TraceJson, out var rate, out var quotedAtUtc, out var collectedAtUtc))
            return null;
        var collected = Local(collectedAtUtc);
        if (localNow - collected > TimeSpan.FromHours(26))
            return null;
        if (quotedAtUtc is DateTime quoted && Local(quoted).Date != localNow.Date)
            return null;
        var quoteClock = quotedAtUtc is null ? null : Clock(Local(quotedAtUtc.Value));
        var amounts = ExchangeRateBulletin.Amounts
            .Select(usd => new KinshasaExchangeAmountView(usd, (long)decimal.Round(rate * usd, 0, MidpointRounding.AwayFromZero)))
            .ToList();
        return new KinshasaExchangeView(rate, Clock(collected), quoteClock, amounts);
    }

    private static DateTime Local(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), FeedImportClock.Kinshasa());

    private static string Clock(DateTime local) => $"{local.Hour:00}h{local.Minute:00}";
}
