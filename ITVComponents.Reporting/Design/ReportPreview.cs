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
using Color = System.Drawing.Color;

namespace ITVComponents.Reporting.Design
{
    /// <summary>
    /// Lays out a report for the preview of the designer: with its sample data, and with the lines of every text as the output
    /// draws them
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
        /// <returns>the layout and the lines of its texts</returns>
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
            var breaker = context.TextMeasurer as ITextLineBreaker;
            if (breaker == null)
            {
                // the measurement cannot tell its line breaks: they are guessed
                breaker = new ApproximateTextMeasurer();
                approximate = true;
            }

            var texts = new Dictionary<TextPrimitive, PreviewText>(ReferenceEqualityComparer.Instance);
            foreach (var text in layout.Pages.SelectMany(n => n.Primitives).OfType<TextPrimitive>())
            {
                texts[text] = ArrangeText(text, context.TextMeasurer, breaker);
            }

            return new ReportPreviewResult(layout, texts, approximate);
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

        /// <summary>
        /// Breaks a text into its lines and places them like SimpleReporting draws them: the first base line one font size below
        /// the top, the lines one font size (or the line height) apart, a box that holds only one line is not wrapped
        /// </summary>
        public static PreviewText ArrangeText(TextPrimitive text, ITextMeasurer measurer, ITextLineBreaker breaker)
        {
            var font = text.Font ?? new FontSpec();
            float size = font.Size * ApproximateTextMeasurer.PointToMm;
            var measured = measurer.Measure(text.Text ?? string.Empty, font, text.Width, text.LineHeight);
            bool wrap = measured.Height >= 2 * size - 0.01F;
            var lines = breaker.WrapLines(text.Text ?? string.Empty, font, wrap ? text.Width : 0);
            float top = text.VerticalAlignment switch
            {
                VerticalTextAlignment.Middle => text.Y + (text.Height - measured.Height) / 2,
                VerticalTextAlignment.Bottom => text.Y + text.Height - measured.Height,
                _ => text.Y
            };
            float step = text.LineHeight > 0 ? text.LineHeight : size;
            float x = text.HorizontalAlignment switch
            {
                HorizontalTextAlignment.Center => text.X + text.Width / 2,
                HorizontalTextAlignment.Right => text.X + text.Width,
                _ => text.X
            };
            return new PreviewText(font, size, text.Color, text.HorizontalAlignment, x,
                lines.Select((line, i) => new PreviewLine(line, top + size + i * step)).ToList());
        }
    }

    /// <summary>
    /// A laid out report for the preview
    /// </summary>
    /// <param name="Layout">the layout</param>
    /// <param name="Texts">the lines of every text of the layout</param>
    /// <param name="ApproximateMeasurement">whether texts were measured approximately (line breaks may differ from the output)</param>
    public sealed record ReportPreviewResult(LayoutDocument Layout, IReadOnlyDictionary<TextPrimitive, PreviewText> Texts, bool ApproximateMeasurement);

    /// <summary>
    /// A text of the preview, broken into lines
    /// </summary>
    /// <param name="Font">the font</param>
    /// <param name="Size">the font size in mm</param>
    /// <param name="Color">the color, null for black</param>
    /// <param name="Alignment">the horizontal alignment of the lines at <paramref name="X"/></param>
    /// <param name="X">where the lines start (left), are centered (center) or end (right)</param>
    /// <param name="Lines">the lines with their base lines</param>
    public sealed record PreviewText(FontSpec Font, float Size, Color? Color, HorizontalTextAlignment Alignment, float X, IReadOnlyList<PreviewLine> Lines);

    /// <summary>
    /// A line of a preview text
    /// </summary>
    /// <param name="Text">the text of the line</param>
    /// <param name="Baseline">the base line in mm from the top of the page</param>
    public readonly record struct PreviewLine(string Text, float Baseline);
}
