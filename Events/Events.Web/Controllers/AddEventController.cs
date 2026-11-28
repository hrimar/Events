using Events.Data.Repositories.Interfaces;
using Events.Models.Entities;
using Events.Models.Enums;
using Events.Services.Interfaces;
using Events.Services.Media;
using Events.Services.Time;
using Events.Web.Localization;
using Events.Web.Models.AddEvent;
using Events.Web.Resources;
using Events.Web.Services.Email;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;

namespace Events.Web.Controllers;

// Organizer "Add event" form (GS-REQ-011, 11.1-11.3). The submission is stored apart from the events and is published
// only after an admin approves it. Under "/en/add-event" the English texts are used (PathBase, GS-REQ-010).
[Route("add-event")]
public class AddEventController : Controller
{
    private const long MaxImageBytes = 10 * 1024 * 1024;
    private const int MinImageWidth = 800;
    private const int MinImageHeight = 450;

    private readonly UserManager<User> _userManager;
    private readonly IEventSubmissionService _submissionService;
    private readonly IImageUploadService _imageUploadService;
    private readonly ICategoryRepository _categoryRepository;
    private readonly ISubCategoryService _subCategoryService;
    private readonly IVenueService _venueService;
    private readonly IAccountConfirmationEmailSender _confirmationEmailSender;
    private readonly IEventSubmissionNotifier _notifier;
    private readonly IStringLocalizer<SharedResources> _localizer;
    private readonly ISofiaClock _clock;
    private readonly ILogger<AddEventController> _logger;

    public AddEventController(
        UserManager<User> userManager,
        IEventSubmissionService submissionService,
        IImageUploadService imageUploadService,
        ICategoryRepository categoryRepository,
        ISubCategoryService subCategoryService,
        IVenueService venueService,
        IAccountConfirmationEmailSender confirmationEmailSender,
        IEventSubmissionNotifier notifier,
        IStringLocalizer<SharedResources> localizer,
        ISofiaClock clock,
        ILogger<AddEventController> logger)
    {
        _userManager = userManager;
        _submissionService = submissionService;
        _imageUploadService = imageUploadService;
        _categoryRepository = categoryRepository;
        _subCategoryService = subCategoryService;
        _venueService = venueService;
        _confirmationEmailSender = confirmationEmailSender;
        _notifier = notifier;
        _localizer = localizer;
        _clock = clock;
        _logger = logger;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var (state, _) = await GetStateAsync();
        return await PageAsync(state, new AddEventFormModel());
    }

