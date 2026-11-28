using Kinshout.ExternalImporter.Providers.Scraping;

namespace Kinshout.Api.Tests;

public class CongoleseRelevanceGateTests
{
    [Fact]
    public void GenericParisNewsIsRejected()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Grève des syndicats d'Aéroports de Paris pour Noël",
            "Les syndicats d'Aéroports de Paris appellent à la grève.");

        Assert.Equal(CongoleseRelevanceGate.CongoleseRelevanceStatus.NotRelevant, assessment.Status);
        Assert.Equal("foreign-news", assessment.RejectionReason);
        Assert.False(CongoleseRelevanceGate.MayPublish(assessment));
    }

    [Fact]
    public void GenericBrusselsNewsIsRejected()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Musée Kanal à Bruxelles sans parking",
            "Le musée bruxellois n'a pas de parking.");

        Assert.Equal("foreign-news", assessment.RejectionReason);
        Assert.False(CongoleseRelevanceGate.MayPublish(assessment));
    }

    [Fact]
    public void NbaBettingPredictionIsRejected()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Folie en NBA avec un pari gagnant",
            "FOLIE EN #NBA 25€ posés, 10.150€ à la clé #TeamParieur",
            engagementScore: 1_000_000);

        Assert.Equal("betting", assessment.RejectionReason);
        Assert.False(CongoleseRelevanceGate.MayPublish(assessment));
    }

    [Fact]
    public void BettingPromotionIsRejectedEvenWhenItMentionsCongo()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Code promo 1xBet",
            "Gagnez avec ce code promo sur le match des Congolais.");

        Assert.Equal("betting", assessment.RejectionReason);
    }

    [Fact]
    public void CongoleseCulturalEventInParisStaysEligible()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Fally Ipupa en concert à Paris",
            "La salle affiche complet pour le concert.");

        Assert.Equal(CongoleseRelevanceGate.CongoleseRelevanceStatus.Relevant, assessment.Status);
        Assert.Equal("diaspora", assessment.ConnectionType);
        Assert.Contains("fally", assessment.Entities);
        Assert.Null(assessment.RejectionReason);
    }

    [Fact]
    public void CongoleseDiasporaEventInBrusselsStaysEligible()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "La communauté congolaise de Bruxelles",
            "La diaspora se retrouve pour une fête.");

        Assert.Equal(CongoleseRelevanceGate.CongoleseRelevanceStatus.Relevant, assessment.Status);
        Assert.Equal("diaspora", assessment.ConnectionType);
    }

    [Fact]
    public void CongoleseNbaAthleteStaysEligible()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Jonathan Kuminga brille en NBA",
            "Le basketteur congolais marque 30 points.");

        Assert.Equal(CongoleseRelevanceGate.CongoleseRelevanceStatus.Relevant, assessment.Status);
        Assert.Equal("sport", assessment.ConnectionType);
    }

    [Fact]
    public void FrenchLanguageAloneDoesNotQualify()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Le musée est fermé aujourd'hui",
            "Les visiteurs sont renvoyés à la maison.");

        Assert.Equal("no-congolese-connection", assessment.RejectionReason);
    }

    [Fact]
    public void AVerifiedAccountDoesNotQualifyItsOwnParisTweet()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Déplacement du groupe à Paris",
            "Le groupe pour le déplacement à Paris.");

        Assert.Equal("foreign-news", assessment.RejectionReason);
        Assert.False(CongoleseRelevanceGate.MayPublish(assessment));
    }

    [Fact]
    public void ACongoHashtagAloneDoesNotQualify()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Ça buzz",
            "Incroyable vidéo #RDC #Congo");

        Assert.Equal("hashtag-only", assessment.RejectionReason);
    }

    [Fact]
    public void HighEngagementCannotOverrideARejection()
    {
        var quiet = CongoleseRelevanceGate.Assess("Cathédrale Notre-Dame de Paris", "La cathédrale.");
        var loud = CongoleseRelevanceGate.Assess(
            "Cathédrale Notre-Dame de Paris",
            "La cathédrale.",
            engagementScore: 5_000_000);

        Assert.Equal(quiet.Status, loud.Status);
        Assert.Equal("foreign-news", loud.RejectionReason);
    }

    [Fact]
    public void AContentShortageCannotOverrideARejection()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Le Paris rêvé de la mairie de Paris",
            "Les rues sans voitures.");

        Assert.False(CongoleseRelevanceGate.MayPublish(assessment));
    }

    [Fact]
    public void AnUncertainCandidateIsNotPublished()
    {
        var empty = CongoleseRelevanceGate.Assess(null, "  ");
        var incidental = CongoleseRelevanceGate.Assess(
            "Le maire de Paris cite le Congo",
            "Une phrase dans un discours sur l'Afrique.");

        Assert.Equal(CongoleseRelevanceGate.CongoleseRelevanceStatus.Uncertain, empty.Status);
        Assert.Equal("missing-subject", empty.RejectionReason);
        Assert.Equal(CongoleseRelevanceGate.CongoleseRelevanceStatus.Uncertain, incidental.Status);
        Assert.Equal("incidental-mention", incidental.RejectionReason);
        Assert.False(CongoleseRelevanceGate.MayPublish(empty));
        Assert.False(CongoleseRelevanceGate.MayPublish(incidental));
    }

    [Fact]
    public void RepublicOfCongoWithoutDrcRelevanceIsRejected()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Circulation à Brazzaville",
            "La République du Congo annonce des travaux.");

        Assert.Equal("republic-of-congo", assessment.RejectionReason);
    }

    [Fact]
    public void KinshasaGamblingWarningStaysEligible()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Mise en garde à Kinshasa",
            "La police met en garde contre les paris sportifs illégaux.");

        Assert.Equal(CongoleseRelevanceGate.CongoleseRelevanceStatus.Relevant, assessment.Status);
        Assert.Equal("public-safety", assessment.ConnectionType);
    }

    [Fact]
    public void AComparisonAboutEducationInCongoStaysEligible()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "José de Londres compare l'éducation",
            "Il compare l'éducation des enfants au Congo et en Europe.");

        Assert.Equal(CongoleseRelevanceGate.CongoleseRelevanceStatus.Relevant, assessment.Status);
        Assert.Contains("au congo", assessment.Entities);
    }

    [Fact]
    public void KinshasaCityNewsStaysEligible()
    {
        var assessment = CongoleseRelevanceGate.Assess(
            "Circulation difficile à Limete",
            "Le boulevard est chargé ce matin à Kinshasa.");

        Assert.Equal(CongoleseRelevanceGate.CongoleseRelevanceStatus.Relevant, assessment.Status);
        Assert.Equal("city", assessment.ConnectionType);
        Assert.NotEmpty(assessment.Evidence!);
    }

    [Fact]
    public void RejectionReasonIsRecorded()
    {
        var assessment = CongoleseRelevanceGate.Assess("PSG gagne à Paris", "Ligue 1.");

        Assert.False(string.IsNullOrWhiteSpace(assessment.RejectionReason));
        Assert.Null(assessment.ConnectionType);
        Assert.Empty(assessment.Entities);
    }

    [Fact]
    public void DiscoveryQueriesCannotEstablishRelevance()
    {
        var when = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
        var subjects = new[]
        {
            new Kinshout.ExternalImporter.Configuration.CatalogueSubject("Fally Ipupa", "\"Fally Ipupa\"", "musique", ["fally"]),
        };

        var queries = FeedDiscoveryPlanner.SelectForPlatform("tiktok", when, 4, subjects)
            .Concat(FeedDiscoveryPlanner.TikTokSearches(when))
            .Concat(FeedDiscoveryPlanner.FacebookSearches(when, ["iamwerrason"]));

        Assert.All(queries, query => Assert.False(query.SearchEstablishesRelevance));
    }

    [Fact]
    public void XSearchNoLongerTreatsParisOrBrusselsAsEnough()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..",
            "Kinshout.ExternalImporter",
            "appsettings.json"));
        var json = File.ReadAllText(path);
        var query = json[json.IndexOf("apify-twitter-posts-scraper", StringComparison.Ordinal)..];

        Assert.DoesNotContain(" OR paris", query, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" OR bruxelles", query, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" OR diaspora", query, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("johannesburg", query, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("kinshasa", query, StringComparison.OrdinalIgnoreCase);
    }
}
