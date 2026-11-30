using Microsoft.AspNetCore.Mvc.Rendering;

namespace Events.Web.Models.AddEvent;

// What the "Add event" page shows to the current visitor (GS-REQ-011, 11.1).
public enum AddEventPageState
{
    // Not logged in: explanation + "Log in" and "Register".
    Guest,

    // Logged in, e-mail not confirmed: message + "Send the confirmation e-mail again".
    EmailNotConfirmed,

    // The account is locked by an admin (11.3.4).
    Locked,

    // The form itself.
    Form
}

public class AddEventPageViewModel
{
    public AddEventPageState State { get; set; }

    public AddEventFormModel Form { get; set; } = new();

    public List<SelectListItem> Categories { get; set; } = new();

    // Subcategories with their category id, filtered in the browser by the chosen category.
    public List<AddEventSubCategoryOption> SubCategories { get; set; } = new();

    // Venues for the drop-down, in the language of the page ("Other venue" is added by the view).
    public List<SelectListItem> Venues { get; set; } = new();
}

public sealed record AddEventSubCategoryOption(int Id, int CategoryId, string Name);
