using Events.Models.Entities;

namespace Events.Web.Services.Email;

// E-mails about organizer submissions (GS-REQ-011, 11.5). A failed e-mail is logged and never stops the action.
public interface IEventSubmissionNotifier
{
    // "We received the event" with a summary to the organizer (11.5.2) and "New submitted event" to the admin (11.5.4).
    // The submission must be loaded with its category and venue.
    Task SendReceivedAsync(EventSubmission submission, string organizerEmail);

    // "Your event is published" with a link to it, in the organizer's language (11.6.4).
    Task SendPublishedAsync(EventSubmission submission, string organizerEmail, int eventId);

    // "Your event was not published" with the reason when there is one (11.6.5).
    Task SendRejectedAsync(EventSubmission submission, string organizerEmail);
}
