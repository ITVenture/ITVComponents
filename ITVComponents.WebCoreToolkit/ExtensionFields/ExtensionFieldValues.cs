using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using ITVComponents.Helpers;
using ITVComponents.Logging;

namespace ITVComponents.WebCoreToolkit.ExtensionFields
{
    /// <summary>
    /// The values of the extension fields of one entity: a flat JSON object with text values in invariant notation
    /// (<c>{"color":"blue","birthday":"1980-05-01","tags":"[\"a\",\"b\"]"}</c>), exactly as
    /// <c>DeclaredFieldsForm.TryGetInvariantResult</c> delivers them. The query functions
    /// (<c>ITVComponents.EFRepo.ExtensionFields.ExtensionFieldFunctions</c>) read this shape.
    /// </summary>
    public static class ExtensionFieldValues
    {
        /// <summary>
        /// Reads the values. Empty for no text; null when the text is no such object (logged as warning).
        /// </summary>
        public static Dictionary<string, string> TryParse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    LogEnvironment.LogEvent($"Extension field values are JSON {doc.RootElement.ValueKind}, not an object.", LogSeverity.Warning);
                    return null;
                }

                var retVal = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    retVal[property.Name] = property.Value.ValueKind switch
                    {
                        JsonValueKind.Null or JsonValueKind.Undefined => null,
                        JsonValueKind.String => property.Value.GetString(),
                        // tolerated for hand-written data: numbers and booleans as their JSON text, lists and objects too
                        _ => property.Value.GetRawText()
                    };
                }

                return retVal;
            }
            catch (JsonException ex)
            {
                LogEnvironment.LogEvent($"Extension field values are no valid JSON: {ex.OutlineException()}", LogSeverity.Warning);
                return null;
            }
        }

        /// <summary>Writes the values; empty and null values are left out, no values give null.</summary>
        public static string ToJson(IEnumerable<KeyValuePair<string, string>> values)
        {
            ArgumentNullException.ThrowIfNull(values);
            var kept = values.Where(n => !string.IsNullOrEmpty(n.Value))
                .ToDictionary(n => n.Key, n => n.Value, StringComparer.Ordinal);
            return kept.Count == 0 ? null : JsonSerializer.Serialize(kept);
        }

        /// <summary>The invariant text of a value, as the form writes it (null for null).</summary>
        public static string Format(object value, ExtensionFieldKind kind)
        {
            return value switch
            {
                null => null,
                bool b => b ? "true" : "false",
                DateTime d when kind == ExtensionFieldKind.Date => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                IEnumerable<string> list when kind == ExtensionFieldKind.MultiChoice => JsonSerializer.Serialize(list.ToList()),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString()
            };
        }

        /// <summary>Reads a number written invariant (sign and decimal point, no thousands separator or exponent, as the SQL reads it); null for no or an unreadable value.</summary>
        public static decimal? AsNumber(string value)
            => decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                CultureInfo.InvariantCulture, out var d) ? d : null;

        /// <summary>Reads <c>true</c> / <c>false</c> (case-insensitive); null otherwise.</summary>
        public static bool? AsBoolean(string value)
            => bool.TryParse(value, out var b) ? b : null;

        /// <summary>Reads a date or date and time written invariant (ISO); null otherwise.</summary>
        public static DateTime? AsDateTime(string value)
            => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        /// <summary>Reads the JSON list of a multi choice; empty for no or an unreadable value.</summary>
        public static IReadOnlyList<string> AsList(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return Array.Empty<string>();
            }

            try
            {
                return JsonSerializer.Deserialize<List<string>>(value) ?? new List<string>();
            }
            catch (JsonException ex)
            {
                LogEnvironment.LogEvent($"Multi choice value '{value}' is no JSON list of texts: {ex.Message}", LogSeverity.Warning);
                return Array.Empty<string>();
            }
        }
    }
}
