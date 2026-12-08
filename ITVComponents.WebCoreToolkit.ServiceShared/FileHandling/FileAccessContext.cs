using System;

namespace ITVComponents.WebCoreToolkit.ServiceShared.FileHandling
{
    /// <summary>
    /// Wie ein FileHandler gerade angesprochen wird: zu welchem Zweck, ob anonym und ob unter einer Freigabe.
    /// </summary>
    /// <remarks>
    /// <para>**Warum der Zweck mitkommt.** Frueher entschied der Zweck nur ueber die Rechtefrage; der Handler
    /// bekam allein den Identifier. Wer das Recht fuer EINEN Zweck hatte, konnte so jeden Identifier des Handlers
    /// abfragen - etwa ein Kundenbild unter einem Zweck, der nur Bilder von Dienstleistungen freigibt. Mit dem
    /// Zweck kann der Handler pruefen, ob der Identifier dazu passt.</para>
    /// <para>**Warum anonym ein eigener Fall ist.** Ueber <c>/AnonymousFile/</c> gibt es keine Rechtefrage; nur
    /// <c>[AllowAnonymous]</c> und <see cref="IFileReasonPermissionProvider.LegalAnonymousReasons"/> stehen davor.
    /// Was dann ausgeliefert oder angenommen wird, entscheidet allein der Handler - deshalb lehnen die
    /// Standard-Umsetzungen der Vertraege anonyme Anfragen ab, bis ein Handler sie ausdruecklich uebernimmt.</para>
    /// </remarks>
    public sealed class FileAccessContext
    {
        /// <summary>Der Zweck der Anfrage (Download-Reason bzw. Upload-Reason).</summary>
        public string Reason { get; init; }

        /// <summary>
        /// True, wenn die Anfrage ueber <c>/AnonymousFile/</c> kommt. Ein angemeldeter Benutzer kann diesen Weg
        /// ebenfalls nehmen; massgeblich ist der Weg, nicht die Anmeldung.
        /// </summary>
        public bool IsAnonymous { get; init; }

        /// <summary>Der Schluessel der Freigabe, unter der die Anfrage laeuft, sonst null.</summary>
        public string AssetKey { get; init; }

        /// <summary>Ob die Anfrage unter einer Freigabe laeuft.</summary>
        public bool HasAsset => !string.IsNullOrEmpty(AssetKey);
    }
}