    [HttpPost("")]
    [Authorize]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("contact")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 12 * 1024 * 1024)]
    public async Task<IActionResult> Index([Bind(Prefix = nameof(AddEventPageViewModel.Form))] AddEventFormModel form)
    {
        var (state, user) = await GetStateAsync();
        if (state != AddEventPageState.Form || user == null)
        {
            return RedirectToAction(nameof(Index));
        }

        // The image first, so a valid file is kept even when another field has an error (criterion 3).
        await ResolveImageAsync(form);
        var venues = (await _venueService.GetAllAsync()).ToList();
        var venueId = ResolveVenue(form, venues);
        var subCategoryId = await ResolveSubCategoryAsync(form);

        foreach (var error in form.CheckCrossFieldRules(_clock.Today))
        {
            var message = error.Argument == null ? _localizer[error.MessageKey] : _localizer[error.MessageKey, error.Argument];
            ModelState.AddModelError(FormKey(error.Field), message);
        }

        if (!ModelState.IsValid)
        {
            return await PageAsync(AddEventPageState.Form, form);
        }

        var imageId = MediaImagePaths.TryGetImageId(form.StoredImageUrl)!;
        var submission = new EventSubmission
        {
            UserId = user.Id,
            Culture = CultureHelper.IsEnglish() ? "en" : "bg",
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
            Name = form.Name.Trim(),
            NameEn = TrimToNull(form.NameEn),
            CategoryId = form.CategoryId!.Value,
            SubCategoryId = subCategoryId,
            StartDate = form.StartDate!.Value.Date,
            EndDate = form.GetEndDateOrNull(),
            StartTime = form.TimeUnknown ? null : form.StartTime,
            CanonicalVenueId = venueId,
            NewVenueName = form.VenueNotListed ? TrimToNull(form.NewVenueName) : null,
            NewVenueAddress = form.VenueNotListed ? TrimToNull(form.NewVenueAddress) : null,
            // Plain text; line breaks are kept and the text is HTML-encoded when the event is created (11.2).
            Description = form.Description.Trim().Replace("\r\n", "\n"),
            ImageUrl = MediaImagePaths.ToUrl(MediaImagePaths.LargeBlobName(imageId)),
            ThumbnailUrl = MediaImagePaths.ToUrl(MediaImagePaths.ThumbnailBlobName(imageId)),
            TicketUrl = TrimToNull(form.TicketUrl),
            IsFree = form.IsFree,
            OrganizerName = form.OrganizerName.Trim(),
            OrganizerPhone = TrimToNull(form.OrganizerPhone),
            OrganizerWebsite = TrimToNull(form.OrganizerWebsite)
        };

        await _submissionService.SubmitAsync(submission);
        _logger.LogInformation("Event submission {SubmissionId} received from user {UserId}", submission.Id, user.Id);

        // E-mails to the organizer and the admin (GS-REQ-011, 11.5.2, 11.5.4); a failure is only logged.
        var saved = await _submissionService.GetOwnAsync(submission.Id, user.Id);
        if (saved != null && !string.IsNullOrEmpty(user.Email))
        {
            await _notifier.SendReceivedAsync(saved, user.Email);
        }

        return RedirectToAction(nameof(Thanks), new { id = submission.Id });
    }

    // "Thank you" page after sending (GS-REQ-011, 11.5.1); only for the author of the submission.
    [HttpGet("thanks/{id:int}")]
    [Authorize]
    public async Task<IActionResult> Thanks(int id)
    {
        var user = await _userManager.GetUserAsync(User);
        var submission = user == null ? null : await _submissionService.GetOwnAsync(id, user.Id);
        if (submission == null)
        {
            return NotFound();
        }

        ViewData["Title"] = _localizer["AddEvent_ThanksTitle"];
        ViewData["RobotsNoIndex"] = true;
        ViewData["Email"] = user!.Email;

        return View(submission);
    }

    // "Send the confirmation e-mail again" for a logged-in user without a confirmed e-mail (GS-REQ-011, 11.1).
    [HttpPost("resend-confirmation")]
    [Authorize]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("contact")]
    public async Task<IActionResult> ResendConfirmation()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user != null && !await _userManager.IsEmailConfirmedAsync(user))
        {
            await _confirmationEmailSender.SendAsync(HttpContext, user, Url.Action(nameof(Index)));
            TempData["SuccessMessage"] = _localizer["AddEvent_ConfirmationSent"].Value;
        }

        return RedirectToAction(nameof(Index));
    }

    private async Task<(AddEventPageState State, User? User)> GetStateAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null)
            return (AddEventPageState.Guest, null);
        if (await _userManager.IsLockedOutAsync(user))
            return (AddEventPageState.Locked, user);
        if (!await _userManager.IsEmailConfirmedAsync(user))
            return (AddEventPageState.EmailNotConfirmed, user);

        return (AddEventPageState.Form, user);
    }

    private async Task<IActionResult> PageAsync(AddEventPageState state, AddEventFormModel form)
    {
        ViewData["Title"] = _localizer["AddEvent_Title"];
        ViewData["RobotsNoIndex"] = true;

        var model = new AddEventPageViewModel { State = state, Form = form };
        if (state == AddEventPageState.Form)
        {
            await FillOptionsAsync(model);
        }

        return View("Index", model);
    }

    private async Task FillOptionsAsync(AddEventPageViewModel model)
    {
        var isEnglish = CultureHelper.IsEnglish();

        model.Categories = (await _categoryRepository.GetAllAsync())
            .Where(c => c.CategoryType != EventCategory.Undefined)
            .Select(c => new SelectListItem(c.CategoryType.Localize(_localizer), c.Id.ToString()))
            .OrderBy(c => c.Text)
            .ToList();

        model.SubCategories = (await _subCategoryService.GetAllAsync())
            .Select(s => new AddEventSubCategoryOption(s.Id, s.CategoryId,
                CategoryLocalizationExtensions.LocalizeSubCategoryName(s.Name, _localizer)))
            .OrderBy(s => s.Name)
            .ToList();

        model.VenueNames = (await _venueService.GetAllAsync())
            .Select(v => v.LocalizedName(isEnglish))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .ToList();
    }

    // Checks and stores a newly chosen file (JPEG, PNG or WebP, up to 10 MB, at least 800x450) with the image storage
    // of GS-REQ-009 (9.1, 9.4); otherwise keeps the image stored on an earlier attempt.
    private async Task ResolveImageAsync(AddEventFormModel form)
    {
        var field = FormKey(nameof(AddEventFormModel.Image));

        // The hidden field must show the value set here, not the posted one.
        ModelState.Remove(FormKey(nameof(AddEventFormModel.StoredImageUrl)));

        if (form.Image is { Length: > 0 })
        {
            form.StoredImageUrl = null;

            if (form.Image.Length > MaxImageBytes)
            {
                ModelState.AddModelError(field, _localizer["AddEvent_Val_ImageTooLarge"]);
                return;
            }

            byte[] content;
            using (var stream = new MemoryStream())
            {
                await form.Image.CopyToAsync(stream);
                content = stream.ToArray();
            }

            var format = ImageFormatSniffer.Detect(content);
            if (format is not (DetectedImageFormat.Jpeg or DetectedImageFormat.Png or DetectedImageFormat.WebP))
            {
                ModelState.AddModelError(field, _localizer["AddEvent_Val_ImageType"]);
                return;
            }

            var size = ImageVariantGenerator.TryGetSize(content);
            if (size == null)
            {
                ModelState.AddModelError(field, _localizer["AddEvent_Val_ImageType"]);
                return;
            }

            if (size.Value.Width < MinImageWidth || size.Value.Height < MinImageHeight)
            {
                ModelState.AddModelError(field, _localizer["AddEvent_Val_ImageTooSmall"]);
                return;
            }

            var stored = await _imageUploadService.StoreEventImageAsync(content, requireMinimumSize: false);
            if (!stored.IsSuccess)
            {
                _logger.LogWarning("Submission image not stored: {Reason} {Detail}", stored.FailureReason, stored.Detail);
                ModelState.AddModelError(field, _localizer["AddEvent_Val_ImageFailed"]);
                return;
            }

            form.StoredImageUrl = stored.LargeUrl;
        }
        else if (MediaImagePaths.TryGetImageId(form.StoredImageUrl) == null)
        {
            form.StoredImageUrl = null;
            ModelState.AddModelError(field, _localizer["AddEvent_Val_ImageRequired"]);
        }
    }

    // Id of the venue picked from the list; an error when the name is not in the list and "not in the list" is not ticked.
    private int? ResolveVenue(AddEventFormModel form, List<CanonicalVenue> venues)
    {
        if (form.VenueNotListed || string.IsNullOrWhiteSpace(form.VenueName))
        {
            return null;
        }

        var name = form.VenueName.Trim();
        var venue = venues.FirstOrDefault(v =>
            string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(v.NameEn, name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(v.LocalizedName(isEnglish: true), name, StringComparison.OrdinalIgnoreCase));

        if (venue == null)
        {
            ModelState.AddModelError(FormKey(nameof(AddEventFormModel.VenueName)), _localizer["AddEvent_Val_VenueNotFound"]);
        }

        return venue?.Id;
    }

    // The subcategory only when it belongs to the chosen category.
    private async Task<int?> ResolveSubCategoryAsync(AddEventFormModel form)
    {
        if (form.SubCategoryId == null || form.CategoryId == null)
        {
            return null;
        }

        var subCategory = await _subCategoryService.GetByIdAsync(form.SubCategoryId.Value);
        return subCategory?.CategoryId == form.CategoryId ? subCategory.Id : null;
    }

    private static string? TrimToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ModelState key of a form field; the fields are posted as "Form.*" (AddEventPageViewModel.Form).
    private static string FormKey(string fieldName) => $"{nameof(AddEventPageViewModel.Form)}.{fieldName}";
}
