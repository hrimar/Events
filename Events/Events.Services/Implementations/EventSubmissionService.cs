using Events.Data.Repositories.Interfaces;
using Events.Models.Entities;
using Events.Models.Enums;
using Events.Services.Helpers;
using Events.Services.Interfaces;

namespace Events.Services.Implementations;

public class EventSubmissionService : IEventSubmissionService
{
    private readonly IEventSubmissionRepository _repository;
    private readonly IEventRepository _eventRepository;
    private readonly TimeProvider _timeProvider;

    public EventSubmissionService(IEventSubmissionRepository repository, IEventRepository eventRepository, TimeProvider timeProvider)
    {
        _repository = repository;
        _eventRepository = eventRepository;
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
}
