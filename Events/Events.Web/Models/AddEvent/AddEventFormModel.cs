using System.ComponentModel.DataAnnotations;

namespace Events.Web.Models.AddEvent;

// Fields of the organizer "Add event" form and their rules (GS-REQ-011, 11.2). The attribute messages are resource
// keys, translated by the data annotation localizer (SharedResources); the same rules run in the browser.
public class AddEventFormModel
{
    public const int MaxPeriodDays = 7;
    public const int MaxMonthsAhead = 12;

    // Value of "Other venue" in the venue list (venue ids start from 1).
    public const int OtherVenueId = 0;

    private const string HttpsPattern = @"^https://\S+$";

    [Required(ErrorMessage = "AddEvent_Val_Required")]
    [StringLength(150, MinimumLength = 5, ErrorMessage = "AddEvent_Val_NameLength")]
    public string Name { get; set; } = string.Empty;

    [StringLength(150, ErrorMessage = "AddEvent_Val_NameEnLength")]
    public string? NameEn { get; set; }

    [Required(ErrorMessage = "AddEvent_Val_Required")]
    public int? CategoryId { get; set; }

    public int? SubCategoryId { get; set; }

    [Required(ErrorMessage = "AddEvent_Val_Required")]
    [DataType(DataType.Date)]
    public DateTime? StartDate { get; set; }

    [DataType(DataType.Time)]
    public TimeSpan? StartTime { get; set; }

    // "The time is not known yet": StartTime is ignored.
    public bool TimeUnknown { get; set; }

    [DataType(DataType.Date)]
    public DateTime? EndDate { get; set; }

    // Venue picked from the list, or OtherVenueId when the organizer types the venue name and address.
    [Required(ErrorMessage = "AddEvent_Val_VenueRequired")]
    public int? VenueId { get; set; }

    // Venue name and address in one text (like the event location), used only with "Other venue".
    [StringLength(300, ErrorMessage = "AddEvent_Val_VenueLength")]
    public string? VenueText { get; set; }

    public bool IsOtherVenue => VenueId == OtherVenueId;

    [Required(ErrorMessage = "AddEvent_Val_Required")]
    [StringLength(3000, MinimumLength = 50, ErrorMessage = "AddEvent_Val_DescriptionLength")]
    public string Description { get; set; } = string.Empty;

    // The chosen file; checked and stored by the controller.
    public IFormFile? Image { get; set; }

    // Our copy of an image stored on an earlier attempt, so it is not lost when another field has an error.
    public string? StoredImageUrl { get; set; }

    [StringLength(500, ErrorMessage = "AddEvent_Val_UrlLength")]
    [RegularExpression(HttpsPattern, ErrorMessage = "AddEvent_Val_Https")]
    public string? TicketUrl { get; set; }

    public bool IsFree { get; set; }

    [Required(ErrorMessage = "AddEvent_Val_Required")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "AddEvent_Val_OrganizerLength")]
    public string OrganizerName { get; set; } = string.Empty;

    [StringLength(30, ErrorMessage = "AddEvent_Val_PhoneLength")]
    public string? OrganizerPhone { get; set; }

    [StringLength(500, ErrorMessage = "AddEvent_Val_UrlLength")]
    [RegularExpression(HttpsPattern, ErrorMessage = "AddEvent_Val_Https")]
    public string? OrganizerWebsite { get; set; }

    public bool Consent { get; set; }

    // Rules that involve several fields or today's date. They are checked by the controller on every POST, also when
    // a field above has an error (MVC skips IValidatableObject in that case), so all errors are shown at once.
    public List<AddEventRuleError> CheckCrossFieldRules(DateTime today)
    {
        var errors = new List<AddEventRuleError>();

        if (StartDate.HasValue)
        {
            var start = StartDate.Value.Date;

            if (start < today)
                errors.Add(new(nameof(StartDate), "AddEvent_Val_StartInPast"));
            else if (start > today.AddMonths(MaxMonthsAhead))
                errors.Add(new(nameof(StartDate), "AddEvent_Val_StartTooFar"));

            if (EndDate.HasValue && EndDate.Value.Date < start)
                errors.Add(new(nameof(EndDate), "AddEvent_Val_EndBeforeStart"));
            else if (EndDate.HasValue && (EndDate.Value.Date - start).TotalDays >= MaxPeriodDays)
                errors.Add(new(nameof(EndDate), "AddEvent_Val_PeriodTooLong", MaxPeriodDays));
        }

        if (IsOtherVenue && string.IsNullOrWhiteSpace(VenueText))
            errors.Add(new(nameof(VenueText), "AddEvent_Val_Required"));

        if (!Consent)
            errors.Add(new(nameof(Consent), "AddEvent_Val_Consent"));

        return errors;
    }

    // Last day of the event: EndDate when it is a real period, otherwise null (a one-day event).
    public DateTime? GetEndDateOrNull() =>
        EndDate.HasValue && StartDate.HasValue && EndDate.Value.Date > StartDate.Value.Date ? EndDate.Value.Date : null;
}

// A broken cross-field rule: the field, the resource key of the message and an optional format argument.
public sealed record AddEventRuleError(string Field, string MessageKey, object? Argument = null);
