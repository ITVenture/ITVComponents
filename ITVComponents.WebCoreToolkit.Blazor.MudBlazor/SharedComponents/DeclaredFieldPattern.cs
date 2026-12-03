using System;
using System.Text;
using System.Text.RegularExpressions;
using ITVComponents.Logging;

namespace ITVComponents.WebCoreToolkit.Blazor.SharedComponents
{
    /// <summary>
    /// Uebersetzt und prueft die Muster von <see cref="DeclaredField.Pattern"/>.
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
        public static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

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
            ArgumentNullException.ThrowIfNull(wildcard);
            var retVal = new StringBuilder(@"\A(?:");
            for (int i = 0; i < wildcard.Length; i++)
            {
                char c = wildcard[i];
                switch (c)
                {
                    case '\\':
                        if (i + 1 < wildcard.Length)
                        {
                            i++;
                            retVal.Append(Regex.Escape(wildcard[i].ToString()));
                        }
                        else
                        {
                            retVal.Append(@"\\");
                        }

                        break;
                    case '*':
                        // ".*.*" sagt dasselbe wie ".*", kostet aber beim Zuruecksetzen ein Vielfaches.
                        while (i + 1 < wildcard.Length && wildcard[i + 1] == '*')
                        {
                            i++;
                        }

                        retVal.Append(".*");
                        break;
                    case '?':
                        retVal.Append('.');
                        break;
                    case '#':
                        retVal.Append("[0-9]");
                        break;
                    case '@':
                        retVal.Append(@"[\p{L}0-9]");
                        break;
                    default:
                        retVal.Append(Regex.Escape(c.ToString()));
                        break;
                }
            }

            retVal.Append(@")\z");
            return retVal.ToString();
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
            ArgumentNullException.ThrowIfNull(pattern);
            if (syntax == DeclaredFieldPatternSyntax.Regex)
            {
                // Zuerst fuer sich allein bauen: Erst eingepackt in "\A(?:...)\z" koennte ein Muster wie
                // "a)(b" gueltig werden und etwas anderes bedeuten, als dasteht.
                _ = new Regex(pattern, RegexOptions.CultureInvariant, MatchTimeout);
                return new Regex($@"\A(?:{pattern})\z", RegexOptions.CultureInvariant, MatchTimeout);
            }

            return new Regex(WildcardToRegex(pattern),
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline, MatchTimeout);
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
            try
            {
                regex = Create(pattern, syntax);
                error = null;
                return true;
            }
            catch (ArgumentException ex)
            {
                // Die Antwort auf die gestellte Frage, kein Fehler dieser Klasse: Der Aufrufer bekommt den
                // Grund und entscheidet, wie er ihn meldet. Deshalb nur als Bericht im Log.
                LogEnvironment.LogEvent($"Validation pattern ({syntax}) '{pattern}' is invalid: {ex.Message}", LogSeverity.Report);
                regex = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Vergleicht einen Wert. Er wird vorher in die zusammengesetzte Unicode-Form gebracht, damit ein
        /// "ü" aus zwei Zeichen (u + Trema) auf ein einzelnes <c>@</c> oder <c>?</c> passt.
        /// </summary>
        /// <exception cref="RegexMatchTimeoutException">der Vergleich dauerte laenger als <see cref="MatchTimeout"/></exception>
        public static bool IsMatch(Regex regex, string value)
        {
            ArgumentNullException.ThrowIfNull(regex);
            ArgumentNullException.ThrowIfNull(value);
            return regex.IsMatch(value.Normalize(NormalizationForm.FormC));
        }
    }
}
