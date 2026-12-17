using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Layout;
using ITVComponents.Reporting.Model;

namespace ITVComponents.Reporting.Design
{
    /// <summary>
    /// Lays out a report for the preview of the designer, with its sample data
    /// </summary>
    public static class ReportPreview
    {
        private static readonly Regex IsoDate = new(@"^\d{4}-\d{2}-\d{2}([T ]\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})?)?$", RegexOptions.Compiled);

        /// <summary>
        /// Lays out a report with its sample data
        /// </summary>
        /// <param name="report">the report</param>
        /// <param name="context">the execution context. Without a text measurement it measures approximately
        /// (<see cref="ApproximateTextMeasurer"/>)</param>
        /// <returns>the layout</returns>
        /// <exception cref="ReportExecutionException">the sample data or the report cannot be executed</exception>
        public static async Task<ReportPreviewResult> CreateAsync(ReportDefinition report, ReportExecutionContext context)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            ApplySampleData(report, context);
            bool approximate = false;
            if (context.TextMeasurer == null)
            {
                context.TextMeasurer = new ApproximateTextMeasurer();
                approximate = true;
            }

            var layout = await new ReportLayoutEngine().LayoutAsync(report, context).ConfigureAwait(false);
            return new ReportPreviewResult(layout, approximate);
        }

        /// <summary>
        /// Puts the sample data of the report into the parameters of the context (a parameter of the same name is replaced)
        /// </summary>
        /// <exception cref="ReportExecutionException">the sample data is not a JSON object</exception>
        public static void ApplySampleData(ReportDefinition report, ReportExecutionContext context)
        {
            if (report.SampleData is not { } data || data.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                return;
            }

            if (data.ValueKind != JsonValueKind.Object)
            {
                throw new ReportExecutionException($"The sample data must be a JSON object (its properties become the parameters of the report), not {data.ValueKind}.");
            }

            foreach (var property in data.EnumerateObject())
            {
                context.Parameters[property.Name] = FromJson(property.Value);
            }
        }

        /// <summary>
        /// Converts JSON to what the expressions can read: objects become dictionaries, arrays lists, numbers long or decimal,
        /// texts in ISO date format DateTime
        /// </summary>
        public static object FromJson(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    var retVal = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (var property in value.EnumerateObject())
                    {
                        retVal[property.Name] = FromJson(property.Value);
                    }

                    return retVal;
                case JsonValueKind.Array:
                    return value.EnumerateArray().Select(FromJson).ToList();
                case JsonValueKind.String:
                    var text = value.GetString();
                    return IsoDate.IsMatch(text) && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)
                        ? date
                        : text;
                case JsonValueKind.Number:
                    return value.TryGetInt64(out var whole) ? whole : value.TryGetDecimal(out var number) ? number : value.GetDouble();
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                default:
                    return null;
            }
        }
    }

    /// <summary>
    /// A laid out report for the preview
    /// </summary>
    /// <param name="Layout">the layout; texts carry their lines (<see cref="TextPrimitive.Lines"/>)</param>
    /// <param name="ApproximateMeasurement">whether texts were measured approximately (line breaks may differ from the output)</param>
    public sealed record ReportPreviewResult(LayoutDocument Layout, bool ApproximateMeasurement);
}
