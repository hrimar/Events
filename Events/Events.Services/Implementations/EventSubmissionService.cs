using Events.Data.Repositories.Interfaces;
using Events.Models.Entities;
using Events.Models.Enums;
using Events.Services.Interfaces;

namespace Events.Services.Implementations;

public class EventSubmissionService : IEventSubmissionService
{
    private readonly IEventSubmissionRepository _repository;
    private readonly TimeProvider _timeProvider;

    public EventSubmissionService(IEventSubmissionRepository repository, TimeProvider timeProvider)
    {
        _repository = repository;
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
}
