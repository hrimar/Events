namespace Events.Web.Options;

// Google AdSense ad units shown on the public pages, section "AdSense".
public class AdSenseOptions
{
    public const string SectionName = "AdSense";

    // When false no ad unit and no AdSense script is rendered.
    public bool Enabled { get; set; }

    // Publisher id, e.g. "ca-pub-...".
    public string? ClientId { get; set; }

    // Ad unit on the event details page, under the "Buy tickets" card.
    public string? EventDetailsSlot { get; set; }

    // Adds data-adtest="on": ads are shown as tests and no impressions or clicks are counted (local development).
    public bool TestMode { get; set; }
}
