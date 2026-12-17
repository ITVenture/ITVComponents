using System;
using System.Collections.Generic;
using System.Linq;
using ITVComponents.Reporting.Model;

namespace ITVComponents.Reporting.Design
{
    /// <summary>
    /// What a completion suggests
    /// </summary>
    public enum CompletionKind
    {
        /// <summary>A variable of the scope</summary>
        Variable,

        /// <summary>A member of a value</summary>
        Member,

        /// <summary>A literal (true, false, null)</summary>
        Keyword,

        /// <summary>A format after the colon of a placeholder</summary>
        Format,

        /// <summary>A placeholder filled by the layout (#Page, #PageCount)</summary>
        Special
    }

    /// <summary>
    /// A suggestion of the completion
    /// </summary>
    /// <param name="Label">what is shown and inserted</param>
    /// <param name="Kind">what it is</param>
    /// <param name="Detail">e.g. the type</param>
    public sealed record CompletionItem(string Label, CompletionKind Kind, string Detail);

    /// <summary>
    /// The suggestions at a position, and the part of the text they replace
    /// </summary>
    /// <param name="Start">where the replaced part starts (the word typed so far)</param>
    /// <param name="End">where it ends (the position)</param>
    /// <param name="Items">the suggestions, unfiltered (the editor filters by the typed word)</param>
    public sealed record CompletionResult(int Start, int End, IReadOnlyList<CompletionItem> Items)
    {
        /// <summary>Gets an empty result at a position</summary>
        public static CompletionResult None(int position) => new(position, position, Array.Empty<CompletionItem>());
    }

    /// <summary>
    /// How bad a finding of <see cref="ExpressionCompletion.Check"/> is
    /// </summary>
    public enum DiagnosticSeverity
    {
        /// <summary>Probably wrong, but the value may come from somewhere the designer does not know (e.g. the host)</summary>
        Warning,

        /// <summary>Fails when the report runs</summary>
        Error
    }

    /// <summary>
    /// A finding in an expression or template
    /// </summary>
    /// <param name="Start">where it starts in the text</param>
    /// <param name="Length">its length</param>
    /// <param name="Message">what is wrong</param>
    /// <param name="Severity">how bad it is</param>
    public sealed record ExpressionDiagnostic(int Start, int Length, string Message, DiagnosticSeverity Severity);

    /// <summary>
    /// Completion and checks for the expressions of <see cref="Execution.PathExpressionEvaluator"/> (paths like
    /// <c>Customer.Address.City</c>, literals, <c>!</c>) and for texts with placeholders (<see cref="Execution.TextTemplate"/>)
    /// </summary>
    public static class ExpressionCompletion
    {
        private static readonly string[] DateFormats = { "dd.MM.yyyy", "d", "D", "g", "t", "HH:mm", "yyyy-MM-dd", "MMMM yyyy" };
        private static readonly string[] NumberFormats = { "N2", "N0", "C", "F2", "P0", "0.00", "#,##0.00" };

        /// <summary>
        /// Gets the suggestions at a position
        /// </summary>
        /// <param name="text">the text of the field</param>
        /// <param name="position">the position of the cursor (0 .. length)</param>
        /// <param name="kind">whether the text is an expression or a text with placeholders</param>
        /// <param name="scope">the variables visible (<see cref="ExpressionScope.At"/>)</param>
        public static CompletionResult Complete(string text, int position, ReportExpressionKind kind, IReadOnlyList<ScopeVariable> scope)
        {
            text ??= string.Empty;
            position = Math.Clamp(position, 0, text.Length);
            if (kind == ReportExpressionKind.Expression)
            {
                return CompleteExpression(text, 0, position, scope, false);
            }

            int open = OpenPlaceholder(text, position);
            if (open < 0)
            {
                return CompletionResult.None(position);
            }

            int separator = FormatSeparator(text, open + 1, position);
            if (separator >= 0)
            {
                var type = ExpressionScope.TypeOf(text.Substring(open + 1, separator - open - 1), scope);
                var formats = type.Category switch
                {
                    ValueCategory.Date => DateFormats,
                    ValueCategory.Number => NumberFormats,
                    _ => Array.Empty<string>()
                };
                return new CompletionResult(separator + 1, position, formats.Select(n => new CompletionItem(n, CompletionKind.Format, type.Name)).ToList());
            }

            return CompleteExpression(text, open + 1, position, scope, true);
        }

        /// <summary>
        /// Checks an expression or a text with placeholders against the scope: unknown variables and members, unclosed
        /// placeholders
        /// </summary>
        public static IReadOnlyList<ExpressionDiagnostic> Check(string text, ReportExpressionKind kind, IReadOnlyList<ScopeVariable> scope)
        {
            var retVal = new List<ExpressionDiagnostic>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return retVal;
            }

