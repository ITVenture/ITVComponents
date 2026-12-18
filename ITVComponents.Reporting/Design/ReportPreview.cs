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
        /// Runs a data source of the report the way the preview would at its place, with the sample data as parameters, and
        /// gives its data as sample data. Arguments that refer to loops or other data sources cannot be evaluated here
        /// </summary>
        /// <param name="report">the report</param>
        /// <param name="source">the data source</param>
        /// <param name="context">the execution context (services of the host)</param>
        /// <param name="maxItems">the most items kept of a list</param>
        /// <returns>the data as JSON</returns>
        /// <exception cref="ReportExecutionException">the source could not load its data</exception>
        public static async Task<JsonElement> LoadSampleAsync(ReportDefinition report, Model.Elements.DataSourceElement source, ReportExecutionContext context, int maxItems = 20)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            ApplySampleData(report, context);
            var flow = new FlowContext(context, new ReportScope(context.Parameters), 1F, new FlowOutput());
            object data;
            try
            {
                data = await source.LoadForDesignAsync(flow).ConfigureAwait(false);
            }
            catch (ReportExecutionException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var what = string.IsNullOrEmpty(source.Name) ? source.GetType().Name : $"{source.GetType().Name} '{source.Name}'";
                throw new ReportExecutionException($"{what} could not load its data: {ex.Message}", ex);
            }

            return SampleJson.From(data, maxItems);
        }

        /// <summary>
        /// Gets whether the sample data has an entry of the given name
        /// </summary>
        public static bool HasSampleValue(JsonElement? sampleData, string name)
        {
            return sampleData is { ValueKind: JsonValueKind.Object } data && !string.IsNullOrWhiteSpace(name) && data.TryGetProperty(name.Trim(), out _);
        }

        /// <summary>
        /// Gets sample data with one entry set, replaced or (with a null value) removed; the other entries stay
        /// </summary>
        /// <param name="sampleData">the sample data now; null or no object for none</param>
        /// <param name="name">the name of the entry</param>
        /// <param name="value">the value; null removes the entry</param>
        /// <returns>the new sample data; null when it is empty</returns>
        public static JsonElement? WithSampleValue(JsonElement? sampleData, string name, JsonElement? value)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("The sample data entry needs a name.", nameof(name));
            }

            name = name.Trim();
            using var buffer = new System.IO.MemoryStream();
            int count = 0;
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                if (sampleData is { ValueKind: JsonValueKind.Object } data)
                {
                    foreach (var property in data.EnumerateObject())
                    {
                        if (property.Name != name)
                        {
                            property.WriteTo(writer);
                            count++;
                        }
                    }
                }

                if (value is { ValueKind: not JsonValueKind.Undefined } newValue)
                {
                    writer.WritePropertyName(name);
                    newValue.WriteTo(writer);
                    count++;
                }

                writer.WriteEndObject();
            }

            if (count == 0)
            {
                return null;
            }

            using var document = JsonDocument.Parse(buffer.ToArray());
            return document.RootElement.Clone();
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
