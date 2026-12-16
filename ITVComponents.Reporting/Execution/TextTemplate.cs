using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;

namespace ITVComponents.Reporting.Execution
{
    /// <summary>
    /// The text of a text element: literal text with placeholders <c>{expression}</c> or <c>{expression:format}</c>
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><c>{{</c> and <c>}}</c> write a brace.</item>
    /// <item>The format follows the first <c>:</c> outside of quotes and parentheses (<c>{Date:HH:mm}</c> has the format
    /// <c>HH:mm</c>). An expression that contains a colon itself must be put in parentheses.</item>
    /// <item><c>{#Page}</c> and <c>{#PageCount}</c> are the page number and the number of pages. They are only known after the
    /// layout and are filled in when the page is drawn (see <see cref="PageNumberMark"/>).</item>
    /// </list>
    /// </remarks>
    public static class TextTemplate
    {
        /// <summary>
        /// Stands for the page number in a laid out text, until the page is drawn
        /// </summary>
        public const char PageNumberMark = '';

        /// <summary>
        /// Stands for the number of pages in a laid out text, until the page is drawn
        /// </summary>
        public const char PageCountMark = '';

        private static readonly ConcurrentDictionary<string, Part[]> Parsed = new(StringComparer.Ordinal);

        /// <summary>
        /// Fills in the placeholders of a template
        /// </summary>
        /// <param name="template">the template</param>
        /// <param name="scope">the variables visible at this point</param>
        /// <param name="context">the execution context (evaluator, culture)</param>
        /// <returns>the text</returns>
        public static string Format(string template, ReportScope scope, ReportExecutionContext context)
        {
            if (string.IsNullOrEmpty(template))
            {
                return string.Empty;
            }

            var parts = Parsed.GetOrAdd(template, Parse);
            if (parts.Length == 1 && parts[0].Expression == null)
            {
                return parts[0].Text;
            }

            var retVal = new StringBuilder();
            foreach (var part in parts)
            {
                if (part.Expression == null)
                {
                    retVal.Append(part.Text);
                }
                else if (part.Expression == "#Page")
                {
                    retVal.Append(PageNumberMark);
                }
                else if (part.Expression == "#PageCount")
                {
                    retVal.Append(PageCountMark);
                }
                else
                {
                    retVal.Append(FormatValue(context.Evaluate(part.Expression, scope), part.Format, context));
                }
            }

            return retVal.ToString();
        }

        /// <summary>
        /// Replaces the page marks of a laid out text
        /// </summary>
        public static string FillPageNumbers(string text, int pageNumber, int pageCount)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(PageNumberMark) < 0 && text.IndexOf(PageCountMark) < 0)
            {
                return text;
            }

            return text.Replace(PageNumberMark.ToString(), pageNumber.ToString())
                .Replace(PageCountMark.ToString(), pageCount.ToString());
        }

        /// <summary>
        /// Gets whether a laid out text still has page marks
        /// </summary>
        public static bool HasPageMarks(string text)
        {
            return !string.IsNullOrEmpty(text) && (text.IndexOf(PageNumberMark) >= 0 || text.IndexOf(PageCountMark) >= 0);
        }

        private static string FormatValue(object value, string format, ReportExecutionContext context)
        {
            return value switch
            {
                null => string.Empty,
                IFormattable formattable => formattable.ToString(format, context.Culture),
                _ => value.ToString()
            };
        }

        private static Part[] Parse(string template)
        {
            var retVal = new List<Part>();
            var literal = new StringBuilder();
            for (int i = 0; i < template.Length; i++)
            {
                char c = template[i];
                if (c == '{' && i + 1 < template.Length && template[i + 1] == '{' || c == '}' && i + 1 < template.Length && template[i + 1] == '}')
                {
                    literal.Append(c);
                    i++;
                    continue;
                }

                if (c != '{')
                {
                    literal.Append(c);
                    continue;
                }

                int end = FindClosingBrace(template, i + 1);
                if (end < 0)
                {
                    throw new ReportExecutionException($"The placeholder at position {i} of the text '{template}' is not closed.");
                }

                if (literal.Length != 0)
                {
                    retVal.Add(new Part(literal.ToString(), null, null));
                    literal.Clear();
                }

                var content = template.Substring(i + 1, end - i - 1);
                int separator = FindFormatSeparator(content);
                retVal.Add(separator < 0
                    ? new Part(null, content.Trim(), null)
                    : new Part(null, content.Substring(0, separator).Trim(), content.Substring(separator + 1)));
                i = end;
            }

            if (literal.Length != 0 || retVal.Count == 0)
            {
                retVal.Add(new Part(literal.ToString(), null, null));
            }

            return retVal.ToArray();
        }

        private static int FindClosingBrace(string text, int start)
        {
            bool quoted = false;
            int depth = 0;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"' && (i == 0 || text[i - 1] != '\\'))
                {
                    quoted = !quoted;
                }
                else if (!quoted && c == '{')
                {
                    depth++;
                }
                else if (!quoted && c == '}')
                {
                    if (depth == 0)
                    {
                        return i;
                    }

                    depth--;
                }
            }

            return -1;
        }

        private static int FindFormatSeparator(string content)
        {
            bool quoted = false;
            int depth = 0;
            for (int i = 0; i < content.Length; i++)
            {
                char c = content[i];
                if (c == '"' && (i == 0 || content[i - 1] != '\\'))
                {
                    quoted = !quoted;
                }
                else if (!quoted && c is '(' or '[')
                {
                    depth++;
                }
                else if (!quoted && c is ')' or ']')
                {
                    depth--;
                }
                else if (!quoted && depth == 0 && c == ':')
                {
                    return i;
                }
            }

            return -1;
        }

        private sealed record Part(string Text, string Expression, string Format);
    }
}
