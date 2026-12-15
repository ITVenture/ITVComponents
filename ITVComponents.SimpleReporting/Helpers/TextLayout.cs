using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ITVComponents.SimpleReporting.Helpers
{
    /// <summary>
    /// Engine independent line breaking. The width of a text is provided by the caller, so measurement and rendering use the same font engine
    /// </summary>
    public static class TextLayout
    {
        private static readonly Regex WordPattern = new Regex(@"\S+\s*", RegexOptions.Compiled);

        /// <summary>
        /// Splits a text into lines that fit into the given width. Explicit line breaks are kept, lines are broken between words.
        /// A word that is wider than a line is broken between its characters
        /// </summary>
        /// <param name="text">the text to split</param>
        /// <param name="maxWidth">the maximum width of a line, in the unit of <paramref name="measureWidth"/>. A value &lt;= 0 or infinity disables wrapping</param>
        /// <param name="measureWidth">measures the width of a single-line text</param>
        /// <returns>the lines of the text, without trailing whitespace at the wrap positions</returns>
        public static IList<string> WrapLines(string text, double maxWidth, Func<string, double> measureWidth)
        {
            var retVal = new List<string>();
            bool wrap = maxWidth > 0 && !double.IsInfinity(maxWidth) && maxWidth < double.MaxValue;
            foreach (var paragraph in Normalize(text).Split('\n'))
            {
                if (!wrap || measureWidth(paragraph) <= maxWidth)
                {
                    retVal.Add(paragraph);
                    continue;
                }

                var current = new StringBuilder();
                foreach (var token in Tokenize(paragraph))
                {
                    if (measureWidth((current + token).TrimEnd()) <= maxWidth)
                    {
                        current.Append(token);
                        continue;
                    }

                    if (current.Length != 0)
                    {
                        retVal.Add(current.ToString().TrimEnd());
                        current.Clear();
                    }

                    if (measureWidth(token.TrimEnd()) <= maxWidth)
                    {
                        current.Append(token);
                        continue;
                    }

                    BreakWord(token, maxWidth, measureWidth, retVal, current);
                }

                if (current.Length != 0)
                {
                    retVal.Add(current.ToString().TrimEnd());
                }
            }

            return retVal;
        }

        /// <summary>
        /// Prepares a text for measurement and rendering: line breaks (\r\n, \r) become \n, tabs and all other control characters are removed
        /// (like the iTextSharp based generator; a font has no glyph for them and would render a box)
        /// </summary>
        /// <param name="text">the raw text</param>
        /// <returns>the text containing only printable characters and \n as line break</returns>
        public static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var retVal = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r')
                {
                    retVal.Append('\n');
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }
                }
                else if (c == '\n' || (c >= 0x20 && c != 0x7F))
                {
                    retVal.Append(c);
                }
            }

            return retVal.ToString();
        }

        /// <summary>
        /// Splits a paragraph into words, each word carries its trailing whitespace. Leading whitespace of the paragraph is kept on the first word
        /// </summary>
        private static IEnumerable<string> Tokenize(string paragraph)
        {
            var matches = WordPattern.Matches(paragraph);
            for (int i = 0; i < matches.Count; i++)
            {
                var m = matches[i];
                yield return i == 0 ? paragraph.Substring(0, m.Index + m.Length) : m.Value;
            }
        }

        /// <summary>
        /// Breaks a word that does not fit into one line between its characters. The last piece stays in <paramref name="current"/>, so following words can join it
        /// </summary>
        private static void BreakWord(string token, double maxWidth, Func<string, double> measureWidth, List<string> lines, StringBuilder current)
        {
            int i = 0;
            while (i < token.Length)
            {
                int length = char.IsHighSurrogate(token[i]) && i + 1 < token.Length ? 2 : 1;
                var next = token.Substring(i, length);
                if (current.Length != 0 && !char.IsWhiteSpace(next[0]) && measureWidth(current + next) > maxWidth)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                }

                current.Append(next);
                i += length;
            }
        }
    }
}
