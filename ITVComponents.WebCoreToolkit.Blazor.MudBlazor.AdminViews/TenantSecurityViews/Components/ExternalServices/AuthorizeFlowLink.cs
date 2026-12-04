using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.ViewModels;
using Microsoft.AspNetCore.WebUtilities;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Components.ExternalServices;

/// <summary>
/// Baut die Adresse, mit der eine OAuth-Anmeldung (Authorization-Code) beim Anbieter beginnt. Gemeinsam fuer die
/// Portal-Ansicht und den Reiter der Mandanten-Einstellungen.
/// </summary>
internal static class AuthorizeFlowLink
{
    /// <summary>
    /// Liefert die Anmelde-Adresse beim Anbieter, oder null, wenn der Dienst keinen Anmelde-Endpunkt hat.
    /// </summary>
    /// <param name="details">die Details des Dienstes</param>
    /// <param name="baseUri">die Basisadresse der Anwendung (<c>NavigationManager.BaseUri</c>)</param>
    public static string? Build(ExternalServiceDetailsViewModel details, string baseUri)
    {
        if (string.IsNullOrEmpty(details.AuthorizationEndpoint))
        {
            return null;
        }

        var redirectAbsolute = new Uri(new Uri(baseUri), details.RedirectUri.TrimStart('/')).ToString();
        var queryParams = new Dictionary<string, string?>
        {
            ["client_id"] = details.ClientId ?? string.Empty,
            ["redirect_uri"] = redirectAbsolute,
            ["response_type"] = "code",
            ["scope"] = details.Scope ?? string.Empty,
            ["state"] = $"svc_{details.OAuthServiceId}"
        };
        return QueryHelpers.AddQueryString(details.AuthorizationEndpoint, queryParams);
    }
}
