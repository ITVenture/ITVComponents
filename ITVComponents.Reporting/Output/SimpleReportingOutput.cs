using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.Logging;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Layout;
using ITVComponents.Reporting.Model;
using ITVComponents.SimpleReporting;
using FontStyle = ITVComponents.SimpleReporting.FontStyle;
using StringAlignment = ITVComponents.SimpleReporting.StringAlignment;

namespace ITVComponents.Reporting.Output
{
    /// <summary>
    /// Draws reports into a SimpleReporting document (e.g. the PDF generator)
    /// </summary>
    public static class SimpleReportingOutput
    {
        /// <summary>
        /// Lays out a report and draws it into a document. The document is initialized here and not flushed:
        /// the caller flushes (and so decides when the output is written)
        /// </summary>
        /// <param name="report">the report</param>
        /// <param name="context">the execution context; without a text measurement it measures with the document</param>
        /// <param name="document">the document to draw into</param>
        /// <returns>the layout that was drawn (with its warnings)</returns>
        public static async Task<LayoutDocument> RenderAsync(ReportDefinition report, ReportExecutionContext context, IDocument document)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            AddLayers(document, report.Layers);
            document.InitializeDocument();
            context.TextMeasurer ??= new DocumentTextMeasurer(document);
            var layout = await new ReportLayoutEngine().LayoutAsync(report, context).ConfigureAwait(false);
            Draw(layout, document, false);
            return layout;
        }

        /// <summary>
        /// Draws a laid out document into a fresh document: adds its layers, initializes the document and draws every page.
        /// The same layout can be drawn into several documents (e.g. a PDF and a printer) without laying the report out again.
        /// The document is not flushed: the caller flushes
        /// </summary>
        /// <param name="layout">the layout, from <see cref="ReportLayoutEngine"/> or read with <see cref="Serialization.LayoutMarkup"/></param>
        /// <param name="document">the document to draw into</param>
        public static void Render(LayoutDocument layout, IDocument document)
        {
            if (layout == null)
            {
                throw new ArgumentNullException(nameof(layout));
            }

            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            AddLayers(document, layout.Layers);
            Draw(layout, document);
        }