            if (kind == ReportExpressionKind.Expression)
            {
                CheckExpression(text, 0, text.Length, scope, false, retVal);
                return retVal;
            }

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c == '{' || c == '}') && i + 1 < text.Length && text[i + 1] == c)
                {
                    i++;
                    continue;
                }

                if (c != '{')
                {
                    continue;
                }

                int end = ClosingBrace(text, i + 1);
                if (end < 0)
                {
                    retVal.Add(new ExpressionDiagnostic(i, text.Length - i, "The placeholder is not closed with '}'.", DiagnosticSeverity.Error));
                    break;
                }

                int separator = FormatSeparator(text, i + 1, end);
                CheckExpression(text, i + 1, separator >= 0 ? separator : end, scope, true, retVal);
                i = end;
            }

            return retVal;
        }

        private static CompletionResult CompleteExpression(string text, int start, int position, IReadOnlyList<ScopeVariable> scope, bool template)
        {
            // the path typed before the cursor: letters, digits, '_', '#' and dots
            int pathStart = position;
            while (pathStart > start && IsPathChar(text[pathStart - 1]))
            {
                pathStart--;
            }

            if (InQuotes(text, start, pathStart))
            {
                return CompletionResult.None(position);
            }

            var path = text.Substring(pathStart, position - pathStart);
            int lastDot = path.LastIndexOf('.');
            if (lastDot < 0)
            {
                var items = (scope ?? Array.Empty<ScopeVariable>())
                    .Select(n => new CompletionItem(n.Name, CompletionKind.Variable, $"{n.Type.Name} ({n.Origin})"))
                    .ToList();
                if (template)
                {
                    items.Add(new CompletionItem("#Page", CompletionKind.Special, "page number"));
                    items.Add(new CompletionItem("#PageCount", CompletionKind.Special, "number of pages"));
                }
                else
                {
                    items.Add(new CompletionItem("true", CompletionKind.Keyword, "boolean"));
                    items.Add(new CompletionItem("false", CompletionKind.Keyword, "boolean"));
                    items.Add(new CompletionItem("null", CompletionKind.Keyword, "no value"));
                }

                return new CompletionResult(pathStart, position, items);
            }

            var owner = ExpressionScope.TypeOf(path.Substring(0, lastDot), scope);
            return new CompletionResult(pathStart + lastDot + 1, position,
                owner.Members.Select(n => new CompletionItem(n.Name, CompletionKind.Member, n.Type.Name)).ToList());
        }

        private static void CheckExpression(string text, int start, int end, IReadOnlyList<ScopeVariable> scope, bool template, List<ExpressionDiagnostic> findings)
        {
            int i = start;
            while (i < end && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            while (i < end && text[i] == '!')
            {
                i++;
            }

            var expression = text.Substring(i, end - i).TrimEnd();
            if (expression.Length == 0)
            {
                if (template)
                {
                    findings.Add(new ExpressionDiagnostic(Math.Max(start - 1, 0), end - start + 2, "The placeholder is empty.", DiagnosticSeverity.Error));
                }

                return;
            }

            if (expression is "true" or "false" or "null" || expression[0] == '"' || char.IsDigit(expression[0]) || expression[0] == '-')
            {
                return;
            }

            if (template && expression is "#Page" or "#PageCount")
            {
                return;
            }

            var parts = expression.Split('.');
            int offset = i;
            var variable = scope?.FirstOrDefault(n => n.Name == parts[0].Trim());
            if (variable == null)
            {
                findings.Add(new ExpressionDiagnostic(offset, parts[0].Length, $"'{parts[0].Trim()}' is no known variable here.", DiagnosticSeverity.Warning));
                return;
            }

            var current = variable.Type;
            offset += parts[0].Length + 1;
            for (int p = 1; p < parts.Length; p++)
            {
                var name = parts[p].Trim();
                var member = current.Member(name);
                if (member == null)
                {
                    if (current.HasKnownMembers)
                    {
                        findings.Add(new ExpressionDiagnostic(offset, parts[p].Length,
                            name.Length == 0 ? "A member name is missing after the dot." : $"{current.Name} has no member '{name}'.",
                            DiagnosticSeverity.Warning));
                    }

                    return;
                }

                current = member.Type;
                offset += parts[p].Length + 1;
            }
        }

        private static bool IsPathChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '.' or '#';

        private static bool InQuotes(string text, int start, int end)
        {
            bool quoted = false;
            for (int i = start; i < end; i++)
            {
                if (text[i] == '"' && (i == 0 || text[i - 1] != '\\'))
                {
                    quoted = !quoted;
                }
            }

            return quoted;
        }

        /// <summary>
        /// Finds the '{' of the placeholder the position is in, or -1 (outside, or in an escaped "{{")
        /// </summary>
        private static int OpenPlaceholder(string text, int position)
        {
            int open = -1;
            int depth = 0;
            bool quoted = false;
            for (int i = 0; i < position; i++)
            {
                char c = text[i];
                if (open < 0)
                {
                    // "{{" and "}}" are literal braces
                    if ((c == '{' || c == '}') && i + 1 < position && text[i + 1] == c)
                    {
                        i++;
                    }
                    else if (c == '{')
                    {
                        open = i;
                        depth = 0;
                        quoted = false;
                    }
                }
                else if (c == '"' && text[i - 1] != '\\')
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
                        open = -1;
                    }
                    else
                    {
                        depth--;
                    }
                }
            }

            return open;
        }

        private static int ClosingBrace(string text, int start)
        {
            bool quoted = false;
            int depth = 0;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"' && text[i - 1] != '\\')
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

        private static int FormatSeparator(string text, int start, int end)
        {
            bool quoted = false;
            for (int i = start; i < end; i++)
            {
                char c = text[i];
                if (c == '"' && text[i - 1] != '\\')
                {
                    quoted = !quoted;
                }
                else if (!quoted && c == ':')
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
