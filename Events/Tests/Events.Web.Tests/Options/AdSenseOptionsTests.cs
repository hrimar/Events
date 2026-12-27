using Events.Web.Options;

namespace Events.Web.Tests.Options;

public class AdSenseOptionsTests
{
    private readonly AdSenseOptions _options = new()
    {
        Enabled = true,
        ClientId = "publisher",
        EventDetailsSlot = "details",
        EventListSlot = "list",
        TestMode = true
    };

    [Fact]
    public void OnlyTheListUsesTheFluidLayout()
    {
        Assert.Equal(new AdSenseUnit("publisher", "list", true, "-gv+a-1t-31+cm"), _options.EventListUnit);
        Assert.Equal(new AdSenseUnit("publisher", "details", true, null), _options.EventDetailsUnit);
    }

    [Theory]
    [InlineData(false, "publisher")]
    [InlineData(true, null)]
    [InlineData(true, " ")]
    public void DisabledAdsOrMissingPublisherSuppressBothUnits(bool enabled, string? clientId)
    {
        _options.Enabled = enabled;
        _options.ClientId = clientId;

        Assert.Null(_options.EventListUnit);
        Assert.Null(_options.EventDetailsUnit);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void MissingListSlotLeavesDetailsEnabled(string? slot)
    {
        _options.EventListSlot = slot;

        Assert.Null(_options.EventListUnit);
        Assert.NotNull(_options.EventDetailsUnit);
    }
}
