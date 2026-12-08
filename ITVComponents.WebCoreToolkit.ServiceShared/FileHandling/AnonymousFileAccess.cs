using System;
using System.Linq;
using Microsoft.AspNetCore.Authorization;

namespace ITVComponents.WebCoreToolkit.ServiceShared.FileHandling
{
    /// <summary>
    /// Die Schranke vor einem anonymen Datei-Zugriff (<c>/AnonymousFile/</c>): nur Handler, die dafuer gebaut sind,
    /// und nur fuer Zwecke, die sie dafuer vorsehen.
    /// </summary>
    /// <remarks>
    /// Vorher gab <c>withAuthorization:false</c> den ganzen Datei-Endpunkt frei: fuer anonyme Aufrufer bremste nur
    /// das Laden des Plugins (<c>WebPlugin.AllowAnonymous</c>), fuer angemeldete gar nichts mehr - jeder Zweck jedes
    /// ladbaren Handlers war erreichbar. Diese Pruefung kommt zum Plugin-Laden HINZU: der Entwickler erklaert mit
    /// dem Attribut, dass der Handler anonym taugt, der Betreiber mit der Plugin-Kennzeichnung, dass er es in
    /// seiner Installation darf.
    /// </remarks>
    public static class AnonymousFileAccess
    {
        /// <summary>
        /// Prueft, ob <paramref name="handler"/> fuer <paramref name="reason"/> anonym angesprochen werden darf.
        /// </summary>
        /// <param name="handler">der aufgeloeste Handler</param>
        /// <param name="reason">der Zweck der Anfrage</param>
        /// <param name="denial">bei Ablehnung der Grund, fuer das Protokoll</param>
        /// <returns>true, wenn der Handler mit <c>[AllowAnonymous]</c> gekennzeichnet ist und den Zweck in
        /// <see cref="IFileReasonPermissionProvider.LegalAnonymousReasons"/> fuehrt</returns>
        public static bool IsPermitted(IFileReasonPermissionProvider handler, string reason, out string denial)
        {
            ArgumentNullException.ThrowIfNull(handler);
            var type = handler.GetType();
            if (!type.IsDefined(typeof(AllowAnonymousAttribute), true))
            {
                denial = $"the file-handler {type.FullName} is not marked with [AllowAnonymous]";
                return false;
            }

            var legal = handler.LegalAnonymousReasons ?? Array.Empty<string>();
            if (string.IsNullOrEmpty(reason) || !legal.Contains(reason, StringComparer.Ordinal))
            {
                denial = legal.Length == 0
                    ? $"the file-handler {type.FullName} names no LegalAnonymousReasons"
                    : $"the reason '{reason}' is not among the LegalAnonymousReasons of {type.FullName} ({string.Join(", ", legal)})";
                return false;
            }

            denial = null;
            return true;
        }
    }
}
