using Events.Data.Context;
using Events.Data.Repositories.Interfaces;
using Events.Models.Entities;
using Events.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace Events.Data.Repositories.Implementations;

public class EventSubmissionRepository : IEventSubmissionRepository
{
    private readonly EventsDbContext _context;

    public EventSubmissionRepository(EventsDbContext context)
    {
        _context = context;
    }

    public async Task AddAsync(EventSubmission submission, CancellationToken cancellationToken = default)
    {
        _context.EventSubmissions.Add(submission);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<EventSubmission?> GetDetailsAsync(int id, CancellationToken cancellationToken = default)
    {
        return await _context.EventSubmissions
            .AsNoTracking()
            .Include(s => s.Category)
            .Include(s => s.SubCategory)
            .Include(s => s.CanonicalVenue)
            .Include(s => s.User)
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
    }

    public async Task<EventSubmission?> GetForUpdateAsync(int id, CancellationToken cancellationToken = default)
    {
        return await _context.EventSubmissions
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
    }

    public async Task<List<EventSubmission>> GetByUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        return await _context.EventSubmissions
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.SubmittedAtUtc)
            .ThenByDescending(s => s.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<EventSubmission>> GetByStatusAsync(
        EventSubmissionStatus status, int skip, int take, CancellationToken cancellationToken = default)
    {
        return await _context.EventSubmissions
            .AsNoTracking()
            .Include(s => s.CanonicalVenue)
            .Include(s => s.Category)
            .Where(s => s.Status == status)
            .OrderBy(s => s.SubmittedAtUtc)
            .ThenBy(s => s.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public async Task<Dictionary<EventSubmissionStatus, int>> CountByStatusAsync(CancellationToken cancellationToken = default)
    {
        return await _context.EventSubmissions
            .AsNoTracking()
            .GroupBy(s => s.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count, cancellationToken);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveApprovalAsync(EventSubmission submission, IReadOnlyList<Event> events, CancellationToken cancellationToken = default)
    {
        // The SQL Server retry policy (EnableRetryOnFailure) allows an own transaction only inside its execution strategy.
        var strategy = _context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

            _context.Events.AddRange(events);
            await _context.SaveChangesAsync(cancellationToken);

            submission.PublishedEventId = events[0].Id;
            await _context.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        });
    }

    public async Task<int> CountOthersUsingImageAsync(string imageUrl, int excludedSubmissionId, CancellationToken cancellationToken = default)
    {
        return await _context.EventSubmissions
            .AsNoTracking()
            .CountAsync(s => s.Id != excludedSubmissionId && s.ImageUrl == imageUrl &&
                             (s.Status == EventSubmissionStatus.Pending || s.Status == EventSubmissionStatus.Approved), cancellationToken);
    }

    public async Task<int> DeleteRejectedReviewedBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
    {
        return await _context.EventSubmissions
            .Where(s => (s.Status == EventSubmissionStatus.Rejected || s.Status == EventSubmissionStatus.Spam) &&
                        s.ReviewedAtUtc < cutoffUtc)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
