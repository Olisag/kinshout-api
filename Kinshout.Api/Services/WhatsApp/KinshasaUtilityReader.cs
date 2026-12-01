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
    bool ForToday,
    string Condition,
    string ObservedClock,
    IReadOnlyList<KinshasaWeatherHourView> Hours);

public sealed record KinshasaWeatherPeriodView(string Title, int Minimum, int Maximum, string Label, int RainPercent);

public sealed record KinshasaWeatherHourView(int Hour, int Temperature, int RainPercent);

public sealed record KinshasaTrafficView(
    string Period,
    string ObservedClock,
    bool Fresh,
    IReadOnlyList<KinshasaTrafficRouteView> Routes,
    string Date,
    bool ForToday);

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
    IReadOnlyList<KinshasaExchangeAmountView> Amounts,
    string Date,
    bool ForToday);

public sealed record KinshasaExchangeAmountView(int Usd, long Cdf);

/// <summary>Reads the snapshots already stored for the channel. It does not call a provider.</summary>
public static class KinshasaUtilityReader
{
    public static async Task<KinshasaUtilitiesView> ReadAsync(KinshoutDbContext db, DateTime utc, int maxTrafficAgeMinutes, CancellationToken ct)
    {
        var local = Local(utc);
        var weather = await Latest(db, row => row.Slot == "weather-retrieve", ct);
        var traffic = await Latest(db, row => row.Slot.StartsWith("traffic-") && row.Slot.EndsWith("-retrieve"), ct);
        var exchange = await LatestExchange(db, local, ct);
        return new KinshasaUtilitiesView(
            Weather(weather, local.Date),
            Traffic(traffic, local, maxTrafficAgeMinutes),
            exchange);
    }

    private static Task<WhatsAppPublication?> Latest(
        KinshoutDbContext db,
        System.Linq.Expressions.Expression<Func<WhatsAppPublication, bool>> slot,
        CancellationToken ct) =>
        db.WhatsAppPublications
            .Where(row => row.Purpose == WhatsAppPublicationPurpose.Retrieve && row.Status == WhatsAppPublicationStatus.Ready)
            .Where(slot)
            .OrderByDescending(row => row.ObservedAtUtc ?? row.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

    private static KinshasaWeatherView? Weather(WhatsAppPublication? row, DateTime localDate)
    {
        var day = WeatherBulletinComposer.Restore(row?.TraceJson);
        if (day is null || row is null || day.LocalDate.ToString("yyyy-MM-dd") != row.LocalDate)
            return null;
        var observed = Local(row.ObservedAtUtc ?? row.CreatedAtUtc);
        return new KinshasaWeatherView(
            WeatherBulletinComposer.Whole(day.Minimum),
            WeatherBulletinComposer.Whole(day.Maximum),
            WeatherBulletinComposer.DailyAdvice(day),
            WeatherBulletinComposer.Describe(day)
                .Select(period => new KinshasaWeatherPeriodView(period.Title, period.Minimum, period.Maximum, period.Label, period.RainPercent))
                .ToList(),
            day.LocalDate.ToString("yyyy-MM-dd"),
            day.LocalDate.Date == localDate.Date,
            WeatherBulletinComposer.DayCondition(day),
            Clock(observed),
            day.Hours
                .OrderBy(hour => hour.Local)
                .Select(hour => new KinshasaWeatherHourView(hour.Local.Hour, WeatherBulletinComposer.Whole(hour.Temperature), hour.RainProbability))
                .ToList());
    }

    private static KinshasaTrafficView? Traffic(WhatsAppPublication? row, DateTime localNow, int maxAgeMinutes)
    {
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
            shown.Select(Route).ToList(),
            observed.ToString("yyyy-MM-dd"),
            observed.Date == localNow.Date);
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

    private static async Task<KinshasaExchangeView?> LatestExchange(KinshoutDbContext db, DateTime localNow, CancellationToken ct)
    {
        var rows = await db.WhatsAppPublications
            .Where(row => row.Purpose == WhatsAppPublicationPurpose.Retrieve && row.Slot == "exchange-retrieve" && row.TraceJson != null)
            .OrderByDescending(row => row.ObservedAtUtc ?? row.CreatedAtUtc)
            .Take(8)
            .ToListAsync(ct);
        foreach (var row in rows)
        {
            var view = Exchange(row, localNow);
            if (view is not null)
                return view;
        }
        return null;
    }

    private static KinshasaExchangeView? Exchange(WhatsAppPublication? row, DateTime localNow)
    {
        if (!ExchangeRateBulletin.TryRead(row?.TraceJson, out var rate, out var quotedAtUtc, out var collectedAtUtc))
            return null;
        var collected = Local(collectedAtUtc);
        var quoteClock = quotedAtUtc is null ? null : Clock(Local(quotedAtUtc.Value));
        var amounts = ExchangeRateBulletin.Amounts
            .Select(usd => new KinshasaExchangeAmountView(usd, (long)decimal.Round(rate * usd, 0, MidpointRounding.AwayFromZero)))
            .ToList();
        return new KinshasaExchangeView(rate, Clock(collected), quoteClock, amounts, collected.ToString("yyyy-MM-dd"), collected.Date == localNow.Date);
    }

    private static DateTime Local(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), FeedImportClock.Kinshasa());

    private static string Clock(DateTime local) => $"{local.Hour:00}h{local.Minute:00}";
}
