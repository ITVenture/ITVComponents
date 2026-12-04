namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Handlers;

/// <summary>
/// Die Rechte rund um externe Dienste (Leitfaden §133). Definitionen pflegt, wer <see cref="Write"/> hat. Die eigenen
/// Zugangsdaten des Mandanten pflegt auch, wer nur <see cref="ManageCredentials"/> hat: Er sieht die Dienste des
/// Mandanten und die globalen, aendert aber keine Definition, keine Token-Parameter und keine Plattform-Zeile.
/// </summary>
public static class ExternalServicePermissions
{
    /// <summary>Definitionen, Token-Parameter und Zugangsdaten lesen, Testanfragen stellen.</summary>
    public const string View = "Services.Connections.View";

    /// <summary>Definitionen und Token-Parameter pflegen; schliesst die eigenen Zugangsdaten ein.</summary>
    public const string Write = "Services.Connections.Write";

    /// <summary>Nur die eigenen Zugangsdaten des Mandanten: hinterlegen, verbinden, widerrufen, loeschen.</summary>
    public const string ManageCredentials = "Services.Connections.ManageCredentials";

    /// <summary>Wer die Liste der Dienste, ihre Details und die Zugangsdaten-Zeilen lesen darf.</summary>
    public static readonly string[] Read = { View, Write, ManageCredentials };

    /// <summary>Wer die eigenen Zugangsdaten aendern darf.</summary>
    public static readonly string[] Credentials = { Write, ManageCredentials };
}
