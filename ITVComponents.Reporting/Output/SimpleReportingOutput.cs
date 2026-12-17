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
using ITVComponents.SimpleReporting.Helpers;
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

            foreach (var layer in report.Layers ?? Enumerable.Empty<LayerDefinition>())
            {
                document.AddLayer(new Layer(layer.Name)
                {
                    Location = layer.InFront ? LayerLocation.Front : LayerLocation.Back,
                    Show = layer.Show,
                    Print = layer.Print
                });
            }

            document.InitializeDocument();
            context.TextMeasurer ??= new DocumentTextMeasurer(document);
            var layout = await new ReportLayoutEngine().LayoutAsync(report, context).ConfigureAwait(false);
            Draw(layout, document, false);
            return layout;
        }

        /// <summary>
        /// Draws a laid out document. Its layers must already be added to the document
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
                    var font = text.Font ?? new FontSpec();
                    document.WriteText(text.Text, font.Family, font.Size, font.ToFontStyle(), Rect(text),
                        Horizontal(text.HorizontalAlignment), Vertical(text.VerticalAlignment), ToUnits(text.LineHeight), 0F,
                        text.Color ?? Color.Black, true, layer);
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

        private static StringAlignment Horizontal(HorizontalTextAlignment alignment) => alignment switch
        {
            HorizontalTextAlignment.Center => StringAlignment.Center,
            HorizontalTextAlignment.Right => StringAlignment.Far,
            _ => StringAlignment.Near
        };

        private static StringAlignment Vertical(VerticalTextAlignment alignment) => alignment switch
        {
            VerticalTextAlignment.Middle => StringAlignment.Center,
            VerticalTextAlignment.Bottom => StringAlignment.Far,
            _ => StringAlignment.Near
        };
    }

    /// <summary>
    /// Measures text with a SimpleReporting document, the way it draws it
    /// </summary>
    public sealed class DocumentTextMeasurer : ITextMeasurer, ITextLineBreaker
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

        /// <inheritdoc />
        public (float Width, float Height) Measure(string text, FontSpec font, float maxWidth, float lineHeight)
        {
            float width = maxWidth > 0 ? Math.Max(SimpleReportingOutput.ToUnits(maxWidth) - TextInset, 1F) : 0F;
            var size = document.MeasureText(text, font.Family, font.Size, font.ToFontStyle(), new SizeF(width, 0),
                StringAlignment.Near, StringAlignment.Near, SimpleReportingOutput.ToUnits(lineHeight));
            return (SimpleReportingOutput.ToMm(size.Width + TextInset), SimpleReportingOutput.ToMm(size.Height));
        }

        /// <inheritdoc />
        public IList<string> WrapLines(string text, FontSpec font, float maxWidth)
        {
            // the same line breaking and width as the measurement above (SimpleReporting breaks with TextLayout as well)
            double width = maxWidth > 0 ? Math.Max(SimpleReportingOutput.ToUnits(maxWidth) - TextInset, 1F) : 0;
            return TextLayout.WrapLines(text ?? string.Empty, width,
                n => document.MeasureText(n, font.Family, font.Size, font.ToFontStyle(), SizeF.Empty, StringAlignment.Near, StringAlignment.Near).Width);
        }
    }
}
