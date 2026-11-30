using Events.Models.Entities;
using Events.Models.Enums;

namespace Events.Data.Repositories.Interfaces;

// Organizer "Add event" submissions (GS-REQ-011, 11.4, 11.6, 11.7).
public interface IEventSubmissionRepository
{
    // Saves a new submission.
    Task AddAsync(EventSubmission submission, CancellationToken cancellationToken = default);

    // Submission with its category, subcategory, venue and user. Read-only.
    Task<EventSubmission?> GetDetailsAsync(int id, CancellationToken cancellationToken = default);

    // Tracked submission, so the caller can change it and call SaveChangesAsync.
    Task<EventSubmission?> GetForUpdateAsync(int id, CancellationToken cancellationToken = default);

    // The user's submissions, newest first ("My events", 11.4.2). Read-only.
    Task<List<EventSubmission>> GetByUserAsync(string userId, CancellationToken cancellationToken = default);

    // One status for the admin list, oldest first (11.6.1), with venue and category. Read-only.
    Task<List<EventSubmission>> GetByStatusAsync(
        EventSubmissionStatus status, int skip, int take, CancellationToken cancellationToken = default);

    // Number of submissions per status; statuses without submissions are missing from the result.
    Task<Dictionary<EventSubmissionStatus, int>> CountByStatusAsync(CancellationToken cancellationToken = default);

    // Persists changes made to submissions loaded through GetForUpdateAsync.
    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    // Approval in one transaction (GS-REQ-011, 11.6.4): adds the events (with a new venue and tags when set on them),
    // then links the first one to the tracked submission and saves its changes. Nothing is saved when a step fails.
    Task SaveApprovalAsync(EventSubmission submission, IReadOnlyList<Event> events, CancellationToken cancellationToken = default);

    // Submissions other than the given one that are not rejected or spam and use the image (shared files, stored by
    // content, GS-REQ-009, 9.1.6).
    Task<int> CountOthersUsingImageAsync(string imageUrl, int excludedSubmissionId, CancellationToken cancellationToken = default);

    // Deletes rejected and spam submissions reviewed before the cutoff (11.7: after 90 days). Returns the number deleted.
    Task<int> DeleteRejectedReviewedBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default);
}
