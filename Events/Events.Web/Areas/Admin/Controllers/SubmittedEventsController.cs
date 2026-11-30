using Events.Data.Repositories.Interfaces;
using Events.Models.Entities;
using Events.Models.Enums;
using Events.Services.Interfaces;
using Events.Services.Media;
using Events.Web.Models.Admin;
using Events.Web.Resources;
using Events.Web.Services.Email;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Localization;

namespace Events.Web.Areas.Admin.Controllers;

// Review of organizer "Add event" submissions (GS-REQ-011, 11.6): list by status, detail with the editable fields,
// a possible-duplicate warning, and the actions approve & publish, reject and spam.
[Area("Admin")]
[Authorize(Policy = "RequireAdminRole")]
public class SubmittedEventsController : Controller
{
    private const int PageSize = 50;
    private const int MaxTags = 3;
    private const string CleanupCacheKey = "SubmittedEvents.ExpiredRejectedDeleted";

    private readonly IEventSubmissionService _submissionService;
    private readonly IEventSubmissionNotifier _notifier;
    private readonly IImageUploadService _imageUploadService;
    private readonly ICategoryRepository _categoryRepository;
    private readonly ISubCategoryService _subCategoryService;
    private readonly IVenueService _venueService;
    private readonly ITagService _tagService;
    private readonly UserManager<User> _userManager;
    private readonly IStringLocalizer<SharedResources> _localizer;
    private readonly IMemoryCache _cache;
    private readonly ILogger<SubmittedEventsController> _logger;

    public SubmittedEventsController(
        IEventSubmissionService submissionService,
        IEventSubmissionNotifier notifier,
        IImageUploadService imageUploadService,
        ICategoryRepository categoryRepository,
        ISubCategoryService subCategoryService,
        IVenueService venueService,
        ITagService tagService,
        UserManager<User> userManager,
        IStringLocalizer<SharedResources> localizer,
        IMemoryCache cache,
        ILogger<SubmittedEventsController> logger)
    {
        _submissionService = submissionService;
        _notifier = notifier;
        _imageUploadService = imageUploadService;
        _categoryRepository = categoryRepository;
        _subCategoryService = subCategoryService;
        _venueService = venueService;
        _tagService = tagService;
        _userManager = userManager;
        _localizer = localizer;
        _cache = cache;
        _logger = logger;
    }

    // GET: Admin/SubmittedEvents?status=Pending&page=1 - "Pending", oldest first, by default (11.6.1).
    public async Task<IActionResult> Index(EventSubmissionStatus status = EventSubmissionStatus.Pending, int page = 1)
    {
        await DeleteExpiredRejectedOncePerDayAsync();

        page = Math.Max(1, page);
        var submissions = await _submissionService.GetByStatusAsync(status, (page - 1) * PageSize, PageSize + 1);

        var model = new SubmittedEventsIndexViewModel
        {
            Status = status,
            Counts = await _submissionService.CountByStatusAsync(),
            Submissions = submissions.Take(PageSize).ToList(),
            Page = page,
            HasNextPage = submissions.Count > PageSize
        };

        return View(model);
    }

    // GET: Admin/SubmittedEvents/Details/5
    public async Task<IActionResult> Details(int id)
    {
        var submission = await _submissionService.GetDetailsAsync(id);
        if (submission == null)
        {
            return NotFound();
        }

        return View(await BuildDetailsAsync(submission.Id, SubmittedEventForm.From(submission)));
    }

    // POST: Admin/SubmittedEvents/Save/5 - saves the admin's changes of a pending submission.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int id, [Bind(Prefix = nameof(SubmittedEventDetailsViewModel.Form))] SubmittedEventForm form)
    {
        var errorResult = await SaveEditsAsync(id, form);
        if (errorResult != null)
        {
            return errorResult;
        }

        TempData["SuccessMessage"] = "Changes saved.";
        return RedirectToAction(nameof(Details), new { id });
    }

    // POST: Admin/SubmittedEvents/Approve/5 - saves the changes, then publishes one event per day (11.6.4).
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(
        int id,
        [Bind(Prefix = nameof(SubmittedEventDetailsViewModel.Form))] SubmittedEventForm form,
        List<int>? selectedTagIds)
    {
        var tagIds = selectedTagIds ?? new List<int>();
        if (tagIds.Count > MaxTags)
        {
            ModelState.AddModelError(string.Empty, $"Choose at most {MaxTags} tags.");
        }

        var errorResult = await SaveEditsAsync(id, form, tagIds);
        if (errorResult != null)
        {
            return errorResult;
        }

        int eventId;
        try
        {
            eventId = await _submissionService.ApproveAsync(id, _userManager.GetUserId(User)!, User.Identity?.Name ?? "admin", tagIds);
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
            return RedirectToAction(nameof(Details), new { id });
        }

        var submission = (await _submissionService.GetDetailsAsync(id))!;
        if (!string.IsNullOrEmpty(submission.User.Email))
        {
            await _notifier.SendPublishedAsync(submission, submission.User.Email, eventId);
        }

        _logger.LogInformation("Submission {SubmissionId} approved by {Admin}; first event {EventId}", id, User.Identity?.Name, eventId);
        TempData["SuccessMessage"] = "Published. The organizer got an e-mail.";
        return RedirectToAction(nameof(Details), new { id });
    }