        /// <summary>
        /// Adds the layers of a report to a document, before it is initialized. Layers the document already has are left as
        /// they are
        /// </summary>
        /// <param name="document">the document</param>
        /// <param name="layers">the layers</param>
        public static void AddLayers(IDocument document, IEnumerable<LayerDefinition> layers)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            var existing = new HashSet<string>(document is BaseDocumentPrinter printer
                ? printer.Layers.Select(n => n.LayerName)
                : Enumerable.Empty<string>(), StringComparer.Ordinal);
            foreach (var layer in layers ?? Enumerable.Empty<LayerDefinition>())
            {
                if (layer == null || string.IsNullOrWhiteSpace(layer.Name))
                {
                    LogEnvironment.LogDebugEvent("Report output: a layer without a name is left out.", LogSeverity.Warning);
                    continue;
                }

                if (!existing.Add(layer.Name))
                {
                    LogEnvironment.LogDebugEvent($"Report output: the document already has the layer '{layer.Name}'; it is kept as it is.", LogSeverity.Report);
                    continue;
                }

                document.AddLayer(new Layer(layer.Name)
                {
                    Location = layer.InFront ? LayerLocation.Front : LayerLocation.Back,
                    Show = layer.Show,
                    Print = layer.Print
                });
            }
        }

        /// <summary>
        /// Draws a laid out document. Its layers must already be added to the document (<see cref="AddLayers"/>,
        /// or use <see cref="Render"/>)
        /// </summary>
        /// <param name="layout">the layout</param>
        /// <param name="document">the document to draw into</param>
        /// <param name="initialize">whether to initialize the document first (otherwise it must be initialized and on its first page)</param>
        public static void Draw(LayoutDocument layout, IDocument document, bool initialize = true)
        {
            if (initialize)
            {
                document.InitializeDocument();
            }

            for (int i = 0; i < layout.Pages.Count; i++)
            {
                if (i != 0)
                {
                    document.NextPage();
                }

                var page = layout.Pages[i];
                SetPageSize(document, page);
                foreach (var primitive in page.Primitives)
                {
                    DrawPrimitive(document, primitive);
                }
            }
        }

        /// <summary>
        /// Converts mm to the unit of SimpleReporting (1/100 inch)
        /// </summary>
        public static float ToUnits(float mm) => mm * 100F / 25.4F;

        /// <summary>
        /// Converts the unit of SimpleReporting (1/100 inch) to mm
        /// </summary>
        public static float ToMm(float units) => units * 25.4F / 100F;

        private static RectangleF Rect(LayoutPrimitive primitive)
        {
            return new RectangleF(ToUnits(primitive.X), ToUnits(primitive.Y), ToUnits(primitive.Width), ToUnits(primitive.Height));
        }

        private static void SetPageSize(IDocument document, LayoutPage page)
        {
            var size = new RectangleF(0, 0, ToUnits(page.Width), ToUnits(page.Height));
            if (document is BaseDocumentPrinter printer)
            {
                // the orientation first: setting the rectangle turns it to match the orientation
                printer.Landscape = size.Width > size.Height;
                printer.PageRectangle = size;
                printer.ContentArea = size;
            }
            else
            {
                LogEnvironment.LogEvent($"Report output: the document {document.GetType().FullName} cannot change its page size; page {page.Number} keeps its size instead of {page.Width} x {page.Height} mm.", LogSeverity.Warning);
            }
        }

        private static void DrawPrimitive(IDocument document, LayoutPrimitive primitive)
        {
            var layer = string.IsNullOrEmpty(primitive.Layer) ? null : primitive.Layer;
            switch (primitive)
            {
                case TextPrimitive text:
                    DrawText(document, text, layer);
                    break;
                case ImagePrimitive image:
                    document.DrawImage(image.Data, Rect(image), layer);
                    break;
                case LinePrimitive line:
                    document.DrawLine(new PointF(ToUnits(line.X), ToUnits(line.Y)),
                        new PointF(ToUnits(line.X + line.Width), ToUnits(line.Y + line.Height)), line.Color ?? Color.Black, layer);
                    break;
                case FramePrimitive frame:
                    document.DrawFrame(Rect(frame), frame.LineColor, frame.FillColor, layer);
                    break;
                default:
                    throw new NotSupportedException($"The output cannot draw a {primitive.GetType().Name}.");
            }
        }

        private static void DrawText(IDocument document, TextPrimitive text, string layer)
        {
            var font = text.Font ?? new FontSpec();
            if (text.Lines == null || text.Lines.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(text.Text))
                {
                    // a primitive without lines (built by hand): SimpleReporting breaks it itself
                    document.WriteText(text.Text, font.Family, font.Size, font.ToFontStyle(), Rect(text),
                        Horizontal(text.HorizontalAlignment), StringAlignment.Near, ToUnits(text.LineHeight), 0F,
                        text.Color ?? Color.Black, true, layer);
                }

                return;
            }

            // line by line, as the layout broke them: SimpleReporting puts the base line one font size below the top of the box
            float ascent = font.Size * TextMeasurement.PointToMm;
            float lineHeight = text.LineHeight > 0 ? text.LineHeight : ascent;
            foreach (var line in text.Lines)
            {
                if (string.IsNullOrWhiteSpace(line.Text))
                {
                    continue;
                }

                var box = new RectangleF(ToUnits(text.X), ToUnits(text.Y + line.Baseline - ascent), ToUnits(text.Width), ToUnits(lineHeight));
                document.WriteText(line.Text, font.Family, font.Size, font.ToFontStyle(), box,
                    Horizontal(text.HorizontalAlignment), StringAlignment.Near, 0F, 0F, text.Color ?? Color.Black, true, layer);
            }
        }

        private static StringAlignment Horizontal(HorizontalTextAlignment alignment) => alignment switch
        {
            HorizontalTextAlignment.Center => StringAlignment.Center,
            HorizontalTextAlignment.Right => StringAlignment.Far,
            _ => StringAlignment.Near
        };

    }

    /// <summary>
    /// Measures text with a SimpleReporting document, the way it draws it
    /// </summary>
    public sealed class DocumentTextMeasurer : ITextMeasurer
    {
        /// <summary>
        /// The part of the box width SimpleReporting does not use for text when it draws (1/100 inch)
        /// </summary>
        private const float TextInset = 10F;

        private readonly IDocument document;

        /// <summary>
        /// Initializes a new instance
        /// </summary>
        /// <param name="document">the document whose measurement is used (initialized)</param>
        public DocumentTextMeasurer(IDocument document)
        {
            this.document = document ?? throw new ArgumentNullException(nameof(document));
        }

        private readonly Dictionary<(string Family, float Size, FontStyle Style), float> lineHeights = new();

        /// <inheritdoc />
        public float MeasureWidth(string line, FontSpec font)
        {
            if (string.IsNullOrEmpty(line))
            {
                return 0;
            }

            // SimpleReporting keeps part of the box free when it draws a text: a line fits when it fits with that part
            var size = document.MeasureText(line, font.Family, font.Size, font.ToFontStyle(), SizeF.Empty, StringAlignment.Near, StringAlignment.Near);
            return SimpleReportingOutput.ToMm(size.Width + TextInset);
        }

        /// <inheritdoc />
        public float LineHeight(FontSpec font)
        {
            var key = (font.Family, font.Size, font.ToFontStyle());
            if (!lineHeights.TryGetValue(key, out var retVal))
            {
                var size = document.MeasureText("Xg", font.Family, font.Size, font.ToFontStyle(), SizeF.Empty, StringAlignment.Near, StringAlignment.Near);
                retVal = SimpleReportingOutput.ToMm(size.Height);
                lineHeights[key] = retVal;
            }

            return retVal;
        }
    }
}
