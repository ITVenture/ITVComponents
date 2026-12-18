using System;
using System.Text;
using System.Text.RegularExpressions;
using ITVComponents.WebCoreToolkit.ExtensionFields;

namespace ITVComponents.WebCoreToolkit.Blazor.SharedComponents
{
    /// <summary>
    /// Uebersetzt und prueft die Muster von <see cref="DeclaredField.Pattern"/>. Die Logik liegt in
    /// <see cref="ExtensionFieldPattern"/> (Toolkit-Kern), damit der Server Felddefinitionen gleich prueft wie die Maske.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Oeffentlich, damit ein Editor fuer Felddefinitionen ein Muster schon beim Erfassen pruefen kann
    /// (<see cref="TryCreate"/>) und nicht erst die fertige Maske es als ungueltig meldet.
    /// </para>
    /// <para>
    /// Beide Schreibweisen muessen auf den GANZEN Wert passen, wie das <c>pattern</c>-Attribut in HTML.
    /// Jeder Vergleich laeuft mit <see cref="MatchTimeout"/>: Die Muster kommen von Endbenutzern, und ein
    /// Ausdruck mit katastrophalem Backtracking wuerde sonst unter Blazor Server einen Thread des Servers
    /// blockieren.
    /// </para>
    /// </remarks>
    public static class DeclaredFieldPattern
    {
        /// <summary>Die Hoechstdauer eines einzelnen Vergleichs.</summary>
        public static readonly TimeSpan MatchTimeout = ExtensionFieldPattern.MatchTimeout;

        /// <summary>
        /// Uebersetzt ein Platzhalter-Muster (<see cref="DeclaredFieldPatternSyntax.Wildcard"/>) in einen
        /// verankerten regulaeren Ausdruck.
        /// </summary>
        /// <remarks>
        /// Ein Platzhalter-Muster ist nie ungueltig: Ein <c>\</c> am Ende steht fuer sich selbst, jedes
        /// andere Zeichen ohne Sonderbedeutung ebenfalls. Mehrere <c>*</c> hintereinander wirken wie einer.
        /// </remarks>
        /// <param name="wildcard">das Muster</param>
        /// <returns>der regulaere Ausdruck, verankert mit <c>\A</c> und <c>\z</c></returns>
        public static string WildcardToRegex(string wildcard)
        {
            return ExtensionFieldPattern.WildcardToRegex(wildcard);
        }

        /// <summary>
        /// Baut den Vergleich fuer ein Muster.
        /// </summary>
        /// <param name="pattern">das Muster</param>
        /// <param name="syntax">wie es zu lesen ist</param>
        /// <returns>der Vergleich, mit <see cref="MatchTimeout"/></returns>
        /// <exception cref="ArgumentException">das Muster ist als regulaerer Ausdruck ungueltig</exception>
        public static Regex Create(string pattern, DeclaredFieldPatternSyntax syntax)
        {
            return ExtensionFieldPattern.Create(pattern, (ExtensionFieldPatternSyntax)syntax);
        }

        /// <summary>
        /// Wie <see cref="Create"/>, meldet ein ungueltiges Muster aber mit dem Grund statt mit einer Ausnahme.
        /// </summary>
        /// <param name="pattern">das Muster</param>
        /// <param name="syntax">wie es zu lesen ist</param>
        /// <param name="regex">der Vergleich, wenn das Muster gueltig ist</param>
        /// <param name="error">der Grund, wenn nicht</param>
        /// <returns>ob das Muster gueltig ist</returns>
        public static bool TryCreate(string pattern, DeclaredFieldPatternSyntax syntax, out Regex? regex, out string? error)
        {
            return ExtensionFieldPattern.TryCreate(pattern, (ExtensionFieldPatternSyntax)syntax, out regex, out error);
        }

        /// <summary>
        /// Vergleicht einen Wert. Er wird vorher in die zusammengesetzte Unicode-Form gebracht, damit ein
        /// "ü" aus zwei Zeichen (u + Trema) auf ein einzelnes <c>@</c> oder <c>?</c> passt.
        /// </summary>
        /// <exception cref="RegexMatchTimeoutException">der Vergleich dauerte laenger als <see cref="MatchTimeout"/></exception>
        public static bool IsMatch(Regex regex, string value)
        {
            return ExtensionFieldPattern.IsMatch(regex, value);
        }
    }
}