    // POST: Admin/SubmittedEvents/Reject/5 - "Reject" with an optional reason, or "Spam" (11.6.5, 11.6.6).
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(int id, string? reasonKey, string? reasonText, bool isSpam)
    {
        var submission = await _submissionService.GetDetailsAsync(id);
        if (submission == null)
        {
            return NotFound();
        }

        var reason = isSpam ? null : BuildRejectionReason(submission.Culture, reasonKey, reasonText);

        try
        {
            await _submissionService.RejectAsync(id, _userManager.GetUserId(User)!, User.Identity?.Name ?? "admin", reason, isSpam);
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
            return RedirectToAction(nameof(Details), new { id });
        }

        await DeleteImageIfUnusedAsync(submission);

        // No e-mail for spam (11.6.6).
        if (!isSpam && !string.IsNullOrEmpty(submission.User.Email))
        {
            submission.RejectionReason = reason;
            await _notifier.SendRejectedAsync(submission, submission.User.Email);
        }

        _logger.LogInformation("Submission {SubmissionId} {Action} by {Admin}", id, isSpam ? "marked as spam" : "rejected", User.Identity?.Name);
        TempData["SuccessMessage"] = isSpam ? "Marked as spam." : "Rejected. The organizer got an e-mail.";
        return RedirectToAction(nameof(Index));
    }

    // Validates and saves the admin's edits; returns the page with the errors, or null when everything was saved.
    private async Task<IActionResult?> SaveEditsAsync(int id, SubmittedEventForm form, List<int>? selectedTagIds = null)
    {
        var submission = await _submissionService.GetForUpdateAsync(id);
        if (submission == null)
        {
            return NotFound();
        }

        if (submission.Status != EventSubmissionStatus.Pending)
        {
            TempData["ErrorMessage"] = "Only a pending submission can be changed.";
            return RedirectToAction(nameof(Details), new { id });
        }

        foreach (var (field, message) in form.CheckCrossFieldRules())
        {
            ModelState.AddModelError($"{nameof(SubmittedEventDetailsViewModel.Form)}.{field}", message);
        }

        if (!ModelState.IsValid)
        {
            var model = await BuildDetailsAsync(id, form);
            model.SelectedTagIds = selectedTagIds ?? new List<int>();
            return View(nameof(Details), model);
        }

        form.ApplyTo(submission);
        if (form.SubCategoryId.HasValue && (await _subCategoryService.GetByIdAsync(form.SubCategoryId.Value))?.CategoryId != form.CategoryId)
        {
            submission.SubCategoryId = null;
        }

        await _submissionService.SaveChangesAsync();
        return null;
    }

    // A ready-made reason and/or free text, in the organizer's language (11.6.5).
    private string? BuildRejectionReason(string culture, string? reasonKey, string? reasonText)
    {
        string? preset = null;
        if (!string.IsNullOrEmpty(reasonKey) && SubmittedEventDetailsViewModel.RejectionReasons.ContainsKey(reasonKey))
        {
            using (new CultureScope(culture))
            {
                preset = _localizer[reasonKey];
            }
        }

        var text = string.IsNullOrWhiteSpace(reasonText) ? null : reasonText.Trim();
        return preset != null && text != null ? $"{preset} {text}" : preset ?? text;
    }

    // The stored image is deleted when no event and no other pending or approved submission uses it.
    private async Task DeleteImageIfUnusedAsync(EventSubmission submission)
    {
        // Only our own "/media/..." copies (GS-REQ-009); the form never stores anything else.
        if (MediaImagePaths.TryGetImageId(submission.ImageUrl) == null || await _submissionService.IsImageUsedElsewhereAsync(submission))
        {
            return;
        }

        await _imageUploadService.DeleteEventImagesAsync(0, submission.ImageUrl, submission.ThumbnailUrl);
    }

    // Rejected and spam submissions older than 90 days are deleted when the list is opened, at most once a day (11.7).
    private async Task DeleteExpiredRejectedOncePerDayAsync()
    {
        if (_cache.TryGetValue(CleanupCacheKey, out _))
        {
            return;
        }

        var deleted = await _submissionService.DeleteExpiredRejectedAsync();
        _cache.Set(CleanupCacheKey, true, TimeSpan.FromDays(1));

        if (deleted > 0)
        {
            _logger.LogInformation("Deleted {Count} rejected or spam submissions older than 90 days", deleted);
        }
    }

    private async Task<SubmittedEventDetailsViewModel> BuildDetailsAsync(int id, SubmittedEventForm form)
    {
        var submission = (await _submissionService.GetDetailsAsync(id))!;

        return new SubmittedEventDetailsViewModel
        {
            Form = form,
            Submission = submission,
            PossibleDuplicates = await _submissionService.FindPossibleDuplicatesAsync(submission),
            Categories = (await _categoryRepository.GetAllAsync())
                .Where(c => c.CategoryType != EventCategory.Undefined)
                .Select(c => new CategoryOption { Id = c.Id, Name = c.Name })
                .OrderBy(c => c.Name)
                .ToList(),
            SubCategories = (await _subCategoryService.GetAllAsync())
                .Select(s => new SubCategoryOption { Id = s.Id, Name = s.Name, CategoryId = s.CategoryId })
                .OrderBy(s => s.Name)
                .ToList(),
            Venues = (await _venueService.GetAllAsync())
                .Select(v => new VenueOption(v.Id, v.Name))
                .OrderBy(v => v.Name)
                .ToList(),
            Tags = (await _tagService.GetAllTagsAsync())
                .Select(t => new TagOption { Id = t.Id, Name = t.Name })
                .OrderBy(t => t.Name)
                .ToList()
        };
    }
}
