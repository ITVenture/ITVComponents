using System.Security.Claims;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Handlers;
using Microsoft.AspNetCore.Components.Authorization;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Components.Admin;

/// <summary>
/// Der angemeldete Benutzer und der Mandant, den er verwaltet - einmal je Reiter aufgeloest, damit jeder Reiter der
/// Mandanten-Einstellungen fuer sich allein steht (eigene Seite oder Reiter in /TenantSettings).
/// </summary>
internal static class OnboardingAdminScope
{
    /// <summary>
    /// Liefert den Benutzer und seinen aktuellen Mandanten. Der Mandant ist <c>null</c>, wenn keiner gewaehlt ist
    /// oder der Benutzer kein aktives Mitglied ist - das zeigt der Reiter als Hinweis an.
    /// </summary>
    public static async Task<(ClaimsPrincipal User, TenantPickerItem? Tenant)> ResolveAsync(IOnboardingAdminHandler handler,
        AuthenticationStateProvider authState)
    {
        var auth = await authState.GetAuthenticationStateAsync();
        var tenant = await handler.GetCurrentTenantAsync(auth.User);
        return (auth.User, tenant);
    }
}
