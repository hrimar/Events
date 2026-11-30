using Events.Data.Repositories.Interfaces;
using Events.Models.Entities;
using Events.Models.Enums;
using Events.Services.Caching;
using Events.Services.Helpers;
using Events.Services.Interfaces;

namespace Events.Services.Implementations;

public class EventSubmissionService : IEventSubmissionService
{
    private const string DefaultCity = "София";

    // Rejected and spam submissions are deleted after this time (GS-REQ-011, 11.7).
    private static readonly TimeSpan RejectedRetention = TimeSpan.FromDays(90);

    private readonly IEventSubmissionRepository _repository;
    private readonly IEventRepository _eventRepository;
    private readonly IVenueService _venueService;
    private readonly IEventCacheInvalidator _cacheInvalidator;
    private readonly TimeProvider _timeProvider;

    public EventSubmissionService(
        IEventSubmissionRepository repository,
        IEventRepository eventRepository,
        IVenueService venueService,
        IEventCacheInvalidator cacheInvalidator,
        TimeProvider timeProvider)
    {
        _repository = repository;
        _eventRepository = eventRepository;
        _venueService = venueService;
        _cacheInvalidator = cacheInvalidator;
        _timeProvider = timeProvider;
    }

    public async Task SubmitAsync(EventSubmission submission, CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        submission.Status = EventSubmissionStatus.Pending;
        submission.SubmittedAtUtc = utcNow;
        submission.ConsentAtUtc = utcNow;

        await _repository.AddAsync(submission, cancellationToken);
    }

    public async Task<EventSubmission?> GetOwnAsync(int id, string userId, CancellationToken cancellationToken = default)
    {
        var submission = await _repository.GetDetailsAsync(id, cancellationToken);
        return submission?.UserId == userId ? submission : null;
    }

