namespace Kinshout.Api.Services.WhatsApp;

public sealed record TrafficRoute(
    string Id,
    string RoadName,
    string Origin,
    string Destination,
    string Segment,
    string ViaMustContain,
    bool Enabled,
    string? DisabledReason);

/// <summary>
/// The same Kinshasa corridors are requested every run. Google may change the
/// minutes and the path it chooses. A reading is kept when it stays inside the city.
/// </summary>
public static class TrafficRouteCatalogue
{
    public static IReadOnlyList<TrafficRoute> Routes { get; } =
    [
        new("lumumba-ndjili", "Boulevard Lumumba",
            "Echangeur de Limete, Kinshasa, RDC",
            "Aeroport international de N'djili, Kinshasa, RDC",
            "Échangeur de Limete → Aéroport de Ndjili", "lumumba", true, null),
        new("lumumba-masina", "Boulevard Lumumba",
            "Limete, Boulevard Lumumba, Kinshasa, RDC",
            "Masina, Boulevard Lumumba, Kinshasa, RDC",
            "Limete → Masina", "lumumba", true, null),
        new("novembre-martyrs", "Avenue du 24 Novembre",
            "Batetela, Kinshasa, RDC",
            "Stade des Martyrs, Kinshasa, RDC",
            "Batetela → Stade des Martyrs", "novembre", true, null),
        new("juin-safricas", "Boulevard du 30 Juin",
            "Rond-point Safricas, Kinshasa, RDC",
            "Cercle Elaeis, Kinshasa, RDC",
            "Safricas → Cercle Elaïs", "juin", true, null),
        new("bypass-lemba", "By-Pass",
            "Rond-point Ngaba, Kinshasa, RDC",
            "Lemba, Kinshasa, RDC",
            "Ngaba → Lemba", "bypass", true, null),
        new("victoire-matonge", "Rond-point Victoire",
            "Rond-point Victoire, Kinshasa, RDC",
            "Matonge, Kinshasa, RDC",
            "Vers Matonge", "victoire", true, null),
        new("matadi", "Route de Matadi", "Rond-point Socimat, Ngaliema, Kinshasa, RDC", "Universite Pedagogique Nationale, Mont-Ngafula, Kinshasa, RDC",
            "Socimat → UPN", "matadi", true, null),
        new("huileries", "Avenue des Huileries", "Avenue des Huileries, Limete, Kinshasa, RDC", "Kingabwa, Limete, Kinshasa, RDC",
            "Limete → Kingabwa", "huileries", true, null),
        new("poids-lourds", "Route des Poids Lourds", "Route des Poids Lourds, Limete, Kinshasa, RDC", "Masina, Kinshasa, RDC",
            "Limete → Masina", "poids", true, null),
        new("sendwe", "Boulevard Sendwe", "-4.3355910,15.3237498", "Rond-point Victoire, Kinshasa, RDC",
            "Sendwe → Victoire", "sendwe", true, null),
        new("universite", "Avenue de l'Université", "Rond-point Ngaba, Kinshasa, RDC", "Universite de Kinshasa, Lemba, Kinshasa, RDC",
            "Ngaba → UNIKIN", "universit", true, null),
        new("kasa-vubu", "Avenue Kasa-Vubu", "Rond-point Victoire, Kinshasa, RDC", "Avenue Kasa-Vubu, Kasa-Vubu, Kinshasa, RDC",
            "Victoire → Kasa-Vubu", "kasa", true, null),
        new("mandela", "Rond-point Mandela", "-4.3108733,15.2885351", "-4.3205827,15.2747150",
            "Mandela → Socimat", "mandela", true, null),
        new("bypass-mont-ngafula", "By-Pass", "Rond-point Ngaba, Kinshasa, RDC", "Kimbondo, Mont-Ngafula, Kinshasa, RDC",
            "Ngaba → Mont-Ngafula", "bypass", true, null),
        new("limete-industriel", "Boulevard Lumumba", "Echangeur de Limete, Kinshasa, RDC", "Limete industriel, Limete, Kinshasa, RDC",
            "Échangeur de Limete → Limete industriel", "lumumba", true, null),
    ];

    public static bool IsInKinshasa(double latitude, double longitude) =>
        latitude is <= -4.29 and >= -4.55 && longitude is >= 15.15 and <= 15.55;

    public static bool IsPublishable(
        string? via,
        int? currentSeconds,
        double? distanceMeters,
        (double Latitude, double Longitude)? origin = null,
        (double Latitude, double Longitude)? destination = null)
    {
        if (currentSeconds is null or <= 0 || currentSeconds > 90 * 60)
            return false;
        if (distanceMeters is > 40_000)
            return false;
        if (origin is { } start && !IsInKinshasa(start.Latitude, start.Longitude))
            return false;
        if (destination is { } end && !IsInKinshasa(end.Latitude, end.Longitude))
            return false;
        if (string.IsNullOrWhiteSpace(via))
            return true;
        var text = via.ToLowerInvariant();
        return !text.Contains("lubumbashi", StringComparison.Ordinal)
            && !text.Contains("brazzaville", StringComparison.Ordinal)
            && !text.Contains("pointe-noire", StringComparison.Ordinal)
            && !text.Contains("pointe noire", StringComparison.Ordinal);
    }

    public static bool ViaMatches(TrafficRoute route, string? via)
    {
        if (string.IsNullOrWhiteSpace(via))
            return false;
        var haystack = via.ToLowerInvariant().Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        var needle = route.ViaMustContain.Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (needle == "bypass")
            return haystack.Contains("bypass", StringComparison.Ordinal) || haystack.Contains("bretelle", StringComparison.Ordinal);
        return haystack.Contains(needle, StringComparison.Ordinal);
    }
}
