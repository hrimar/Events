using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Events.Models.Entities;
using Events.Web.Infrastructure;
using Events.Web.Localization;
using Events.Web.Options;
using Events.Web.Resources;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Events.Web.Services.Email;

public sealed class EventSubmissionNotifier : IEventSubmissionNotifier
{
    // Keeps Cyrillic readable in the HTML source (same encoder as the contact form).
    private static readonly HtmlEncoder EmailHtmlEncoder = HtmlEncoder.Create(UnicodeRanges.All);

    private readonly IEmailSender _emailSender;
    private readonly IStringLocalizer<SharedResources> _localizer;
    private readonly ISiteUrlProvider _siteUrlProvider;
    private readonly string _adminEmail;
    private readonly ILogger<EventSubmissionNotifier> _logger;

    public EventSubmissionNotifier(
        IEmailSender emailSender,
        IStringLocalizer<SharedResources> localizer,
        ISiteUrlProvider siteUrlProvider,
        IOptions<EventSubmissionOptions> options,
        IOptions<SmtpOptions> smtpOptions,
        ILogger<EventSubmissionNotifier> logger)
    {
        _emailSender = emailSender;
        _localizer = localizer;
        _siteUrlProvider = siteUrlProvider;
        _adminEmail = string.IsNullOrWhiteSpace(options.Value.AdminEmail) ? smtpOptions.Value.From : options.Value.AdminEmail;
        _logger = logger;
    }

    public async Task SendReceivedAsync(EventSubmission submission, string organizerEmail)
    {
        await SendSafelyAsync(organizerEmail, BuildReceived(submission, organizerEmail), submission.Id);
        await SendSafelyAsync(_adminEmail, BuildAdminNotice(submission), submission.Id);
    }

    public async Task SendPublishedAsync(EventSubmission submission, string organizerEmail, int eventId)
    {
        using (new CultureScope(submission.Culture))
        {
            var eventUrl = _siteUrlProvider.BuildLanguageUrl(submission.Culture, $"/Events/Details/{eventId}");
            var body = Paragraph(_localizer["Email_Greeting"]) +
                Paragraph(_localizer["Email_SubmissionPublished_Text", submission.Name]) +
                $"<p><a href=\"{Encode(eventUrl)}\">{Encode(_localizer["Email_SubmissionPublished_Link"])}</a></p>";
            var content = new EmailMessageContent(_localizer["Email_SubmissionPublished_Subject", submission.Name], body);

            await SendSafelyAsync(organizerEmail, content, submission.Id);
        }
    }

    public async Task SendRejectedAsync(EventSubmission submission, string organizerEmail)
    {
        using (new CultureScope(submission.Culture))
        {
            var body = Paragraph(_localizer["Email_Greeting"]) + Paragraph(_localizer["Email_SubmissionRejected_Text", submission.Name]);
            if (!string.IsNullOrWhiteSpace(submission.RejectionReason))
            {
                body += Paragraph(_localizer["MyEvents_Reason", submission.RejectionReason]);
            }

            var content = new EmailMessageContent(_localizer["Email_SubmissionRejected_Subject", submission.Name], body);

            await SendSafelyAsync(organizerEmail, content, submission.Id);
        }
    }

    // Same text as the "Thank you" page and a summary of the sent data, in the language of the form (11.5.2).
    private EmailMessageContent BuildReceived(EventSubmission submission, string organizerEmail)
    {
        using var _ = new CultureScope(submission.Culture);

        var myEventsUrl = _siteUrlProvider.BuildLanguageUrl(submission.Culture, "/my-events");
        var body = new StringBuilder()
            .Append(Paragraph(_localizer["Email_Greeting"]))
            .Append(Paragraph(_localizer["AddEvent_ThanksText", submission.Name, organizerEmail]))
            .Append($"<p>{Encode(_localizer["Email_SubmissionReceived_MyEvents"])} ")
            .Append($"<a href=\"{Encode(myEventsUrl)}\">{Encode(_localizer["Email_SubmissionReceived_MyEventsLink"])}</a></p>")
            .Append($"<h3>{Encode(_localizer["Email_SubmissionReceived_Summary"])}</h3>")
            .Append(BuildSummary(submission))
            .ToString();

        return new EmailMessageContent(_localizer["Email_SubmissionReceived_Subject", submission.Name], body);
    }

