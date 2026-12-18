using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using ITVComponents.Helpers;
using ITVComponents.Logging;

namespace ITVComponents.EFRepo.ExtensionFields
{
    /// <summary>
    /// Reads extension field values in LINQ queries: <c>db.Customers.Where(c =&gt; ExtensionFieldFunctions.Number(c.CustomFields, "Discount") &gt; 5)</c>.
    /// The column holds a flat JSON object with text values in invariant notation
    /// (<c>{"Color":"blue","Discount":"7.5","Tags":"[\"a\",\"b\"]"}</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Translated to SQL for PostgreSQL and SQL Server when the context registers them
    /// (<see cref="ExtensionFieldModelBuilderExtensions.UseExtensionFieldFunctions(Microsoft.EntityFrameworkCore.ModelBuilder, string)"/>);
    /// in memory (InMemory provider, LINQ to objects, final projection) they run as written here, with the same answers.
    /// </para>
    /// <para>
    /// A value that does not fit the asked type reads as null instead of failing the whole query: one record written by
    /// hand must not break a report. PostgreSQL needs version 16 or later (<c>pg_input_is_valid</c>).
    /// </para>
    /// </remarks>
    public static class ExtensionFieldFunctions
    {
        internal const NumberStyles NumberStyle = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint
                                                  | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;

        /// <summary>The value as text, or null when the field is not set.</summary>
        /// <param name="json">the column with the values</param>
        /// <param name="name">the field</param>
        public static string Text(string json, string name) => Read(json, name);

        /// <summary>The value as number, or null when not set or no number.</summary>
        /// <param name="json">the column with the values</param>
        /// <param name="name">the field</param>
        public static decimal? Number(string json, string name)
            => decimal.TryParse(Read(json, name), NumberStyle, CultureInfo.InvariantCulture, out var retVal) ? retVal : null;

        /// <summary>The value as yes/no, or null when not set or neither <c>true</c> nor <c>false</c>.</summary>
        /// <param name="json">the column with the values</param>
        /// <param name="name">the field</param>
        public static bool? Boolean(string json, string name)
            => bool.TryParse(Read(json, name), out var retVal) ? retVal : null;

        /// <summary>The value as date (and time), or null when not set or no ISO date. Dates read as midnight.</summary>
        /// <param name="json">the column with the values</param>
        /// <param name="name">the field</param>
        public static DateTime? Date(string json, string name)
            => DateTime.TryParseExact(Read(json, name), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var retVal) ? retVal : null;

        /// <summary>
        /// Whether a multi choice field holds <paramref name="value"/>. False when the field is not set or holds no list.
        /// </summary>
        /// <remarks>On SQL Server the comparison follows the column's collation (usually case-insensitive).</remarks>
        /// <param name="json">the column with the values</param>
        /// <param name="name">the field</param>
        /// <param name="value">the choice</param>
        public static bool HasChoice(string json, string name, string value)
        {
            var raw = Read(json, name);
            if (string.IsNullOrWhiteSpace(raw) || value == null)
            {
                return false;
            }

            try
            {
                using var doc = JsonDocument.Parse(raw);
                return doc.RootElement.ValueKind == JsonValueKind.Array
                       && doc.RootElement.EnumerateArray().Any(n => n.ValueKind == JsonValueKind.String && n.GetString() == value);
            }
            catch (JsonException ex)
            {
                LogEnvironment.LogDebugEvent($"Extension field {name} holds no JSON list: {ex.Message}", LogSeverity.Report);
                return false;
            }
        }

        /// <summary>
        /// All values as one text, without the field names (<c>["blue", "7.5"]</c>), to search in all fields at once:
        /// <c>EF.Functions.ILike(ExtensionFieldFunctions.ValuesText(c.CustomFields), "%blue%")</c>. PostgreSQL and in
        /// memory only; SQL Server refuses it while translating.
        /// </summary>
        /// <param name="json">the column with the values</param>
        public static string ValuesText(string json)
        {
            var values = Parse(json);
            return values == null ? null : JsonSerializer.Serialize(values.Values.ToList());
        }

        private static readonly string[] DateFormats =
        {
            "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.FFFFFFF", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm:ss"
        };

        private static string Read(string json, string name)
        {
            if (name == null)
            {
                return null;
            }

            var values = Parse(json);
            return values != null && values.TryGetValue(name, out var retVal) ? retVal : null;
        }

        private static Dictionary<string, string> Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }

                var retVal = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    // like jsonb_extract_path_text: strings unquoted, null as null, everything else as its JSON text
                    retVal[property.Name] = property.Value.ValueKind switch
                    {
                        JsonValueKind.Null => null,
                        JsonValueKind.String => property.Value.GetString(),
                        _ => property.Value.GetRawText()
                    };
                }

                return retVal;
            }
            catch (JsonException ex)
            {
                // the same answer the SQL gives for a broken column: no values. Logged, so it can be found.
                LogEnvironment.LogEvent($"Extension field values are no valid JSON: {ex.OutlineException()}", LogSeverity.Warning);
                return null;
            }
        }
    }
}
