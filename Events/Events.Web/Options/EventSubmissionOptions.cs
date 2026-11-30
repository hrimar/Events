namespace Events.Web.Options;

// Settings of the organizer "Add event" submissions (GS-REQ-011), section "EventSubmissions".
public class EventSubmissionOptions
{
    public const string SectionName = "EventSubmissions";

    // Receives the "New submitted event" e-mails (11.5.4). Set in Terraform (EventSubmissions__AdminEmail);
    // when empty, the site's sender address (Smtp:From) is used.
    public string? AdminEmail { get; set; }
}
