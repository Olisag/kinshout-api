namespace Kinshout.Api.Services.WhatsApp;

public sealed record TrafficObservation(
    string RouteId,
    string RoadName,
    string Segment,
    int? CurrentSeconds,
    int? ReferenceSeconds,
    string? ProviderLevel,
    bool ClosureConfirmed,
    DateTime ObservedAtUtc,
    string? Via);

public enum TrafficClass
{
    Fluid,
    Slow,
    Busy,
    Heavy,
    Closed,
    Unavailable,
}

public static class TrafficBulletinComposer
{

    public static string Store(IReadOnlyList<TrafficObservation> observations) =>
        System.Text.Json.JsonSerializer.Serialize(observations);

    public static IReadOnlyList<TrafficObservation> Restore(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];
        return System.Text.Json.JsonSerializer.Deserialize<List<TrafficObservation>>(json) ?? [];
    }

    public static int WholeMinutes(int seconds) =>
        (int)Math.Round(seconds / 60d, MidpointRounding.AwayFromZero);

    public static IReadOnlyList<TrafficObservation> Ranked(IReadOnlyList<TrafficObservation> observations, DateTime localNow, int maxAgeMinutes, int maxSegments, bool freshOnly)
    {
        var rows = observations
            .Where(observation => Classify(observation) != TrafficClass.Unavailable)
            .Where(observation => observation.CurrentSeconds is not null || observation.ClosureConfirmed);
        if (freshOnly)
            rows = rows.Where(observation => AgeMinutes(observation, localNow) <= maxAgeMinutes);
        return rows
            .OrderBy(observation => Rank(Classify(observation)))
            .ThenByDescending(DisplayedDelay)
            .Take(maxSegments)
            .ToList();
    }

    public static TrafficClass Classify(TrafficObservation observation)
    {
        if (observation.ClosureConfirmed)
            return TrafficClass.Closed;
        if (observation.CurrentSeconds is null)
            return TrafficClass.Unavailable;
        if (!string.IsNullOrWhiteSpace(observation.ProviderLevel))
        {
            return observation.ProviderLevel.Trim().ToLowerInvariant() switch
            {
                "heavy" => TrafficClass.Heavy,
                "moderate" or "medium" => TrafficClass.Busy,
                "light" or "low" => TrafficClass.Fluid,
                _ => FromRatio(observation),
            };
        }
        return FromRatio(observation);
    }

    public static TrafficClass FromRatio(TrafficObservation observation)
    {
        if (observation.CurrentSeconds is null || observation.ReferenceSeconds is null || observation.ReferenceSeconds <= 0)
            return observation.CurrentSeconds is null ? TrafficClass.Unavailable : TrafficClass.Fluid;
        var ratio = observation.CurrentSeconds.Value / (double)observation.ReferenceSeconds.Value;
        if (ratio < 1.20)
            return TrafficClass.Fluid;
        if (ratio < 1.50)
            return TrafficClass.Slow;
        if (ratio < 2.00)
            return TrafficClass.Busy;
        return TrafficClass.Heavy;
    }

    public static string? Format(IReadOnlyList<TrafficObservation> observations, DateTime localNow, int maxAgeMinutes, int minSegments, int maxSegments, out string skipReason) =>
        Format(observations, localNow, maxAgeMinutes, minSegments, maxSegments, "traffic-morning-publish", "https://kinoiserie.com/", out skipReason);

    public static string PeriodName(string slotId) => slotId switch
    {
        var id when id.Contains("midday", StringComparison.Ordinal) => "Point de midi",
        var id when id.Contains("afternoon", StringComparison.Ordinal) => "Point de l’après-midi",
        var id when id.Contains("evening", StringComparison.Ordinal) => "Point du soir",
        _ => "Point du matin",
    };

    public static string PeriodClosing(string slotId) => slotId switch
    {
        var id when id.Contains("midday", StringComparison.Ordinal) => "Bon courage à tous ceux qui sont sur la route !",
        var id when id.Contains("afternoon", StringComparison.Ordinal) => "Bon courage à tous ceux qui prennent la route !",
        var id when id.Contains("evening", StringComparison.Ordinal) => "Courage à tous ceux qui rentrent à la maison ! 💪🏾",
        _ => "Bonne route et bonne journée, les Kinois !",
    };

    public static string UtilityFooter(string? destinationUrl)
    {
        var home = string.IsNullOrWhiteSpace(destinationUrl) ? "https://kinoiserie.com/" : destinationUrl.Trim();
        if (!home.EndsWith('/'))
            home += "/";
        return $"🌐 Retrouvez-nous sur Kinoiserie :\n{home}";
    }

    public static string? Format(IReadOnlyList<TrafficObservation> observations, DateTime localNow, int maxAgeMinutes, int minSegments, int maxSegments, string periodSlotId, string destinationUrl, out string skipReason)
    {
        var fresh = observations
            .Where(o => AgeMinutes(o, localNow) <= maxAgeMinutes)
            .Where(o => Classify(o) != TrafficClass.Unavailable)
            .Where(o => o.CurrentSeconds is not null || o.ClosureConfirmed)
            .ToList();
        if (fresh.Count < minSegments)
        {
            skipReason = "not-enough-fresh-segments";
            return null;
        }
        var ranked = fresh
            .OrderBy(o => Rank(Classify(o)))
            .ThenByDescending(DisplayedDelay)
            .Take(maxSegments)
            .ToList();
        var stamps = ranked.Select(o => o.ObservedAtUtc).ToList();
        var oldest = stamps.Min();
        var newest = stamps.Max();
        var observed = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(newest, DateTimeKind.Utc), FeedImportClock.Kinshasa());
        var lines = new List<string>
        {
            "*🚦 KIN TRAFIC | by Kinoiserie*",
            "",
            $"📅 {WeatherBulletinComposer.FrenchDate(observed)}",
            ((newest - oldest).TotalMinutes > 10
                ? $"🕒 Situation entre {Clock(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(oldest, DateTimeKind.Utc), FeedImportClock.Kinshasa()))} et {Clock(observed)}"
                : $"🕒 Situation à {Clock(observed)}") + $" — {PeriodName(periodSlotId)}",
            "",
        };
        for (var i = 0; i < ranked.Count; i++)
        {
            if (i > 0)
                lines.Add("");
            lines.AddRange(Block(ranked[i]));
        }
        lines.Add("");
        lines.Add(PeriodClosing(periodSlotId));
        lines.Add("");
        lines.Add(UtilityFooter(destinationUrl));
        skipReason = "";
        return string.Join("\n", lines);
    }

    public static bool QualifiesForMidday(IReadOnlyList<TrafficObservation> current, IReadOnlyList<TrafficObservation>? previous, int minHeavy)
    {
        var heavy = current.Count(o => Classify(o) == TrafficClass.Heavy);
        if (heavy >= minHeavy)
            return true;
        if (current.Any(o => o.ClosureConfirmed))
            return true;
        if (previous is null)
            return false;
        foreach (var item in current)
        {
            var before = previous.FirstOrDefault(p => p.RouteId == item.RouteId);
            if (before?.CurrentSeconds is null || item.CurrentSeconds is null)
                continue;
            var delta = WholeMinutes(item.CurrentSeconds.Value) - WholeMinutes(before.CurrentSeconds.Value);
            if (Math.Abs(delta) >= 10)
                return true;
        }
        return false;
    }

    private static double AgeMinutes(TrafficObservation observation, DateTime localNow)
    {
        var utc = localNow.Kind == DateTimeKind.Utc
            ? localNow
            : TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localNow, DateTimeKind.Unspecified), FeedImportClock.Kinshasa());
        return (utc - DateTime.SpecifyKind(observation.ObservedAtUtc, DateTimeKind.Utc)).TotalMinutes;
    }

    private static int Rank(TrafficClass kind) => kind switch
    {
        TrafficClass.Closed => 0,
        TrafficClass.Heavy => 1,
        TrafficClass.Busy => 2,
        TrafficClass.Slow => 3,
        TrafficClass.Fluid => 4,
        _ => 5,
    };

    public static int? ExtraMinutes(TrafficObservation observation)
    {
        var delay = DisplayedDelay(observation);
        return delay > 0 ? delay : null;
    }

    private static int DisplayedDelay(TrafficObservation observation)
    {
        if (observation.CurrentSeconds is null || observation.ReferenceSeconds is null)
            return 0;
        var delay = WholeMinutes(observation.CurrentSeconds.Value) - WholeMinutes(observation.ReferenceSeconds.Value);
        return delay > 0 ? delay : 0;
    }

    private static IEnumerable<string> Block(TrafficObservation observation)
    {
        var kind = Classify(observation);
        var emoji = kind switch
        {
            TrafficClass.Heavy => "🔴",
            TrafficClass.Busy => "🟠",
            TrafficClass.Slow => "🟡",
            TrafficClass.Closed => "⛔",
            TrafficClass.Unavailable => "⚪",
            _ => "🟢",
        };
        yield return $"{emoji} *{observation.RoadName}*";
        if (!string.IsNullOrWhiteSpace(observation.Segment))
            yield return observation.Segment;
        if (kind == TrafficClass.Closed)
        {
            yield return "Route fermée.";
            yield break;
        }
        var delay = DisplayedDelay(observation);
        if (observation.CurrentSeconds is not null && observation.ReferenceSeconds is not null && delay > 0)
        {
            yield return $"⏱️ {WholeMinutes(observation.CurrentSeconds.Value)} min au lieu de {WholeMinutes(observation.ReferenceSeconds.Value)} min (+{delay} min)";
            yield break;
        }
        if (observation.CurrentSeconds is not null && kind != TrafficClass.Fluid)
        {
            yield return $"⏱️ {WholeMinutes(observation.CurrentSeconds.Value)} min";
            yield break;
        }
        yield return "Circulation fluide.";
    }

    public static string ClosingFor(IReadOnlyList<TrafficObservation> shown, DateTime observedLocal)
    {
        var stuck = shown.Where(o => Classify(o) is TrafficClass.Heavy or TrafficClass.Closed).ToList();
        var slow = shown.Where(o => Classify(o) is TrafficClass.Busy or TrafficClass.Slow).ToList();
        var fluid = shown.Count(o => Classify(o) == TrafficClass.Fluid);
        var lines = Lines(stuck, slow, fluid);
        return lines[Math.Abs(observedLocal.Day + observedLocal.Hour) % lines.Count];
    }

    private static IReadOnlyList<string> Lines(List<TrafficObservation> stuck, List<TrafficObservation> slow, int fluid)
    {
        if (stuck.Count == 1 && slow.Count == 0 && fluid >= 1)
        {
            var road = Name(stuck[0]);
            if (Classify(stuck[0]) == TrafficClass.Closed)
            {
                return
                [
                    $"Une route est fermée : {road}. Les autres avancent. ⛔",
                    $"Tout Kinshasa avance, sauf {road}, qui est fermée. ⛔",
                    $"Si tu n'es pas sur {road}, la ville est ouverte. 🍀",
                ];
            }
            return
            [
                $"Tout Kinshasa avance, sauf {road} qui a décidé de faire grève. 🚧",
                $"Une seule route a mal dormi : {road}. Les autres ont pris leur café. ☕",
                $"Si tu n'es pas sur {road}, c'est ton jour de chance. 🍀",
            ];
        }
        if (stuck.Count == 0 && slow.Count == 1 && fluid >= 1)
        {
            var road = Name(slow[0]);
            return
            [
                $"Presque tout est fluide. {road} a juste un peu traîné. 🐢",
                $"La ville est légère, sauf {road}. Rien de grave. 😌",
                $"{road} hésite. Le reste de Kinshasa a déjà tourné la page. 📖",
            ];
        }
        if (stuck.Count >= 2 && stuck.Count >= fluid)
        {
            return
            [
                "Le trafic a ouvert une école de patience. Premier cours : rester calme. 😤",
                "Aujourd'hui la route fait du yoga. Toi, tu es la position. 🧘",
                "Même les klaxons sont fatigués. Avance doucement. 🐌",
            ];
        }
        if (stuck.Count == 0 && slow.Count == 0)
        {
            return
            [
                "La route est polie aujourd'hui. Profites-en, elle peut changer d'avis. ✨",
                "Circulation douce. Même le klaxon a pris congé. 🤫",
                "La ville roule. Ne réveille pas le trafic. 🌙",
            ];
        }
        if (stuck.Count >= 2)
        {
            var word = stuck.Count switch
            {
                2 => "Deux",
                3 => "Trois",
                4 => "Quatre",
                5 => "Cinq",
                6 => "Six",
                _ => "Plusieurs",
            };
            return
            [
                $"{word} routes boudent, les autres sont de bonne humeur. Choisis ton camp. 🎲",
                "Une partie de la ville avance. L'autre médite. Bonne chance pour le tirage. 🎯",
                "Kinshasa a deux vitesses. Les routes en rouge ont le mauvais rôle. 💛",
            ];
        }
        var worst = Name(stuck.FirstOrDefault() ?? slow[0]);
        return
        [
            $"Kinshasa a deux vitesses. Si tu es sur {worst}, on pense à toi. 💛",
            "Une partie de la ville avance. L'autre médite. Bonne chance pour le tirage. 🎯",
            "Une route boude, les autres hésitent. Choisis ton camp. 🎲",
        ];
    }

    private static string Name(TrafficObservation observation) =>
        string.IsNullOrWhiteSpace(observation.RoadName) ? "une route" : observation.RoadName;

    private static string Clock(DateTime local) => $"{local.Hour:00}h{local.Minute:00}";
}
