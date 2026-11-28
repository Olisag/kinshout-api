using Kinshout.Api.Services;

namespace Kinshout.Api.Tests;

public class ExpressEditionSelectorTests
{
    private static readonly DateTime Now = new(2026, 11, 27, 5, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Select_WidensWhenTheDayHasFewerThanFourTellableClips()
    {
        var stories = new[]
        {
            Story("Aujourd'hui", Now.AddHours(-2), views: 100),
            Story("Hier la ville", Now.AddHours(-30), views: 900, body: "Kinshasa raconte une journée de marché et de circulation dans les communes."),
            Story("Un clip sans fichier", Now.AddHours(-1), views: 5000, video: "https://www.youtube.com/watch?v=abc"),
            Story("Bloqué", Now.AddHours(-1), views: 8000, blocked: true),
            Story("Vide", Now.AddHours(-1), views: 8000, body: ExpressEditionSelector.PlaceholderBody),
        };

        var selection = ExpressEditionSelector.Select(stories, Now);

        Assert.True(selection.WidenedTo48Hours);
        Assert.Equal(2, selection.Stories.Count);
        Assert.Equal("Hier la ville", selection.Stories[0].Title);
    }

    [Fact]
    public void Select_RanksBySourceViewsAndCapsMusic()
    {
        var stories = new List<ExpressStoryCandidate>
        {
            Story("Concert un", Now.AddHours(-2), 500, "k/musique", "Un concert acoustique est annoncé à la salle polyvalente de Kinshasa."),
            Story("Concert deux", Now.AddHours(-3), 400, "k/musique", "Un deuxième spectacle musical est annoncé pour le weekend à Kinshasa."),
            Story("Concert trois", Now.AddHours(-1), 9000, "k/musique", "Un troisième concert acoustique affiche complet à Kinshasa ce soir."),
            Story("La ville", Now.AddHours(-4), 200, "k/ville", "La circulation et le marché ont marqué la journée dans plusieurs communes de Kinshasa."),
            Story("Humour", Now.AddHours(-5), 150, "k/humour", "Un compliment inattendu a fait rire tout le monde au studio de Kinshasa."),
            Story("Culture", Now.AddHours(-6), 120, "k/culture", "Les voyages dans la ville laissent des souvenirs que les habitants aiment raconter."),
        };

        var selection = ExpressEditionSelector.Select(stories, Now);

        Assert.False(selection.WidenedTo48Hours);
        Assert.Equal(5, selection.Stories.Count);
        Assert.Equal(2, selection.Stories.Count(item => ExpressEditionSelector.CategoryOf(item) == "musique"));
        Assert.DoesNotContain(selection.Stories, item => item.Title == "Concert deux");
        Assert.Equal("Concert trois", selection.Stories[0].Title);
    }

    [Fact]
    public void Select_DropsANearCopyOfAStoryAlreadyChosen()
    {
        var stories = new[]
        {
            Story(
                "Les bons souvenirs de mes voyages dans ma ville",
                Now.AddHours(-2),
                1000,
                body: "Les bons souvenirs de mes voyages dans ma ville restent vivants chez les habitants de Kinshasa."),
            Story(
                "Les bons souvenirs de mes voyages dans ma ville aujourd'hui",
                Now.AddHours(-3),
                900,
                body: "Les bons souvenirs de mes voyages dans ma ville restent vivants chez les habitants de Kinshasa."),
            Story("Autre sujet", Now.AddHours(-4), 100, "k/ville", "Le marché central a rouvert ses allées après la pluie de la matinée."),
            Story("Humour local", Now.AddHours(-5), 90, "k/humour", "Une blague de quartier a fait rire les passants devant le stade."),
            Story("Diaspora", Now.AddHours(-6), 80, "k/foi", "José de Londres raconte les défis de sa vie de couple dans la diaspora congolaise en Europe."),
        };

        var selection = ExpressEditionSelector.Select(stories, Now);

        Assert.Single(selection.Stories, item => item.Title.Contains("souvenirs", StringComparison.OrdinalIgnoreCase));
    }

    private static ExpressStoryCandidate Story(
        string title,
        DateTime arrived,
        long views,
        string? community = "k/culture",
        string? body = null,
        string? video = "/api/videos/abc/stream",
        bool blocked = false) =>
        new(
            Guid.NewGuid(),
            title,
            body ?? $"{title}. Le détail tient dans le texte déjà publié, sans rien ajouter.",
            community,
            "auteur",
            video,
            arrived,
            views,
            SourceEngagement: 10,
            blocked);
}
