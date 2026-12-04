using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json.Nodes;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Shared.Consent;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Shared.Models;
using ITVComponents.WebCoreToolkit.Extensions;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.ViewModels;

/// <summary>
/// Shared label resolution for the role-mappings grids: prefer the (optionally multilingual) display name over
/// the raw role name. The display name may be a JSON language record — <see cref="StringExtensions.Translate"/>
/// resolves it for the current UI culture and returns plain text unchanged. Evaluated lazily in the label
/// getters so it picks up the render-time culture.
/// </summary>
internal static class RoleMappingLabels
{
    public static string Localized(string? displayNameJson, string? fallback)
    {
        if (!string.IsNullOrWhiteSpace(displayNameJson))
        {
            var translated = displayNameJson.Translate(CultureInfo.CurrentUICulture?.Name);
            if (!string.IsNullOrWhiteSpace(translated))
            {
                return translated;
            }
        }

        return fallback ?? string.Empty;
    }
}

/// <summary>
/// Sprache und Zeitzone des Mandanten, wie sie am Tenant gespeichert sind. Leer = geerbt (vom uebergeordneten
/// Mandanten, sonst die Vorgabe des Hosts).
/// </summary>
public class TenantLocaleViewModel
{
    /// <summary>Die Sprache, wie gewaehlt (<c>de-CH</c> oder nur <c>de</c>); leer = geerbt.</summary>
    [MaxLength(16)]
    public string? Culture { get; set; }

    /// <summary>Die Zeitzone (<see cref="TimeZoneInfo.Id"/>); leer = geerbt.</summary>
    public string? TimeZone { get; set; }
}

/// <summary>
/// Admin-side view model over a tenant's <c>BillingProfile</c>. Used by the BillingProfiles admin editor
/// (list + edit). The list projection populates the summary fields plus <see cref="EmployeeCount"/> and
/// <see cref="TenantName"/>; the detail projection (used by the edit dialog) additionally fills the
/// addresses. Strategy-agnostic: the flat and hierarchy handlers map their concrete entity onto this shape.
/// </summary>
public class BillingProfileAdminViewModel
{
    public int BillingProfileId { get; set; }

    public int? TenantId { get; set; }

    public string? TenantName { get; set; }

    public ProfileType ProfileType { get; set; } = ProfileType.Personal;

    [MaxLength(256)]
    public string? FirstName { get; set; }

    [MaxLength(256)]
    public string? LastName { get; set; }

    [MaxLength(1024)]
    public string? CompanyName { get; set; }

    [MaxLength(64)]
    public string? VatNumber { get; set; }

    [Required, MaxLength(256), EmailAddress]
    public string Email { get; set; } = string.Empty;

    [MaxLength(100), Phone]
    public string? PhoneNumber { get; set; }

    public bool UseInvoiceAddr { get; set; }

    public AddressInput DefaultAddress { get; set; } = new();

    public AddressInput InvoiceAddress { get; set; } = new();

    /// <summary>Number of employee rows on the profile (list display only).</summary>
    public int EmployeeCount { get; set; }

    /// <summary>
    /// Die Angaben der Zusatzangaben-Module beim Nachtragen im Firmenprofil - je Modul-Schluessel ein
    /// Datensatz, in derselben Form wie bei der Erfassung.
    /// </summary>
    public Dictionary<string, JsonNode?> CustomInfo { get; set; } = new();

    /// <summary>Display name for the profile (company name or person name), list display only.</summary>
    public string DisplayName =>
        ProfileType == ProfileType.Company
            ? (CompanyName ?? Email)
            : $"{FirstName} {LastName}".Trim();
}

/// <summary>
/// Ein Zustimmungs-Nachweis, wie ihn die Mandanten-Verwaltung anzeigt. Reine Anzeige - es gibt keinen Weg,
/// darueber etwas zu aendern.
/// </summary>
public class ConsentRecordViewModel
{
    public int ConsentRecordId { get; set; }

    /// <summary>Der Schluessel des Zustimmungspunkts.</summary>
    public string ConsentKey { get; set; } = string.Empty;

    /// <summary>Der Stand des Dokuments, dem zugestimmt wurde.</summary>
    public string? Version { get; set; }

    /// <summary>Zugestimmt oder ausdruecklich abgelehnt.</summary>
    public bool Accepted { get; set; }

    /// <summary>Wann - der Zeitpunkt der Handlung, nicht der der Ablage.</summary>
    public DateTime AcceptedUtc { get; set; }

    /// <summary>Die E-Mail, unter der zugestimmt wurde.</summary>
    public string? Email { get; set; }

    /// <summary>Wen die Zustimmung betraf.</summary>
    public ConsentScope Scope { get; set; }

    /// <summary>Der Mandant, dem sie gilt - leer bei einer rein persoenlichen Zustimmung.</summary>
    public int? TenantId { get; set; }

