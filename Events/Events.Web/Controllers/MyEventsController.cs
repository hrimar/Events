using Events.Models.Entities;
using Events.Services.Interfaces;
using Events.Web.Resources;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Events.Web.Controllers;

// "My events": the logged-in user's "Add event" submissions with their status (GS-REQ-011, 11.4). Read-only: a
// submission is not edited or deleted by the organizer at this stage. Also under "/en/my-events" (PathBase, GS-REQ-010).
[Route("my-events")]
[Authorize]
public class MyEventsController : Controller
{
    private readonly UserManager<User> _userManager;
    private readonly IEventSubmissionService _submissionService;
    private readonly IStringLocalizer<SharedResources> _localizer;

    public MyEventsController(
        UserManager<User> userManager,
        IEventSubmissionService submissionService,
        IStringLocalizer<SharedResources> localizer)
    {
        _userManager = userManager;
        _submissionService = submissionService;
        _localizer = localizer;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var userId = _userManager.GetUserId(User);
        if (userId == null)
        {
            return Challenge();
        }

        ViewData["Title"] = _localizer["MyEvents_Title"];
        ViewData["RobotsNoIndex"] = true;

        return View(await _submissionService.GetForUserAsync(userId));
    }
}
