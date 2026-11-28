using Events.Models.Entities;

namespace Events.Services.Interfaces;

// Organizer "Add event" submissions (GS-REQ-011).
public interface IEventSubmissionService
{
    // Saves a new submission as Pending (11.5). Nothing of it is published.
    Task SubmitAsync(EventSubmission submission, CancellationToken cancellationToken = default);

    // The submission when it belongs to the user; null otherwise (the "Thank you" page, 11.5.1).
    Task<EventSubmission?> GetOwnAsync(int id, string userId, CancellationToken cancellationToken = default);

    // The user's submissions, newest first ("My events", 11.4).
    Task<List<EventSubmission>> GetForUserAsync(string userId, CancellationToken cancellationToken = default);
}
