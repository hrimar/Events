using System.Globalization;

namespace Events.Web.Services.Email;

// Switches the current culture for building a text in another language (e.g. an e-mail in the organizer's language
// sent from the English admin) and restores it on Dispose. Build the text synchronously inside the scope.
public sealed class CultureScope : IDisposable
{
    private readonly CultureInfo _culture;
    private readonly CultureInfo _uiCulture;

    public CultureScope(string culture)
    {
        _culture = CultureInfo.CurrentCulture;
        _uiCulture = CultureInfo.CurrentUICulture;

        var target = CultureInfo.GetCultureInfo(culture);
        CultureInfo.CurrentCulture = target;
        CultureInfo.CurrentUICulture = target;
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _uiCulture;
    }
}
