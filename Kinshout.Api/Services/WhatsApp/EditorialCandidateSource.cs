using Kinshout.Api.Configuration;
using Kinshout.Api.Data;
using Kinshout.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kinshout.Api.Services.WhatsApp;

public interface IKinshasaEventSource
{
    Task<IReadOnlyList<KinshasaEvent>> UpcomingAsync(CancellationToken ct);
}

/// <summary>No structured event store exists yet. The slot stays quiet instead of guessing.</summary>
public sealed class EmptyKinshasaEventSource : IKinshasaEventSource
{
    public Task<IReadOnlyList<KinshasaEvent>> UpcomingAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<KinshasaEvent>>([]);
}

public sealed class EditorialCandidateSource(KinshoutDbContext db, IOptions<WhatsAppPublishingSettings> settings)
{
    public async Task<EditorialStory?> NextAsync(string category, DateTime utcNow, CancellationToken ct) =>
        (await SelectAsync(category, utcNow, ct)).Story;

    public async Task<EditorialSelection> SelectAsync(string category, DateTime utcNow, CancellationToken ct)
    {
        if (category is not ("essentiel" or "buzz" or "insolite" or "musique" or "fierte"))
            return new EditorialSelection(null, category, "no-eligible-story preferred=0 eligible=0");

        var stories = await LoadAsync(category, utcNow, ct);
        var preferredSince = utcNow.Subtract(EditorialClassification.Preferred(category));
        var preferred = stories.Where(s => s.Matches && s.Story.PublishedAtUtc >= preferredSince).ToList();
        var chosen = preferred.FirstOrDefault() ?? stories.FirstOrDefault(s => s.Matches);
        if (chosen is not null)
        {
            var window = preferred.Count > 0 ? "preferred" : "fallback-window";
            return new EditorialSelection(chosen.Story, category, $"{window} preferred={preferred.Count} eligible={stories.Count(s => s.Matches)}");
        }

        var fallback = EditorialClassification.FallbackFormatter(category);
        if (fallback is not null)
        {
            var alternate = stories.Where(s => s.FallbackMatches).ToList();
            if (alternate.Count > 0)
                return new EditorialSelection(alternate[0].Story, fallback, $"fallback-category preferred=0 eligible=0 alternate={alternate.Count}");
        }

        return new EditorialSelection(null, category, $"no-eligible-story preferred={preferred.Count} eligible=0");
    }

    public async Task<IReadOnlyList<EditorialStory>> HighlightsAsync(DateTime utcNow, CancellationToken ct)
    {
        var stories = await EligibleAsync(utcNow, TimeSpan.FromDays(7), allowPreviouslyPublished: true, ct);
        return stories
            .GroupBy(s => s.TopicSlug ?? s.Id.ToString())
            .Select(g => g.First())
            .Take(5)
            .ToList();
    }

    public async Task<IReadOnlyCollection<string>> UsedPromptIdsAsync(DateTime utcNow, CancellationToken ct)
    {
        var since = utcNow.AddDays(-60);
        return await db.WhatsAppPublications
            .Where(p => p.Category == "interaction" && p.ProviderReference != null && p.CreatedAtUtc >= since)
            .Select(p => p.ProviderReference!)
            .ToListAsync(ct);
    }

    private sealed record Classified(EditorialStory Story, bool Matches, bool FallbackMatches);

    private async Task<List<Classified>> LoadAsync(string category, DateTime utcNow, CancellationToken ct)
    {
        var since = utcNow.Subtract(EditorialClassification.FallbackWindow(category));
        var stories = await EligibleAsync(utcNow, EditorialClassification.FallbackWindow(category), allowPreviouslyPublished: false, ct);
        var fallback = EditorialClassification.FallbackFormatter(category);
        return stories
            .Where(s => s.PublishedAtUtc >= since)
            .Select(s =>
            {
                if (EditorialClassification.IsOutsideTheCongo(s.Title))
                    return new Classified(s, false, false);
                var labels = EditorialClassification.Labels(s.TopicSlug, s.CommunitySlug, s.Title);
                var matches = EditorialClassification.Matches(category, labels);
                var alternate = fallback is not null && EditorialClassification.Matches(fallback, labels);
                return new Classified(s, matches, alternate);
            })
            .Where(s => s.Matches || s.FallbackMatches)
            .ToList();
    }

    private async Task<List<EditorialStory>> EligibleAsync(DateTime utcNow, TimeSpan window, bool allowPreviouslyPublished, CancellationToken ct)
    {
        var since = utcNow.Subtract(window);
        var duplicateSince = utcNow.AddDays(-Math.Max(1, settings.Value.EditorialDuplicateWindowDays));
        var used = allowPreviouslyPublished
            ? new HashSet<Guid>()
            : (await db.WhatsAppPublications
                .Where(p => p.DiscussionId != null
                    && p.CreatedAtUtc >= duplicateSince
                    && p.Purpose == WhatsAppPublicationPurpose.Publish
                    && p.Status != WhatsAppPublicationStatus.Skipped
                    && p.Status != WhatsAppPublicationStatus.Failed
                    && p.Status != WhatsAppPublicationStatus.Expired
                    && p.Status != WhatsAppPublicationStatus.Cancelled
                    && p.Category != "highlights")
                .Select(p => p.DiscussionId!.Value)
                .ToListAsync(ct)).ToHashSet();

        var rows = await db.Discussions
            .AsNoTracking()
            .Where(d => !d.PublicFeedBlocked)
            .Where(d => d.Visibility == CommunityVisibilities.Public)
            .Where(d => d.TopicSlug != "politique")
            .OrderByDescending(d => d.ExternalPublishedAt ?? d.CreatedAt)
            .Take(400)
            .Select(d => new
            {
                d.Id,
                d.Title,
                d.Body,
                d.TopicSlug,
                CommunitySlug = d.Community != null ? d.Community.Slug : null,
                d.SourceProvider,
                d.SourceOriginalAuthor,
                d.PublicFeedRuleVersion,
                d.ExternalPublishedAt,
                d.CreatedAt,
                d.SourceEngagementScore,
            })
            .ToListAsync(ct);

        return rows
            .Where(d => !used.Contains(d.Id))
            .Select(d =>
            {
                var external = !string.IsNullOrWhiteSpace(d.SourceProvider)
                    && !d.SourceProvider.Equals(DiscussionSourceProvider.Kinshout, StringComparison.OrdinalIgnoreCase);
                DateTime? published = external ? d.ExternalPublishedAt : d.CreatedAt;
                if (external && d.PublicFeedRuleVersion <= 0)
                    return null;
                if (published is null || published < since || published > utcNow.AddMinutes(5))
                    return null;
                return new EditorialStory(d.Id, d.Title, d.Body, d.SourceOriginalAuthor, d.TopicSlug, published.Value, d.SourceEngagementScore, d.CommunitySlug);
            })
            .Where(s => s is not null)
            .Select(s => s!)
            .OrderByDescending(s => s.PublishedAtUtc)
            .ToList();
    }
}
