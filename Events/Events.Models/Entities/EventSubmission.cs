using System.ComponentModel.DataAnnotations;
using Events.Models.Enums;

namespace Events.Models.Entities;

// An event proposed by an organizer through the "Add event" form (GS-REQ-011, 11.2, 11.7). Kept apart from Events,
// so nothing of it reaches the public site, search, sitemap, API or JSON-LD before an admin approves it.
public class EventSubmission
{
    public int Id { get; set; }

    // The organizer's account; status e-mails go to its address (11.2, "Имейл").
    [Required]
    [MaxLength(450)]
    public string UserId { get; set; } = string.Empty;
    public User User { get; set; } = null!;

    // Language of the form ("bg" or "en"); the e-mails to the organizer use it.
    [Required]
    [MaxLength(5)]
    public string Culture { get; set; } = "bg";

    public EventSubmissionStatus Status { get; set; } = EventSubmissionStatus.Pending;

    public DateTime SubmittedAtUtc { get; set; }

    // Address the form was sent from (11.7).
    [MaxLength(45)]
    public string? IpAddress { get; set; }

    // Event data (11.2).
    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    // Optional English title; only a hint for the admin, never saved as Event.NameEn (user decision, 28.11.2026).
    [MaxLength(150)]
    public string? NameEn { get; set; }

    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;

    public int? SubCategoryId { get; set; }
    public SubCategory? SubCategory { get; set; }

    // First day (Sofia date, no time part).
    public DateTime StartDate { get; set; }

    // Last day of a period (at most 7 days); null for a one-day event. On approval every day becomes one event.
    public DateTime? EndDate { get; set; }

    // Null when the organizer ticked "the time is not known yet".
    public TimeSpan? StartTime { get; set; }

    // Chosen from the venue list; null when the organizer typed the venue.
    public int? CanonicalVenueId { get; set; }
    public CanonicalVenue? CanonicalVenue { get; set; }

    // Venue name and address in one text, filled only when the venue is not in the list. Without a chosen venue it
    // becomes the event location, which the admin maps to a venue later (Venues - Unmapped).
    [MaxLength(300)]
    public string? VenueText { get; set; }

    // Plain text with line breaks, no HTML; encoded when the event is created.
    [Required]
    [MaxLength(3000)]
    public string Description { get; set; } = string.Empty;

    // Our copies in /media (GS-REQ-009, 9.1, 9.4): 1200px and 480px WebP.
    [Required]
    [MaxLength(500)]
    public string ImageUrl { get; set; } = string.Empty;

    [Required]
    [MaxLength(500)]
    public string ThumbnailUrl { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? TicketUrl { get; set; }

    public bool IsFree { get; set; }

    // Organizer data, never published (11.2, 11.7).
    [Required]
    [MaxLength(100)]
    public string OrganizerName { get; set; } = string.Empty;

    [MaxLength(30)]
    public string? OrganizerPhone { get; set; }

    [MaxLength(500)]
    public string? OrganizerWebsite { get; set; }

    // When the organizer ticked the consent box.
    public DateTime ConsentAtUtc { get; set; }

    // Reason shown to the organizer for a rejected submission.
    [MaxLength(500)]
    public string? RejectionReason { get; set; }

    // Who approved, rejected or marked the submission as spam, and when (11.6.7). These actions are final, so the last
    // one is the whole history. The admin is kept by id and name without a foreign key, so the record stays when the
    // admin account is deleted. The 90-day deletion of rejected and spam submissions counts from ReviewedAtUtc (11.7).
    [MaxLength(450)]
    public string? ReviewedByUserId { get; set; }

    [MaxLength(256)]
    public string? ReviewedBy { get; set; }

    public DateTime? ReviewedAtUtc { get; set; }

    // First event created on approval (one per day of a period, no EndDate on Event); "My events" links to it (11.4.2).
    public int? PublishedEventId { get; set; }
}