    // "Ново предложено събитие: {title}, {date}" with a link to the admin page (11.5.4); in Bulgarian, as in the spec.
    private EmailMessageContent BuildAdminNotice(EventSubmission submission)
    {
        using var _ = new CultureScope("bg");

        var subject = _localizer["Email_SubmissionAdmin_Subject", submission.Name, FormatDates(submission)];
        var adminUrl = _siteUrlProvider.BuildAbsoluteUrl($"/Admin/SubmittedEvents/Details/{submission.Id}");
        var body = Paragraph(subject) + $"<p><a href=\"{Encode(adminUrl)}\">{Encode(_localizer["Email_SubmissionAdmin_Open"])}</a></p>";

        return new EmailMessageContent(subject, body);
    }

    private string BuildSummary(EventSubmission submission)
    {
        var isEnglish = submission.Culture == SiteCultures.English;
        var venue = submission.CanonicalVenue != null
            ? submission.CanonicalVenue.LocalizedName(isEnglish)
            : $"{submission.NewVenueName}, {submission.NewVenueAddress}";
        var time = submission.StartTime.HasValue ? submission.StartTime.Value.ToString(@"hh\:mm") : _localizer["AddEvent_TimeUnknown"].Value;

        var rows = new List<(string Label, string? Value)>
        {
            (_localizer["AddEvent_Name"], submission.Name),
            (_localizer["AddEvent_Category"], submission.Category?.CategoryType.Localize(_localizer)),
            (_localizer["AddEvent_StartDate"], FormatDates(submission)),
            (_localizer["AddEvent_StartTime"], time),
            (_localizer["AddEvent_Venue"], venue),
            (_localizer["AddEvent_TicketUrl"], submission.TicketUrl),
            (_localizer["AddEvent_IsFree"], submission.IsFree ? _localizer["Email_Yes"].Value : null),
            (_localizer["AddEvent_NameEn"], submission.NameEn),
            (_localizer["AddEvent_OrganizerName"], submission.OrganizerName),
            (_localizer["AddEvent_OrganizerPhone"], submission.OrganizerPhone),
            (_localizer["AddEvent_OrganizerWebsite"], submission.OrganizerWebsite)
        };

        var html = new StringBuilder("<p>");
        foreach (var (label, value) in rows.Where(r => !string.IsNullOrWhiteSpace(r.Value)))
        {
            html.Append($"<strong>{Encode(label)}:</strong> {Encode(value!)}<br />");
        }

        html.Append("</p>")
            .Append($"<p><strong>{Encode(_localizer["AddEvent_Description"])}:</strong><br />")
            .Append(Encode(submission.Description).Replace("\n", "<br />"))
            .Append("</p>");

        return html.ToString();
    }

    // "10.12.2026" or "10.12.2026 – 12.12.2026" in the format of the current language.
    private static string FormatDates(EventSubmission submission)
    {
        var format = CultureHelper.ShortDateFormat(CultureHelper.IsEnglish());
        var start = submission.StartDate.ToString(format);
        return submission.EndDate.HasValue ? $"{start} – {submission.EndDate.Value.ToString(format)}" : start;
    }

    private async Task SendSafelyAsync(string to, EmailMessageContent content, int submissionId)
    {
        try
        {
            await _emailSender.SendEmailAsync(to, content.Subject, content.HtmlBody);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "E-mail \"{Subject}\" about submission {SubmissionId} was not sent", content.Subject, submissionId);
        }
    }

    private static string Paragraph(string text) => $"<p>{Encode(text)}</p>";

    private static string Encode(string text) => EmailHtmlEncoder.Encode(text);
}
