using Events.Models.Entities;
using Events.Models.Enums;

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

    // Admin list: one status, oldest first (11.6.1).
    Task<List<EventSubmission>> GetByStatusAsync(
        EventSubmissionStatus status, int skip, int take, CancellationToken cancellationToken = default);

    // Number of submissions per status (filter and the "pending" badge in the admin menu).
    Task<Dictionary<EventSubmissionStatus, int>> CountByStatusAsync(CancellationToken cancellationToken = default);

    // Admin detail with category, venue and user. Read-only.
    Task<EventSubmission?> GetDetailsAsync(int id, CancellationToken cancellationToken = default);

    // Tracked submission for the admin's changes; saved with SaveChangesAsync.
    Task<EventSubmission?> GetForUpdateAsync(int id, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    // Events on the same days with the same normalized title, or at the same venue (11.6.3, simplified with the user).
    Task<List<Event>> FindPossibleDuplicatesAsync(EventSubmission submission);

    // "Approve & publish" (11.6.4): one published event per day with Source = OrganizerForm, the chosen venue or a new one
    // from the typed name and address, and the chosen tags. Returns the id of the first event. Throws
    // InvalidOperationException when the submission is not pending or has no venue.
    Task<int> ApproveAsync(int id, string reviewerId, string reviewerName, IReadOnlyCollection<int> tagIds);

    // "Reject" with an optional reason, or "Spam" without one (11.6.5, 11.6.6). Throws InvalidOperationException when the
    // submission is not pending.
    Task RejectAsync(int id, string reviewerId, string reviewerName, string? reason, bool isSpam);

    // True when another event or a pending/approved submission uses the same stored image, so it must not be deleted.
    Task<bool> IsImageUsedElsewhereAsync(EventSubmission submission);

    // Deletes rejected and spam submissions reviewed more than 90 days ago (11.7). Returns the number deleted.
    Task<int> DeleteExpiredRejectedAsync();
}