    public async Task<List<EventSubmission>> GetForUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        return await _repository.GetByUserAsync(userId, cancellationToken);
    }

    public async Task<List<EventSubmission>> GetByStatusAsync(
        EventSubmissionStatus status, int skip, int take, CancellationToken cancellationToken = default)
    {
        return await _repository.GetByStatusAsync(status, skip, take, cancellationToken);
    }

    public async Task<Dictionary<EventSubmissionStatus, int>> CountByStatusAsync(CancellationToken cancellationToken = default)
    {
        return await _repository.CountByStatusAsync(cancellationToken);
    }

    public async Task<EventSubmission?> GetDetailsAsync(int id, CancellationToken cancellationToken = default)
    {
        return await _repository.GetDetailsAsync(id, cancellationToken);
    }

    public async Task<EventSubmission?> GetForUpdateAsync(int id, CancellationToken cancellationToken = default)
    {
        return await _repository.GetForUpdateAsync(id, cancellationToken);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _repository.SaveChangesAsync(cancellationToken);
    }

    public async Task<List<Event>> FindPossibleDuplicatesAsync(EventSubmission submission)
    {
        var lastDay = submission.EndDate ?? submission.StartDate;
        var events = await _eventRepository.GetByDateRangeAsync(submission.StartDate.Date, lastDay.Date.AddDays(1).AddTicks(-1));
        var title = VenueNormalizer.Normalize(submission.Name);

        return events
            .Where(e => (title != null && VenueNormalizer.Normalize(e.Name) == title) ||
                        (submission.CanonicalVenueId.HasValue && e.CanonicalVenueId == submission.CanonicalVenueId))
            .OrderBy(e => e.Date)
            .ThenBy(e => e.StartTime)
            .ToList();
    }

    public async Task<int> ApproveAsync(int id, string reviewerId, string reviewerName, IReadOnlyCollection<int> tagIds)
    {
        var submission = await _repository.GetForUpdateAsync(id)
            ?? throw new InvalidOperationException($"Submission {id} was not found.");
        if (submission.Status != EventSubmissionStatus.Pending)
            throw new InvalidOperationException("Only a pending submission can be approved.");

        var venue = await GetOrBuildVenueAsync(submission);
        var events = BuildEvents(submission, venue, tagIds, _timeProvider.GetUtcNow().UtcDateTime);

        submission.Status = EventSubmissionStatus.Approved;
        MarkReviewed(submission, reviewerId, reviewerName);

        await _repository.SaveApprovalAsync(submission, events);
        _cacheInvalidator.Invalidate();

        return events[0].Id;
    }

    public async Task RejectAsync(int id, string reviewerId, string reviewerName, string? reason, bool isSpam)
    {
        var submission = await _repository.GetForUpdateAsync(id)
            ?? throw new InvalidOperationException($"Submission {id} was not found.");
        if (submission.Status != EventSubmissionStatus.Pending)
            throw new InvalidOperationException("Only a pending submission can be rejected.");

        submission.Status = isSpam ? EventSubmissionStatus.Spam : EventSubmissionStatus.Rejected;
        // Spam is shown to the organizer as "Rejected" without a reason (11.4.3).
        submission.RejectionReason = isSpam || string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        MarkReviewed(submission, reviewerId, reviewerName);

        await _repository.SaveChangesAsync();
    }

    public async Task<bool> IsImageUsedElsewhereAsync(EventSubmission submission)
    {
        return await _repository.CountOthersUsingImageAsync(submission.ImageUrl, submission.Id) > 0 ||
               await _eventRepository.CountOtherEventsUsingImageAsync(submission.ImageUrl, submission.ThumbnailUrl, 0) > 0;
    }

    public async Task<int> DeleteExpiredRejectedAsync()
    {
        return await _repository.DeleteRejectedReviewedBeforeAsync(_timeProvider.GetUtcNow().UtcDateTime - RejectedRetention);
    }

    private void MarkReviewed(EventSubmission submission, string reviewerId, string reviewerName)
    {
        submission.ReviewedByUserId = reviewerId;
        submission.ReviewedBy = reviewerName;
        submission.ReviewedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
    }

    // The chosen venue, or a new one from the name and address the organizer typed (11.6.4).
    private async Task<CanonicalVenue> GetOrBuildVenueAsync(EventSubmission submission)
    {
        if (submission.CanonicalVenueId.HasValue)
        {
            return await _venueService.GetByIdAsync(submission.CanonicalVenueId.Value)
                ?? throw new InvalidOperationException("The chosen venue no longer exists.");
        }

        if (string.IsNullOrWhiteSpace(submission.NewVenueName))
            throw new InvalidOperationException("Choose a venue or enter the name of a new one.");

        var name = submission.NewVenueName.Trim();
        return new CanonicalVenue
        {
            Name = name,
            NameEn = CyrillicTransliterator.ToLatin(name),
            Slug = await _venueService.GenerateUniqueSlugAsync(name),
            Address = submission.NewVenueAddress?.Trim(),
            City = DefaultCity
        };
    }

    // One normal event per day of the submission (no EndDate on Event, user decision 28.11.2026).
    private static List<Event> BuildEvents(EventSubmission submission, CanonicalVenue venue, IReadOnlyCollection<int> tagIds, DateTime utcNow)
    {
        var lastDay = submission.EndDate ?? submission.StartDate;
        var events = new List<Event>();

        for (var day = submission.StartDate.Date; day <= lastDay.Date; day = day.AddDays(1))
        {
            var newEvent = new Event
            {
                Name = submission.Name,
                Date = day,
                StartTime = submission.StartTime,
                City = string.IsNullOrWhiteSpace(venue.City) ? DefaultCity : venue.City,
                Location = venue.Name,
                Description = EncodePlainText(submission.Description),
                ImageUrl = submission.ImageUrl,
                ThumbnailUrl = submission.ThumbnailUrl,
                TicketUrl = submission.TicketUrl,
                IsFree = submission.IsFree,
                CategoryId = submission.CategoryId,
                SubCategoryId = submission.SubCategoryId,
                Status = EventStatus.Published,
                Source = EventSource.OrganizerForm,
                CreatedAt = utcNow,
                UpdatedAt = utcNow
            };

            // A new venue is inserted once, together with the events (same instance on all of them).
            if (venue.Id == 0)
                newEvent.CanonicalVenue = venue;
            else
                newEvent.CanonicalVenueId = venue.Id;

            foreach (var tagId in tagIds.Distinct())
            {
                newEvent.EventTags.Add(new EventTag { TagId = tagId });
            }

            events.Add(newEvent);
        }

        return events;
    }

    // The event page shows the description as HTML (line breaks become <br>), so the organizer's plain text is encoded:
    // their "<", ">" and "&" stay text and cannot add markup (11.2: plain text, no HTML).
    private static string EncodePlainText(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
