using Events.Data.Repositories.Interfaces;
using Events.Models.Enums;
using Events.Services.Interfaces;
using Events.Web.Models.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Events.Web.Areas.Admin.Controllers;

// Review of organizer "Add event" submissions (GS-REQ-011, 11.6): list by status, detail with the editable fields and
// a possible-duplicate warning. Approve, reject and spam are in 11h.
[Area("Admin")]
[Authorize(Policy = "RequireAdminRole")]
public class SubmittedEventsController : Controller
{
    private const int PageSize = 50;

    private readonly IEventSubmissionService _submissionService;
    private readonly ICategoryRepository _categoryRepository;
    private readonly ISubCategoryService _subCategoryService;
    private readonly IVenueService _venueService;

    public SubmittedEventsController(
        IEventSubmissionService submissionService,
        ICategoryRepository categoryRepository,
        ISubCategoryService subCategoryService,
        IVenueService venueService)
    {
        _submissionService = submissionService;
        _categoryRepository = categoryRepository;
        _subCategoryService = subCategoryService;
        _venueService = venueService;
    }

    // GET: Admin/SubmittedEvents?status=Pending&page=1 - "Pending", oldest first, by default (11.6.1).
    public async Task<IActionResult> Index(EventSubmissionStatus status = EventSubmissionStatus.Pending, int page = 1)
    {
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
            return View(nameof(Details), await BuildDetailsAsync(id, form));
        }

        form.ApplyTo(submission);
        if (form.SubCategoryId.HasValue && (await _subCategoryService.GetByIdAsync(form.SubCategoryId.Value))?.CategoryId != form.CategoryId)
        {
            submission.SubCategoryId = null;
        }

        await _submissionService.SaveChangesAsync();

        TempData["SuccessMessage"] = "Changes saved.";
        return RedirectToAction(nameof(Details), new { id });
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
                .ToList()
        };
    }
}
