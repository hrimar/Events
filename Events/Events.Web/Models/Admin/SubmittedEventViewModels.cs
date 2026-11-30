using System.ComponentModel.DataAnnotations;
using Events.Models.Entities;
using Events.Models.Enums;

namespace Events.Web.Models.Admin;

// Admin "Submitted Events" list (GS-REQ-011, 11.6.1).
public class SubmittedEventsIndexViewModel
{
    public EventSubmissionStatus Status { get; set; }

    public Dictionary<EventSubmissionStatus, int> Counts { get; set; } = new();

    public List<EventSubmission> Submissions { get; set; } = new();

    public int Page { get; set; }

    public bool HasNextPage { get; set; }
}

// Admin detail of one submission (GS-REQ-011, 11.6.2, 11.6.3): the editable fields, the read-only facts and the
// possible duplicates.
public class SubmittedEventDetailsViewModel
{
    public SubmittedEventForm Form { get; set; } = new();

    public EventSubmission Submission { get; set; } = null!;

    public List<Event> PossibleDuplicates { get; set; } = new();

    public List<CategoryOption> Categories { get; set; } = new();

    public List<SubCategoryOption> SubCategories { get; set; } = new();

    public List<VenueOption> Venues { get; set; } = new();

    // Tags for the published events (up to 3, as in Create Event).
    public List<TagOption> Tags { get; set; } = new();

    public List<int> SelectedTagIds { get; set; } = new();

    public bool IsEditable => Submission.Status == EventSubmissionStatus.Pending;

    // Ready-made rejection reasons (11.6.5): resource key -> label in the admin. The organizer gets the text in the
    // language of the form.
    public static readonly IReadOnlyDictionary<string, string> RejectionReasons = new Dictionary<string, string>
    {
        ["RejectReason_NotInSofia"] = "Not in Sofia",
        ["RejectReason_MissingInfo"] = "Missing information",
        ["RejectReason_Duplicate"] = "Duplicates an existing event",
        ["RejectReason_Rules"] = "Does not follow the rules"
    };
}

public sealed record VenueOption(int Id, string Name);

// Fields the admin may change before approving (11.6.2). Same limits as the event columns.
public class SubmittedEventForm
{
    public const int MaxPeriodDays = 7;

    [Required]
    [StringLength(150, MinimumLength = 3)]
    public string Name { get; set; } = string.Empty;

    [Required]
    public int? CategoryId { get; set; }

    public int? SubCategoryId { get; set; }

    [Required]
    [DataType(DataType.Date)]
    public DateTime? StartDate { get; set; }

    [DataType(DataType.Date)]
    public DateTime? EndDate { get; set; }

    [DataType(DataType.Time)]
    public TimeSpan? StartTime { get; set; }

    // Existing venue; when empty, the new venue name and address are used on approval.
    public int? CanonicalVenueId { get; set; }

    [StringLength(200)]
    public string? NewVenueName { get; set; }

    [StringLength(300)]
    public string? NewVenueAddress { get; set; }

    [Required]
    [StringLength(3000)]
    public string Description { get; set; } = string.Empty;

    [StringLength(500)]
    [RegularExpression(@"^https?://\S+$", ErrorMessage = "Enter a full address starting with https://")]
    public string? TicketUrl { get; set; }

    public bool IsFree { get; set; }

    [Required]
    [StringLength(100)]
    public string OrganizerName { get; set; } = string.Empty;

    [StringLength(30)]
    public string? OrganizerPhone { get; set; }

    [StringLength(500)]
    public string? OrganizerWebsite { get; set; }

    public static SubmittedEventForm From(EventSubmission submission) => new()
    {
        Name = submission.Name,
        CategoryId = submission.CategoryId,
        SubCategoryId = submission.SubCategoryId,
        StartDate = submission.StartDate,
        EndDate = submission.EndDate,
        StartTime = submission.StartTime,
        CanonicalVenueId = submission.CanonicalVenueId,
        NewVenueName = submission.NewVenueName,
        NewVenueAddress = submission.NewVenueAddress,
        Description = submission.Description,
        TicketUrl = submission.TicketUrl,
        IsFree = submission.IsFree,
        OrganizerName = submission.OrganizerName,
        OrganizerPhone = submission.OrganizerPhone,
        OrganizerWebsite = submission.OrganizerWebsite
    };

    // Problems that need more than one field; empty when the form can be saved.
    public IEnumerable<(string Field, string Message)> CheckCrossFieldRules()
    {
        if (StartDate.HasValue && EndDate.HasValue)
        {
            if (EndDate.Value.Date < StartDate.Value.Date)
                yield return (nameof(EndDate), "The end date is before the start date.");
            else if ((EndDate.Value.Date - StartDate.Value.Date).TotalDays >= MaxPeriodDays)
                yield return (nameof(EndDate), $"The period can be at most {MaxPeriodDays} days (one event is created per day).");
        }

        if (!CanonicalVenueId.HasValue && (string.IsNullOrWhiteSpace(NewVenueName) || string.IsNullOrWhiteSpace(NewVenueAddress)))
            yield return (nameof(CanonicalVenueId), "Choose a venue, or enter the name and address of a new one.");
    }

    // Copies the edited values to the tracked submission.
    public void ApplyTo(EventSubmission submission)
    {
        submission.Name = Name.Trim();
        submission.CategoryId = CategoryId!.Value;
        submission.SubCategoryId = SubCategoryId;
        submission.StartDate = StartDate!.Value.Date;
        submission.EndDate = EndDate.HasValue && EndDate.Value.Date > StartDate.Value.Date ? EndDate.Value.Date : null;
        submission.StartTime = StartTime;
        submission.CanonicalVenueId = CanonicalVenueId;
        submission.NewVenueName = TrimToNull(NewVenueName);
        submission.NewVenueAddress = TrimToNull(NewVenueAddress);
        submission.Description = Description.Trim().Replace("\r\n", "\n");
        submission.TicketUrl = TrimToNull(TicketUrl);
        submission.IsFree = IsFree;
        submission.OrganizerName = OrganizerName.Trim();
        submission.OrganizerPhone = TrimToNull(OrganizerPhone);
        submission.OrganizerWebsite = TrimToNull(OrganizerWebsite);
    }

    private static string? TrimToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