    /// <summary>Die Sprache, in der der Text angezeigt wurde.</summary>
    public string? Culture { get; set; }

    /// <summary>Aus welchem Vorgang der Nachweis stammt.</summary>
    public string? Origin { get; set; }
}

/// <summary>
/// Admin-side view model over an <c>Employee</c> row of a billing profile. <see cref="EMail"/> is the
/// e-mail the invitee is matched on; <see cref="InvitationStatus"/> reflects the join state.
/// </summary>
public class EmployeeViewModel
{
    public int EmployeeId { get; set; }

    public int BillingProfileId { get; set; }

    public int TenantId { get; set; }

    [MaxLength(256)]
    public string? FirstName { get; set; }

    [MaxLength(256)]
    public string? LastName { get; set; }

    [Required, MaxLength(256), EmailAddress]
    public string EMail { get; set; } = string.Empty;

    public InvitationStatus InvitationStatus { get; set; }
}

/// <summary>
/// Row of the employee-role assignment grid: an assignable (DirectRole) employee-role mapping plus whether
/// it is currently assigned to the employee. <see cref="RoleId"/> carries the <c>EmployeeRoleMappingId</c>.
/// </summary>
public class EmployeeRoleAssignmentViewModel
{
    public int RoleId { get; set; }

    public string RoleName { get; set; } = string.Empty;

    /// <summary>Optional multilingual display label as JSON (navigation-label convention).</summary>
    public string? DisplayNameJson { get; set; }

    public bool Assigned { get; set; }

    /// <summary>Effective label for the grid: the localized display name if set, otherwise the role name.</summary>
    public string Label => RoleMappingLabels.Localized(DisplayNameJson, RoleName);
}

/// <summary>
/// Admin view model over an <c>EmployeeRoleMapping</c> — a friendly wrapper around a security role, either a
/// <see cref="EmployeeRoleMappingKind.DirectRole"/> (assignable to employees) or a
/// <see cref="EmployeeRoleMappingKind.PermissionSet"/> (a bundle activated on a DirectRole). On create either
/// link an existing role via <see cref="RoleId"/> or have one created from <see cref="NewRoleName"/>.
/// </summary>
public class EmployeeRoleMappingViewModel
{
    public int EmployeeRoleMappingId { get; set; }

    public EmployeeRoleMappingKind Kind { get; set; } = EmployeeRoleMappingKind.DirectRole;

    /// <summary>Underlying security role. 0 = create a new role from <see cref="NewRoleName"/> on save.</summary>
    public int RoleId { get; set; }

    /// <summary>Underlying role name (read; display only).</summary>
    public string? RoleName { get; set; }

    /// <summary>Name of the role to create when <see cref="RoleId"/> is 0.</summary>
    [MaxLength(150)]
    public string? NewRoleName { get; set; }

    /// <summary>Optional multilingual display label as JSON (navigation-label convention).</summary>
    public string? DisplayNameJson { get; set; }

    /// <summary>
    /// Optional feature gate (<c>Feature.FeatureName</c>): the mapping is only offered/visible in tenants that
    /// have this feature activated. Null/empty = neutral (always visible). Only settable by callers holding
    /// <c>Onboarding.Admin.RoleMappings.AllFeatures</c>; the handler enforces that regardless of the UI.
    /// </summary>
    public string? VisibilityFeature { get; set; }

    /// <summary>Effective label for grids: the localized display name if set, otherwise the role name.</summary>
    public string Label => RoleMappingLabels.Localized(DisplayNameJson, RoleName ?? NewRoleName);
}

/// <summary>A pickable existing tenant security role (for wrapping into a mapping).</summary>
public class TenantRoleOption
{
    public int RoleId { get; set; }

    public string RoleName { get; set; } = string.Empty;
}

/// <summary>A selectable feature from the catalog, for the role-mapping visibility-gate dropdown.</summary>
public class FeatureOption
{
    public string FeatureName { get; set; } = string.Empty;

    public string? FeatureDescription { get; set; }

    /// <summary>Whether the feature is globally enabled; a disabled feature can still be picked but is flagged.</summary>
    public bool Enabled { get; set; }
}

/// <summary>
/// Row of the "activate permission sets on a DirectRole" grid: a PermissionSet mapping plus whether it is
/// currently activated on the DirectRole (i.e. whether the DirectRole's role inherits the set's role).
/// </summary>
public class PermissionSetActivationViewModel
{
    public int PermissionSetMappingId { get; set; }

    /// <summary>Underlying role name (fallback label).</summary>
    public string? RoleName { get; set; }

    /// <summary>Optional multilingual display label as JSON (navigation-label convention).</summary>
    public string? DisplayNameJson { get; set; }

    public bool Active { get; set; }

    /// <summary>Effective label for the grid: the localized display name if set, otherwise the role name.</summary>
    public string Label => RoleMappingLabels.Localized(DisplayNameJson, RoleName);
}
