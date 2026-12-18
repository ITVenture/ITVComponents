using System;
using System.Text;
using System.Text.RegularExpressions;
using ITVComponents.Logging;

namespace ITVComponents.WebCoreToolkit.ExtensionFields
{
    /// <summary>
    /// Translates and checks the patterns of <see cref="ExtensionField.Pattern"/>. <c>DeclaredFieldPattern</c>
    /// (Blazor.MudBlazor) delegates here, so a definition is checked on the server exactly like the form checks it.
    /// </summary>
    /// <remarks>
    /// Both syntaxes must match the WHOLE value, like the HTML <c>pattern</c> attribute. Every match runs with
    /// <see cref="MatchTimeout"/>: patterns come from end users, and an expression with catastrophic backtracking would
    /// otherwise block a server thread.
    /// </remarks>
    public static class ExtensionFieldPattern
    {
        /// <summary>The longest a single match may take.</summary>
        public static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

        /// <summary>
        /// Translates a wildcard pattern into an anchored regular expression. A wildcard pattern is never invalid:
        /// a <c>\</c> at the end stands for itself, as does every character without special meaning. Several
        /// <c>*</c> in a row act as one.
        /// </summary>
        /// <param name="wildcard">the pattern</param>
        /// <returns>the expression, anchored with <c>\A</c> and <c>\z</c></returns>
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
                        // ".*.*" says the same as ".*", but costs a multiple when backtracking.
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

        /// <summary>Builds the matcher of a pattern.</summary>
        /// <param name="pattern">the pattern</param>
        /// <param name="syntax">how to read it</param>
        /// <returns>the matcher, with <see cref="MatchTimeout"/></returns>
        /// <exception cref="ArgumentException">the pattern is an invalid regular expression</exception>
        public static Regex Create(string pattern, ExtensionFieldPatternSyntax syntax)
        {
            ArgumentNullException.ThrowIfNull(pattern);
            if (syntax == ExtensionFieldPatternSyntax.Regex)
            {
                // First on its own: only wrapped into "\A(?:...)\z" a pattern like "a)(b" could become valid and
                // mean something else than what is written.
                _ = new Regex(pattern, RegexOptions.CultureInvariant, MatchTimeout);
                return new Regex($@"\A(?:{pattern})\z", RegexOptions.CultureInvariant, MatchTimeout);
            }

            return new Regex(WildcardToRegex(pattern),
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline, MatchTimeout);
        }

        /// <summary>Like <see cref="Create"/>, but reports an invalid pattern with its reason instead of throwing.</summary>
        /// <param name="pattern">the pattern</param>
        /// <param name="syntax">how to read it</param>
        /// <param name="regex">the matcher, when the pattern is valid</param>
        /// <param name="error">the reason, when not</param>
        /// <returns>whether the pattern is valid</returns>
        public static bool TryCreate(string pattern, ExtensionFieldPatternSyntax syntax, out Regex regex, out string error)
        {
            try
            {
                regex = Create(pattern, syntax);
                error = null;
                return true;
            }
            catch (ArgumentException ex)
            {
                // The answer to the question asked, no fault of this class: the caller gets the reason and decides how
                // to report it. Hence only a report in the log.
                LogEnvironment.LogEvent($"Validation pattern ({syntax}) '{pattern}' is invalid: {ex.Message}", LogSeverity.Report);
                regex = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Matches a value. It is composed (Unicode form C) first, so an "ü" made of two characters (u + diaeresis)
        /// matches a single <c>@</c> or <c>?</c>.
        /// </summary>
        /// <exception cref="RegexMatchTimeoutException">the match took longer than <see cref="MatchTimeout"/></exception>
        public static bool IsMatch(Regex regex, string value)
        {
            ArgumentNullException.ThrowIfNull(regex);
            ArgumentNullException.ThrowIfNull(value);
            return regex.IsMatch(value.Normalize(NormalizationForm.FormC));
        }
    }
}
