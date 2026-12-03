using System.Text.Json;
using Kinshout.Api.Configuration;
using Kinshout.Api.Models;
using Kinshout.Api.Services.WhatsApp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kinshout.Api.Tests;

public class WhatsAppChannelTests
{
    [Fact]
    public void WeatherPeriodsDoNotShareHoursAndOnlyThePeakShowsRainRisk()
    {
        var day = new WeatherDay(new DateTime(2026, 11, 28), 24, 30, 29, 34, Hours());
        var body = WeatherBulletinComposer.Compose(day, attribute: false).Body;

        Assert.Contains("24°C – 30°C", body, StringComparison.Ordinal);
        Assert.Contains("☁️ *Matin | 06h – 12h*", body, StringComparison.Ordinal);
        Assert.Contains("24°C – 27°C · Nuageux", body, StringComparison.Ordinal);
        Assert.Contains("Risque de pluie jusqu'à 25 %", body, StringComparison.Ordinal);
        Assert.Contains("Une petite bruine est prévue vers 10h.", body, StringComparison.Ordinal);
        Assert.Contains("🌤️ *Après-midi | 12h – 18h*", body, StringComparison.Ordinal);
        Assert.Contains("28°C – 30°C · Partiellement nuageux", body, StringComparison.Ordinal);
        Assert.DoesNotContain("80 %", body, StringComparison.Ordinal);
        Assert.DoesNotContain("orage", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("On ressent jusqu'à 34°C.", body, StringComparison.Ordinal);
        Assert.Contains("https://kinoiserie.com", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Open-Meteo", body, StringComparison.Ordinal);
        Assert.Equal(1, Count(body, "Risque de pluie"));
    }

    [Fact]
    public void WeatherAttributionIsAddedOnlyWhenRequired()
    {
        var day = new WeatherDay(new DateTime(2026, 11, 28), 24, 30, 29, 34, Hours().Take(18).ToList());
        var body = WeatherBulletinComposer.Compose(day, attribute: true).Body;
        Assert.Contains("Météo : Open-Meteo", body, StringComparison.Ordinal);
    }

    [Fact]
    public void StormIsDescribedAsARisk()
    {
        var hours = new List<WeatherHour>
        {
            new(new DateTime(2026, 11, 28, 19, 0, 0), 25, 26, 80, 4, 95, 10),
        };
        var day = new WeatherDay(hours[0].Local.Date, 24, 26, 25, 27, hours);
        var body = WeatherBulletinComposer.Compose(day, false).Body;
        Assert.Contains("Risque d'orages", body, StringComparison.Ordinal);
        Assert.Contains("Des orages sont annoncés", body, StringComparison.Ordinal);
        Assert.DoesNotContain("orage confirmé", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TrafficMinutesAddUpAndAMissingReferenceDoesNotInventABaseline()
    {
        Assert.Equal(42, TrafficBulletinComposer.WholeMinutes(2541));
        Assert.Equal(21, TrafficBulletinComposer.WholeMinutes(1230));
        Assert.Equal(5, TrafficBulletinComposer.WholeMinutes(305));
        Assert.Equal(5, TrafficBulletinComposer.WholeMinutes(277));

        var heavy = new TrafficObservation("a", "Boulevard Lumumba", "Limete → Ndjili", 2541, 1230, "heavy", false, DateTime.UtcNow, "lumumba");
        Assert.Equal(TrafficClass.Heavy, TrafficBulletinComposer.Classify(heavy));
        var ratio = new TrafficObservation("b", "By-Pass", "Ngaba → Lemba", 1800, 1000, null, false, DateTime.UtcNow, "bypass");
        Assert.Equal(TrafficClass.Busy, TrafficBulletinComposer.Classify(ratio));
        var noReference = new TrafficObservation("c", "By-Pass", "Ngaba → Lemba", 600, null, null, false, DateTime.UtcNow, "bypass");
        Assert.Equal(TrafficClass.Fluid, TrafficBulletinComposer.Classify(noReference));
        var missing = new TrafficObservation("d", "By-Pass", "Ngaba → Lemba", null, null, null, false, DateTime.UtcNow, null);
        Assert.Equal(TrafficClass.Unavailable, TrafficBulletinComposer.Classify(missing));
    }

    [Fact]
    public void StaleOrThinTrafficIsNotPublished()
    {
        var old = DateTime.UtcNow.AddMinutes(-45);
        var observations = Enumerable.Range(0, 4).Select(i =>
            new TrafficObservation($"r{i}", "Route", "A → B", 600, 500, "light", false, old, "route")).ToList();
        var body = TrafficBulletinComposer.Format(observations, DateTime.UtcNow, 30, 3, 10, out var reason);
        Assert.Null(body);
        Assert.Equal("not-enough-fresh-segments", reason);
    }

    [Fact]
    public void ProvenTrafficReadingsKeepTheRoadByRoadLayout()
    {
        var observed = new DateTime(2026, 11, 28, 5, 24, 0, DateTimeKind.Utc);
        var rows = new List<TrafficObservation>
        {
            new("lumumba-ndjili", "Boulevard Lumumba", "Échangeur de Limete → Aéroport de Ndjili", 2541, 1230, "heavy", false, observed, "Boulevard Lumumba"),
            new("juin", "Boulevard du 30 Juin", "Safricas → Cercle Elaïs", 432, 435, "light", false, observed, "30 Juin"),
            new("novembre", "Avenue du 24 Novembre", "Batetela → Stade des Martyrs", 915, 810, "light", false, observed, "24 Novembre"),
        };
        var body = TrafficBulletinComposer.Format(rows, new DateTime(2026, 11, 28, 6, 24, 0), 30, 3, 10, out var reason);
        Assert.Equal("", reason);
        Assert.NotNull(body);
        Assert.Contains("🔴 *Boulevard Lumumba*", body, StringComparison.Ordinal);
        Assert.Contains("42 min au lieu de 21 min (+21 min)", body, StringComparison.Ordinal);
        Assert.Contains("15 min au lieu de 14 min (+1 min)", body, StringComparison.Ordinal);
        Assert.Contains("Circulation fluide.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Google", body, StringComparison.Ordinal);
        Assert.Contains("Bonne route et bonne journée, les Kinois !", body, StringComparison.Ordinal);
        Assert.Contains("Point du matin", body, StringComparison.Ordinal);
        Assert.Contains("https://kinoiserie.com/", body, StringComparison.Ordinal);
        Assert.DoesNotContain("kinshasa-aujourdhui", body, StringComparison.Ordinal);
        Assert.StartsWith("*🚦 KIN TRAFIC | by Kinoiserie*", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ClosingChangesWithTheRoadsAndTheHour()
    {
        var at = new DateTime(2026, 11, 28, 5, 24, 0, DateTimeKind.Utc);
        var laterAt = new DateTime(2026, 11, 28, 7, 30, 0, DateTimeKind.Utc);
        var local = new DateTime(2026, 11, 28, 6, 24, 0);
        var heavy = Road("lumumba", "Boulevard Lumumba", "heavy", at);
        var second = Road("sendwe", "Boulevard Sendwe", "heavy", at);
        var third = Road("bypass", "By-Pass", "heavy", at);
        var calm = Road("juin", "Boulevard du 30 Juin", "light", at);
        var calmToo = Road("mandela", "Rond-point Mandela", "light", at);
        var busy = Road("kasa", "Avenue Kasa-Vubu", "moderate", at);

        var morning = TrafficBulletinComposer.Format([heavy, second, third], local, 30, 3, 10, "traffic-morning-publish", "https://kinoiserie.com/", out _);
        Assert.Contains("Bonne route et bonne journée, les Kinois !", morning, StringComparison.Ordinal);
        Assert.Contains("Point du matin", morning, StringComparison.Ordinal);

        var midday = TrafficBulletinComposer.Format([calm, calmToo, Road("uni", "Avenue de l'Université", "light", at)], local, 30, 3, 10, "traffic-midday-publish", "https://kinoiserie.com/", out _);
        Assert.Contains("Bon courage à tous ceux qui sont sur la route !", midday, StringComparison.Ordinal);

        var afternoon = TrafficBulletinComposer.Format([busy, calm, calmToo], local, 30, 3, 10, "traffic-afternoon-publish", "https://kinoiserie.com/", out _);
        Assert.Contains("Point de l’après-midi", afternoon, StringComparison.Ordinal);
        Assert.Contains("Bon courage à tous ceux qui prennent la route !", afternoon, StringComparison.Ordinal);

        var eveningAt = new DateTime(2026, 11, 28, 16, 40, 0, DateTimeKind.Utc);
        var evening = TrafficBulletinComposer.Format(
            [Road("juin", "Boulevard du 30 Juin", "light", eveningAt), Road("mandela", "Rond-point Mandela", "light", eveningAt), Road("uni", "Avenue de l'Université", "light", eveningAt)],
            new DateTime(2026, 11, 28, 18, 0, 0), 30, 3, 10, "traffic-evening-publish", "https://kinoiserie.com/", out _);
        Assert.Contains("Courage à tous ceux qui rentrent à la maison !", evening, StringComparison.Ordinal);
        Assert.DoesNotContain("KIN CHANGE", evening, StringComparison.Ordinal);
    }

    private static TrafficObservation Road(string id, string name, string level, DateTime observed) =>
        new(id, name, "A → B", 900, 600, level, false, observed, name);

    [Fact]
    public void MiddayNeedsTwoHeavySegmentsOrARealChange()
    {
        var now = DateTime.UtcNow;
        var one = new TrafficObservation("a", "Lumumba", "A → B", 2000, 800, "heavy", false, now, "lumumba");
        var calm = new TrafficObservation("b", "Juin", "A → B", 400, 400, "light", false, now, "juin");
        Assert.False(TrafficBulletinComposer.QualifiesForMidday([one, calm], null, 2));
        var two = new TrafficObservation("c", "By-Pass", "A → B", 2000, 700, "heavy", false, now, "bypass");
        Assert.True(TrafficBulletinComposer.QualifiesForMidday([one, two], null, 2));
    }

    [Fact]
    public void ScheduleUsesKinshasaAndSundayReplacesTheMusicSlot()
    {
        var settings = new WhatsAppPublishingSettings();
        var saturdayMorning = new DateTime(2026, 11, 28, 4, 30, 0, DateTimeKind.Utc);
        var saturday = WhatsAppSchedule.Open(saturdayMorning, settings).Select(s => s.Id).ToList();
        Assert.Contains("weather-publish", saturday);
        Assert.DoesNotContain("editorial-musique", saturday);
        Assert.DoesNotContain("traffic-midday-publish", saturday);
        Assert.DoesNotContain("weather-refresh", saturday);
        Assert.DoesNotContain("exchange-publish", saturday);
        Assert.DoesNotContain(WhatsAppSchedule.All, slot => slot.Id == "traffic-morning-update-publish");

        var afternoon = WhatsAppSchedule.Open(new DateTime(2026, 11, 28, 15, 0, 0, DateTimeKind.Utc), settings).Select(s => s.Id);
        Assert.Contains("traffic-afternoon-publish", afternoon);
        var soir = WhatsAppSchedule.Open(new DateTime(2026, 11, 28, 18, 0, 0, DateTimeKind.Utc), settings).Select(s => s.Id);
        Assert.Contains("traffic-evening-publish", soir);
        var taux = WhatsAppSchedule.Open(new DateTime(2026, 11, 30, 6, 0, 0, DateTimeKind.Utc), new WhatsAppPublishingSettings { ExchangeRateEnabled = true }).Select(s => s.Id);
        Assert.Contains("exchange-publish", taux);
        Assert.DoesNotContain("exchange-retrieve", taux);

        var rateCollect = WhatsAppSchedule.Open(new DateTime(2026, 11, 30, 7, 0, 0, DateTimeKind.Utc), new WhatsAppPublishingSettings()).Select(s => s.Id).ToList();
        Assert.Contains("exchange-retrieve", rateCollect);
        Assert.DoesNotContain("exchange-publish", rateCollect);
        Assert.Equal(new TimeOnly(6, 30), WhatsAppSchedule.All.Single(slot => slot.Id == "traffic-morning-publish").LocalTime);
        Assert.Equal(new TimeOnly(12, 30), WhatsAppSchedule.All.Single(slot => slot.Id == "traffic-midday-publish").LocalTime);
        Assert.Equal(new TimeOnly(16, 0), WhatsAppSchedule.All.Single(slot => slot.Id == "traffic-afternoon-publish").LocalTime);
        Assert.Equal(new TimeOnly(19, 0), WhatsAppSchedule.All.Single(slot => slot.Id == "traffic-evening-publish").LocalTime);

        var saturdayEvening = new DateTime(2026, 11, 28, 17, 30, 0, DateTimeKind.Utc);
        var evening = WhatsAppSchedule.Open(saturdayEvening, settings).Select(s => s.Id).ToList();
        Assert.Contains("editorial-musique", evening);
        Assert.DoesNotContain("editorial-highlights", evening);

        var sundayEvening = new DateTime(2026, 11, 29, 17, 30, 0, DateTimeKind.Utc);
        var sunday = WhatsAppSchedule.Open(sundayEvening, settings).Select(s => s.Id).ToList();
        Assert.Contains("editorial-highlights", sunday);
        Assert.DoesNotContain("editorial-musique", sunday);
    }

    [Fact]
    public void ExchangeBulletinUsesTheSharedRateAndFrenchFrancs()
    {
        var local = new DateTime(2026, 11, 30, 7, 0, 0);
        var collected = new DateTime(2026, 11, 30, 6, 55, 0);
        var body = ExchangeRateBulletin.Format(2313.36m, local, null, collected, "https://kinoiserie.com/");
        Assert.StartsWith("*💵 TAUX DU JOUR | by Kinoiserie*", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Mbote Kinshasa", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Bonne journée", body, StringComparison.Ordinal);
        Assert.Contains("*🇺🇸 1 USD = 2 313,36 FC 🇨🇩*", body, StringComparison.Ordinal);
        Assert.Contains("• 10 USD = 23 134 FC", body, StringComparison.Ordinal);
        Assert.Contains("• 20 USD = 46 267 FC", body, StringComparison.Ordinal);
        Assert.Contains("• 50 USD = 115 668 FC", body, StringComparison.Ordinal);
        Assert.Contains("• 100 USD = 231 336 FC", body, StringComparison.Ordinal);
        Assert.Contains("• 500 USD = 1 156 680 FC", body, StringComparison.Ordinal);
        Assert.Contains("🕒 Taux relevé à 06h55.", body, StringComparison.Ordinal);
        Assert.Contains("Le taux peut varier selon les bureaux de change.", body, StringComparison.Ordinal);
        Assert.Contains("https://kinoiserie.com/", body, StringComparison.Ordinal);
        Assert.DoesNotContain("KIN CHANGE", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Google", body, StringComparison.Ordinal);
        Assert.False(ExchangeRateBulletin.TryRead("{\"snippet\":\"1 USD = 9 CDF\"}", out _, out _, out _));
        Assert.True(ExchangeRateBulletin.TryRead("{\"base\":\"USD\",\"quote\":\"CDF\",\"rate\":2313.36,\"collectedAtUtc\":\"2026-11-30T05:55:00Z\"}", out var rate, out _, out _));
        var stored = ExchangeRateBulletin.Store(2313.36m, new DateTime(2026, 11, 30, 5, 55, 0, DateTimeKind.Utc), null);
        Assert.True(ExchangeRateBulletin.TryRead(stored, out var storedRate, out var quoted, out _));
        Assert.Equal(2313.36m, storedRate);
        Assert.Null(quoted);
        using var accepted = JsonDocument.Parse("""[{"fromCurrency":"USD","toCurrency":"CDF","rate":2840.12,"quoteTimestamp":"2026-12-01T05:40:00Z"},{"fromCurrency":"EUR","toCurrency":"CDF","rate":3000}]""");
        var parsed = ApifyExchangeReader.Read(accepted.RootElement);
        Assert.Equal(2840.12m, parsed!.Rate);
        using var inverse = JsonDocument.Parse("""[{"fromCurrency":"USD","toCurrency":"CDF","rate":0.0004}]""");
        Assert.Null(ApifyExchangeReader.Read(inverse.RootElement));
        Assert.Equal(2313.36m, rate);
    }

    [Fact]
    public async Task KinshasaUtilitiesReadStoredSnapshotsAndSkipYesterday()
    {
        await using var db = await TestDbFactory.CreateSqliteAsync();
        var observed = new DateTime(2026, 11, 28, 9, 50, 0, DateTimeKind.Utc);
        var day = new WeatherDay(new DateTime(2026, 11, 28), 24, 30, 29, 34, Hours());
        db.WhatsAppPublications.AddRange(
            Snapshot("weather-retrieve", "meteo", "2026-11-28", observed, WeatherBulletinComposer.Store(day)),
            Snapshot("traffic-morning-retrieve", "trafic", "2026-11-28", observed, TrafficBulletinComposer.Store(
            [
                new TrafficObservation("lumumba", "Boulevard Lumumba", "Limete → Gombe", 45 * 60, 15 * 60, "heavy", false, observed, null),
                new TrafficObservation("juin", "Boulevard du 30 Juin", "", 12 * 60, 12 * 60, "light", false, observed, null),
                new TrafficObservation("uni", "Avenue de l'Université", "", 14 * 60, 12 * 60, "light", false, observed, null),
            ])),
            Snapshot("exchange-retrieve", "taux", "2026-11-28", observed.AddHours(2), "{}"),
            Snapshot("exchange-retrieve", "taux", "2026-11-28", observed, """{"base":"USD","quote":"CDF","rate":2313.36,"collectedAtUtc":"2026-11-28T05:55:00Z"}"""),
            Snapshot("exchange-retrieve", "taux", "2026-11-27", observed.AddDays(-1), """{"base":"USD","quote":"CDF","rate":1000,"collectedAtUtc":"2026-11-27T05:55:00Z"}"""));
        await db.SaveChangesAsync();

        var now = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
        var view = await KinshasaUtilityReader.ReadAsync(db, now, 30, CancellationToken.None);

        Assert.NotNull(view.Weather);
        Assert.True(view.Weather.ForToday);
        Assert.Equal("2026-11-28", view.Weather.Date);
        Assert.Equal(24, view.Weather.Minimum);
        Assert.Equal(30, view.Weather.Maximum);
        Assert.Equal(3, view.Weather.Periods.Count);
        Assert.NotEmpty(view.Weather.Hours);
        Assert.False(string.IsNullOrWhiteSpace(view.Weather.ObservedClock));
        Assert.DoesNotContain("Open-Meteo", view.Weather.Advice, StringComparison.Ordinal);
        Assert.NotNull(view.Traffic);
        Assert.True(view.Traffic.Fresh);
        Assert.Equal("Point du matin", view.Traffic.Period);
        Assert.Equal("Boulevard Lumumba", view.Traffic.Routes[0].Road);
        Assert.Equal(45, view.Traffic.Routes[0].Minutes);
        Assert.Equal(15, view.Traffic.Routes[0].UsualMinutes);
        Assert.Equal(30, view.Traffic.Routes[0].DelayMinutes);
        Assert.NotNull(view.ExchangeRate);
        Assert.Equal(2313.36m, view.ExchangeRate.Rate);
        Assert.Equal(23134, view.ExchangeRate.Amounts[0].Cdf);
        Assert.Equal("06h55", view.ExchangeRate.CollectedClock);

        var later = await KinshasaUtilityReader.ReadAsync(db, new DateTime(2026, 11, 28, 18, 0, 0, DateTimeKind.Utc), 30, CancellationToken.None);
        Assert.NotNull(later.Traffic);
        Assert.False(later.Traffic.Fresh);
        Assert.Equal(2313.36m, later.ExchangeRate!.Rate);

        var nextMorning = await KinshasaUtilityReader.ReadAsync(db, new DateTime(2026, 11, 29, 2, 0, 0, DateTimeKind.Utc), 30, CancellationToken.None);
        Assert.NotNull(nextMorning.Weather);
        Assert.False(nextMorning.Weather.ForToday);
        Assert.Equal("2026-11-28", nextMorning.Weather.Date);
        Assert.False(string.IsNullOrWhiteSpace(nextMorning.Weather.Condition));
        Assert.NotNull(nextMorning.Traffic);
        Assert.False(nextMorning.Traffic.ForToday);
        Assert.False(nextMorning.Traffic.Fresh);
        Assert.Equal("2026-11-28", nextMorning.Traffic.Date);
        Assert.NotNull(nextMorning.ExchangeRate);
        Assert.False(nextMorning.ExchangeRate.ForToday);
        Assert.Equal(2313.36m, nextMorning.ExchangeRate.Rate);
        Assert.Equal("2026-11-28", nextMorning.ExchangeRate.Date);

        var twoDaysLater = await KinshasaUtilityReader.ReadAsync(db, new DateTime(2026, 11, 30, 2, 0, 0, DateTimeKind.Utc), 30, CancellationToken.None);
        Assert.Equal("2026-11-28", twoDaysLater.Weather!.Date);
        Assert.Equal("2026-11-28", twoDaysLater.Traffic!.Date);
        Assert.Equal(2313.36m, twoDaysLater.ExchangeRate!.Rate);
    }

    [Fact]
    public void InteractionDoesNotRepeatAUsedPromptAndDoesNotAskForAReply()
    {
        var first = AudienceInteractionCatalog.Next(DayOfWeek.Tuesday, []);
        var second = AudienceInteractionCatalog.Next(DayOfWeek.Tuesday, [first!.Id]);
        Assert.NotEqual(first.Id, second!.Id);
        Assert.Null(AudienceInteractionCatalog.Next(DayOfWeek.Tuesday, ["quiz-mbote", "quiz-fleuve"]));
        var text = AudienceInteractionCatalog.TextFallback(first);
        Assert.Contains("Bonjour", text, StringComparison.Ordinal);
        Assert.DoesNotContain("répondez", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DestinationRejectsGroupsAndPhoneNumbers()
    {
        Assert.Null(WhatsAppPublishingEngine.Destination(new WhatsAppPublishingSettings { ChannelId = "120363431365032494@g.us" }));
        Assert.Null(WhatsAppPublishingEngine.Destination(new WhatsAppPublishingSettings { ChannelId = "27716723618" }));
        Assert.Equal("120363412372960130@newsletter", WhatsAppPublishingEngine.Destination(new WhatsAppPublishingSettings()));
    }

    [Fact]
    public void KinshasaCorridorsStayInTheReportAndAnotherCityDoesNot()
    {
        Assert.All(TrafficRouteCatalogue.Routes, route => Assert.True(route.Enabled));
        Assert.Contains(TrafficRouteCatalogue.Routes, route => route.Id == "bypass-mont-ngafula");
        Assert.Contains(TrafficRouteCatalogue.Routes, route => route.Id == "limete-industriel");
        var sendwe = TrafficRouteCatalogue.Routes.Single(route => route.Id == "sendwe");
        var mandela = TrafficRouteCatalogue.Routes.Single(route => route.Id == "mandela");
        Assert.Equal("-4.3355910,15.3237498", sendwe.Origin);
        Assert.Equal("-4.3108733,15.2885351", mandela.Origin);
        Assert.Equal("-4.3205827,15.2747150", mandela.Destination);
        Assert.True(TrafficRouteCatalogue.IsInKinshasa(-4.3355910, 15.3237498));
        Assert.True(TrafficRouteCatalogue.IsInKinshasa(-4.3108733, 15.2885351));
        Assert.True(TrafficRouteCatalogue.IsPublishable("Avenue Nguma", 32 * 60, 14_400));
        Assert.True(TrafficRouteCatalogue.IsPublishable("Boulevard Sendwe", 12 * 60, 2_400, (-4.3355910, 15.3237498), (-4.328, 15.313)));
        Assert.True(TrafficRouteCatalogue.IsPublishable("Rond-point Mandela", 8 * 60, 1_800, (-4.3108733, 15.2885351), (-4.3205827, 15.2747150)));
        Assert.False(TrafficRouteCatalogue.IsPublishable("Hôpital Sendwe, Lubumbashi", 40 * 60, 12_000, (-11.66, 27.48), (-4.328, 15.313)));
        Assert.False(TrafficRouteCatalogue.IsPublishable("Avenue Mandela, Brazzaville", 25 * 60, 8_000, (-4.27, 15.25), (-4.3205827, 15.2747150)));
        Assert.False(TrafficRouteCatalogue.IsPublishable("Boulevard Sendwe", 50 * 60, 2_289_000));
    }

    [Fact]
    public async Task DryRunPreparesOneWeatherBulletinAndDoesNotSendItTwice()
    {
        await using var db = await TestDbFactory.CreateSqliteAsync();
        var publisher = new RecordingPublisher();
        var engine = Engine(db, publisher, new DateTime(2026, 11, 28, 4, 30, 0, DateTimeKind.Utc), dryRun: true);
        await engine.TickAsync();
        await engine.TickAsync();

        var rows = await db.WhatsAppPublications.Where(x => x.Slot == "weather-publish").ToListAsync();
        Assert.Single(rows);
        Assert.Equal(WhatsAppPublicationStatus.Ready, rows[0].Status);
        Assert.Contains("KIN MÉTÉO", rows[0].Body, StringComparison.Ordinal);
        Assert.Empty(publisher.Texts);
    }

    [Fact]
    public async Task EditorialSkipsBlockedUnreviewedAndAlreadyPublishedStories()
    {
        await using var db = await TestDbFactory.CreateSqliteAsync();
        var (user, _) = await TestDbFactory.SeedUserAndCategoryAsync(db);
        var community = await TestDbFactory.SeedCommunityAsync(db, user, "ville");
        var now = new DateTime(2026, 11, 28, 8, 30, 0, DateTimeKind.Utc);
        db.Discussions.AddRange(
            Story(user.Id, community.Id, "ville", "Eau coupée à Limete", now.AddHours(-2), blocked: true),
            Story(user.Id, community.Id, "influence", "Une vidéo circule", now.AddHours(-3), provider: "tiktok", reviewed: false),
            Story(user.Id, community.Id, "ville", "Le marché de Gambela ouvre plus tôt", now.AddHours(-1)));
        await db.SaveChangesAsync();

        var source = new EditorialCandidateSource(db, Options.Create(new WhatsAppPublishingSettings()));
        var story = await source.NextAsync("essentiel", now, CancellationToken.None);
        Assert.NotNull(story);
        Assert.Contains("Gambela", story.Title, StringComparison.Ordinal);

        db.WhatsAppPublications.Add(new WhatsAppPublication
        {
            IdempotencyKey = "used",
            ChannelId = "120363412372960130@newsletter",
            Category = "essentiel",
            Purpose = WhatsAppPublicationPurpose.Publish,
            Slot = "editorial-essentiel",
            LocalDate = "2026-11-28",
            ScheduledAtUtc = now,
            CreatedAtUtc = now,
            Status = WhatsAppPublicationStatus.Published,
            DiscussionId = story.Id,
        });
        await db.SaveChangesAsync();
        Assert.Null(await source.NextAsync("essentiel", now, CancellationToken.None));
    }

    [Fact]
    public void AStoryKeepsItsCommunityAndGainsEditorialLabels()
    {
        var buzz = EditorialClassification.Labels("culture", "influence", "Une vidéo TikTok fait le buzz à Kinshasa");
        Assert.Contains("buzz", buzz);
        Assert.Contains("culture", buzz);
        Assert.True(EditorialClassification.Matches("buzz", buzz));

        var humour = EditorialClassification.Labels("mode", "humour", "Fataki mbala à recadrer ba sapeur");
        Assert.True(EditorialClassification.Matches("insolite", humour));
        Assert.False(EditorialClassification.Matches("insolite", EditorialClassification.Labels("musique", "musique", "Innoss'B en concert à Lubumbashi")));
        Assert.True(EditorialClassification.IsOutsideTheCongo("déplacement du groupe à Paris"));
        Assert.False(EditorialClassification.IsOutsideTheCongo("Routes après la pluie à Kinshasa"));
    }

    [Fact]
    public async Task EditorialSelectionUsesCommunityAndTheFallbackWindow()
    {
        await using var db = await TestDbFactory.CreateSqliteAsync();
        var (user, _) = await TestDbFactory.SeedUserAndCategoryAsync(db);
        var influence = await TestDbFactory.SeedCommunityAsync(db, user, "influence");
        var humour = await TestDbFactory.SeedCommunityAsync(db, user, "humour");
        var ville = await TestDbFactory.SeedCommunityAsync(db, user, "ville");
        var now = new DateTime(2026, 11, 28, 10, 30, 0, DateTimeKind.Utc);
        var buzz = Story(user.Id, influence.Id, "culture", "Une vidéo TikTok fait le buzz à Kinshasa", now.AddHours(-3), provider: "tiktok");
        var joke = Story(user.Id, humour.Id, "mode", "Fataki mbala à recadrer ba sapeur", now.AddHours(-6), provider: "tiktok");
        var city = Story(user.Id, ville.Id, "sante", "Santé mentale à Kinshasa face aux difficultés quotidiennes", now.AddHours(-30), provider: "twitter");
        var paris = Story(user.Id, ville.Id, "transport", "Déplacement du groupe à Paris", now.AddHours(-2), provider: "twitter");
        var olderBuzz = Story(user.Id, influence.Id, "culture", "Madesu ya Bana dévient interprète", now.AddHours(-20), provider: "tiktok");
        foreach (var story in new[] { buzz, joke, city, paris, olderBuzz })
            story.PublicFeedRuleVersion = 9;
        olderBuzz.SourceEngagementScore = 10000;
        db.Discussions.AddRange(buzz, joke, city, paris, olderBuzz);
        await db.SaveChangesAsync();

        var source = new EditorialCandidateSource(db, Options.Create(new WhatsAppPublishingSettings()));
        var selectedBuzz = await source.SelectAsync("buzz", now, CancellationToken.None);
        Assert.Equal(buzz.Id, selectedBuzz.Story!.Id);
        Assert.Equal("buzz", selectedBuzz.Formatter);

        var selectedInsolite = await source.SelectAsync("insolite", now, CancellationToken.None);
        Assert.Equal(joke.Id, selectedInsolite.Story!.Id);

        var selectedCity = await source.SelectAsync("essentiel", now, CancellationToken.None);
        Assert.Equal(city.Id, selectedCity.Story!.Id);
        Assert.Contains("fallback-window", selectedCity.Diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public void EditorialLinkKeepsTheExistingDiscussionRoute()
    {
        var id = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var url = EditorialComposer.PublicationUrl("https://kinoiserie.com", id, "buzz");
        Assert.Equal($"https://kinoiserie.com/movie/details/{id}?utm_source=whatsapp&utm_medium=channel&utm_campaign=buzz", url);
    }

    [Fact]
    public async Task AnEarlyManualTrafficPostLeavesTheAfternoonSlotFree()
    {
        await using var db = await TestDbFactory.CreateSqliteAsync();
        var early = new DateTime(2026, 11, 28, 8, 5, 0, DateTimeKind.Utc);
        var retrieve = WhatsAppSchedule.All.Single(s => s.Id == "traffic-afternoon-retrieve");
        var publish = WhatsAppSchedule.All.Single(s => s.Id == "traffic-afternoon-publish");
        var channel = "120363412372960130@newsletter";
        db.WhatsAppPublications.AddRange(
            ManualRow(channel, retrieve, early, WhatsAppPublicationStatus.Ready),
            ManualRow(channel, publish, early, WhatsAppPublicationStatus.Submitted));
        await db.SaveChangesAsync();

        await Engine(db, new RecordingPublisher(), early, dryRun: false, traffic: true).TickAsync();
        var parked = await db.WhatsAppPublications.OrderBy(x => x.Slot).ToListAsync();
        Assert.All(parked, row => Assert.EndsWith("|early", row.IdempotencyKey, StringComparison.Ordinal));
        Assert.Contains(parked, row => row.Slot == "traffic-afternoon-publish" && row.Status == WhatsAppPublicationStatus.Submitted);

        var duringSlot = new DateTime(2026, 11, 28, 15, 0, 0, DateTimeKind.Utc);
        await Engine(db, new RecordingPublisher(), duringSlot, dryRun: false, traffic: true).TickAsync();
        var afternoon = await db.WhatsAppPublications.Where(x => x.Slot == "traffic-afternoon-publish").ToListAsync();
        Assert.Equal(2, afternoon.Count);
        Assert.Contains(afternoon, row => row.Status == WhatsAppPublicationStatus.Submitted && row.IdempotencyKey.EndsWith("|early", StringComparison.Ordinal));
        Assert.Contains(afternoon, row => row.IdempotencyKey == WhatsAppSchedule.Key(channel, publish, duringSlot));
    }

    [Fact]
    public async Task ASkippedEditorialSlotCanBeRunAgainByHand()
    {
        await using var db = await TestDbFactory.CreateSqliteAsync();
        var utc = new DateTime(2026, 11, 28, 15, 0, 0, DateTimeKind.Utc);
        var slot = WhatsAppSchedule.All.Single(s => s.Id == "editorial-essentiel");
        var channel = "120363412372960130@newsletter";
        db.WhatsAppPublications.Add(ManualRow(channel, slot, utc, WhatsAppPublicationStatus.Skipped));
        await db.SaveChangesAsync();

        var row = await Engine(db, new RecordingPublisher(), utc, dryRun: true).PublishSlotAsync("editorial-essentiel");

        var rows = await db.WhatsAppPublications.Where(x => x.Slot == "editorial-essentiel").ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, item => item.Status == WhatsAppPublicationStatus.Skipped && item.IdempotencyKey.Contains("|rerun-", StringComparison.Ordinal));
        Assert.NotNull(row);
        Assert.DoesNotContain("|rerun-", row!.IdempotencyKey, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DisabledEngineDoesNothing()
    {
        await using var db = await TestDbFactory.CreateSqliteAsync();
        var engine = Engine(db, new RecordingPublisher(), DateTime.UtcNow, dryRun: true, enabled: false);
        Assert.Equal(0, await engine.TickAsync());
        Assert.Empty(await db.WhatsAppPublications.ToListAsync());
    }

    private static WhatsAppPublication Snapshot(string slot, string category, string localDate, DateTime utc, string trace) =>
        new()
        {
            IdempotencyKey = $"{slot}|{localDate}|{utc:HHmmss}",
            ChannelId = "120363412372960130@newsletter",
            Category = category,
            Purpose = WhatsAppPublicationPurpose.Retrieve,
            Slot = slot,
            LocalDate = localDate,
            ScheduledAtUtc = utc,
            CreatedAtUtc = utc,
            ObservedAtUtc = utc,
            Status = WhatsAppPublicationStatus.Ready,
            TraceJson = trace,
        };

    private static WhatsAppPublication ManualRow(string channel, WhatsAppSlot slot, DateTime utc, string status) =>
        new()
        {
            IdempotencyKey = WhatsAppSchedule.Key(channel, slot, utc),
            ChannelId = channel,
            Category = slot.Category,
            Purpose = slot.Purpose,
            Slot = slot.Id,
            LocalDate = "2026-11-28",
            ScheduledAtUtc = WhatsAppSchedule.ScheduledUtc(utc, slot),
            CreatedAtUtc = utc,
            Status = status,
            Manual = true,
            ProviderMessageId = status == WhatsAppPublicationStatus.Submitted ? "early-message" : null,
        };

    [Fact]
    public async Task ExchangeRetrieveKeepsTheGoogleQuoteAndDoesNotSendIt()
    {
        await using var db = await TestDbFactory.CreateSqliteAsync();
        var publisher = new RecordingPublisher();
        var quoted = new DateTime(2026, 12, 1, 5, 40, 0, DateTimeKind.Utc);
        var engine = Engine(db, publisher, new DateTime(2026, 12, 1, 5, 55, 0, DateTimeKind.Utc), dryRun: false, rates: new FixedExchange(new ExchangeQuote("run-1", 2840.12m, quoted)), apifyToken: "test-token");
        var row = await engine.PublishSlotAsync("exchange-retrieve");

        Assert.Equal(WhatsAppPublicationStatus.Ready, row!.Status);
        Assert.True(ExchangeRateBulletin.TryRead(row.TraceJson, out var rate, out var quotedAt, out _));
        Assert.Equal(2840.12m, rate);
        Assert.Equal(quoted, quotedAt);
        Assert.Empty(publisher.Texts);
    }

    private static WhatsAppPublishingEngine Engine(Data.KinshoutDbContext db, RecordingPublisher publisher, DateTime utc, bool dryRun, bool enabled = true, bool traffic = false, IApifyExchangeClient? rates = null, string? apifyToken = null)
    {
        var settings = Options.Create(new WhatsAppPublishingSettings
        {
            Enabled = enabled,
            DryRun = dryRun,
            TrafficRedistributionPermitted = traffic,
            ApifyToken = apifyToken ?? (traffic ? "test-token" : ""),
            MinimumPublicationSpacingMinutes = 0,
        });
        return new WhatsAppPublishingEngine(
            db,
            settings,
            new FixedWeather(),
            new IdleTraffic(),
            rates ?? new IdleExchange(),
            publisher,
            new EditorialCandidateSource(db, settings),
            new EmptyKinshasaEventSource(),
            new FixedClock(utc),
            NullLogger<WhatsAppPublishingEngine>.Instance);
    }

    private static Discussion Story(Guid userId, Guid communityId, string topic, string title, DateTime published, bool blocked = false, string? provider = null, bool reviewed = true) =>
        new()
        {
            UserId = userId,
            CommunityId = communityId,
            TopicSlug = topic,
            Title = title,
            Body = title,
            Visibility = "public",
            PublicFeedBlocked = blocked,
            PublicFeedRuleVersion = reviewed ? 1 : 0,
            SourceProvider = provider,
            ExternalPublishedAt = provider is null ? null : published,
            CreatedAt = published,
            LikeCount = 5000,
        };

    private static List<WeatherHour> Hours()
    {
        (int hour, double temp, double apparent, int pop, double rain, int code)[] rows =
        [
            (6, 24.1, 29.2, 25, 0, 45), (7, 24.5, 29.5, 25, 0, 3), (8, 25.4, 30.2, 21, 0, 3),
            (9, 26.5, 31.2, 15, 0, 3), (10, 27.0, 31.3, 10, 0.10, 51), (11, 27.3, 32.2, 6, 0, 3),
            (12, 28.2, 33.1, 3, 0, 3), (13, 29.0, 33.7, 2, 0, 3), (14, 29.5, 33.9, 3, 0, 2),
            (15, 30.0, 34.3, 6, 0, 1), (16, 29.8, 33.8, 8, 0, 1), (17, 29.0, 33.1, 8, 0, 2),
            (18, 27.8, 32.6, 6, 0, 3), (19, 27.4, 32.6, 6, 0, 3), (20, 27.3, 32.6, 8, 0, 3),
            (21, 26.8, 31.8, 11, 0, 3), (22, 26.1, 30.8, 12, 0, 3), (23, 25.4, 30.4, 10, 0, 2),
        ];
        return rows.Select(r => new WeatherHour(new DateTime(2026, 11, 28, r.hour, 0, 0), r.temp, r.apparent, r.pop, r.rain, r.code, 4)).ToList();
    }

    private static int Count(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }
        return count;
    }

    private sealed class FixedClock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc, TimeSpan.Zero);
    }

    private sealed class FixedWeather : IOpenMeteoForecastClient
    {
        public Task<WeatherDay?> GetKinshasaAsync(DateTime localDate, CancellationToken ct) =>
            Task.FromResult<WeatherDay?>(new WeatherDay(localDate.Date, 24, 30, 29, 34, Hours()));
    }

    private sealed class IdleTraffic : IApifyTrafficClient
    {
        public Task<TrafficMeasurement> MeasureAsync(DateTime observedAtUtc, CancellationToken ct) =>
            Task.FromResult(new TrafficMeasurement(null, []));
    }

    private sealed class IdleExchange : IApifyExchangeClient
    {
        public Task<ExchangeQuote?> QuoteAsync(DateTime collectedAtUtc, CancellationToken ct) =>
            Task.FromResult<ExchangeQuote?>(null);
    }

    private sealed class FixedExchange(ExchangeQuote quote) : IApifyExchangeClient
    {
        public Task<ExchangeQuote?> QuoteAsync(DateTime collectedAtUtc, CancellationToken ct) =>
            Task.FromResult<ExchangeQuote?>(quote);
    }

    private sealed class RecordingPublisher : IWhatsAppChannelPublisher
    {
        public List<string> Texts { get; } = [];
        public Task<ChannelPublishResult> SendTextAsync(string destination, string body, CancellationToken ct)
        {
            Texts.Add(body);
            return Task.FromResult(new ChannelPublishResult(true, "msg", false, false, false, null));
        }
        public Task<ChannelPublishResult> SendPollAsync(string destination, string question, IReadOnlyList<string> options, CancellationToken ct) =>
            Task.FromResult(new ChannelPublishResult(false, null, true, false, false, "unsupported"));
        public Task<bool> MessageExistsAsync(string destination, string messageId, CancellationToken ct) =>
            Task.FromResult(false);
    }
}
