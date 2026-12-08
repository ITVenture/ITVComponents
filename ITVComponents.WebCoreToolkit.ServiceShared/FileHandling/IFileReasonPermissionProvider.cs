using System;
using System.Collections.Generic;
using System.Text;
using ITVComponents.Plugins;

namespace ITVComponents.WebCoreToolkit.ServiceShared.FileHandling
{
    public interface IFileReasonPermissionProvider:IPlugin
    {
        /// <summary>
        /// Provides a list of Permissions that a user must have any of, to perform a specific task
        /// </summary>
        /// <param name="reason">the reason why this component is being invoked</param>
        /// <returns>a list of required permissions</returns>
        string[] PermissionsForReason(string reason);

        /// <summary>
        /// Die Zwecke, fuer die dieser Handler ueber <c>/AnonymousFile/</c> - also ganz ohne Anmeldung - bedient
        /// werden darf. Standard: keiner.
        /// </summary>
        /// <remarks>
        /// Wirkt nur zusammen mit <c>[AllowAnonymous]</c> auf der Handler-Klasse (siehe
        /// <see cref="AnonymousFileAccess"/>). Ein Zweck, der hier fehlt, endet vor dem Handler mit 404. Verglichen
        /// wird ordinal, also mit Gross-/Kleinschreibung: der Handler bekommt den Zweck genau so, wie er hier steht.
        /// </remarks>
        string[] LegalAnonymousReasons => Array.Empty<string>();
    }
}
