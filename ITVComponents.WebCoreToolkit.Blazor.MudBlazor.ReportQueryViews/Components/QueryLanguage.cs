using System.Text.RegularExpressions;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportQueryViews.Components;

/// <summary>
/// Guesses the highlighting of a query text
/// </summary>
internal static partial class QueryLanguage
{
    /// <summary>
    /// Gets "sql" for a text that starts like SQL (SELECT, WITH, EXEC, ...), otherwise "csharp"
    /// </summary>
    public static string Guess(string? text)
    {
        return !string.IsNullOrWhiteSpace(text) && SqlStart().IsMatch(text) ? "sql" : "csharp";
    }

    [GeneratedRegex(@"^\s*(--[^\n]*\n\s*)*(select|with|exec|execute|declare)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SqlStart();
}
