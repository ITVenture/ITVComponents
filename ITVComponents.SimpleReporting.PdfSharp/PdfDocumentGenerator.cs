using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using ITVComponents.SimpleReporting.Config;
using ITVComponents.SimpleReporting.Helpers;
using ITVComponents.SimpleReporting.Objects;
using ITVComponents.SimpleReporting.PdfSharp.Fonts;
using ITVComponents.SimpleReporting.PdfSharp.Internal;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.UniversalAccessibility;
using Image = ITVComponents.SimpleReporting.Objects.Image;

namespace ITVComponents.SimpleReporting.PdfSharp
{
    /// <summary>
    /// Generates pdf documents using PDFsharp
    /// </summary>
    public class PdfDocumentGenerator : BaseDocumentPrinter
    {
        private const decimal PointsPerInch = 72;

        private const decimal GdiUnitsPerInch = 100;

        private const double A4Width = 595;

        private const double A4Height = 842;

        private static readonly decimal pdf2Gdi = GdiUnitsPerInch / PointsPerInch;

        private static readonly decimal gdi2Pdf = PointsPerInch / GdiUnitsPerInch;

        private readonly List<PdfLayerHelper> layers = new List<PdfLayerHelper>();

        private readonly Dictionary<string, XFont> fonts = new Dictionary<string, XFont>();

        private readonly List<IDisposable> documentResources = new List<IDisposable>();

        private OptionalContentRegistry optionalContent;

        private StructureBuilder structure;

        private bool ownsTargetStream;

        private bool fontsInitialized;

        private bool transparentTextMovedLogged;

        private XGraphics measureContext;

        private static bool agplWarningLogged;

        public PdfDocumentGenerator()
        {
            Configuration = new DocumentConfiguration("MainConfig", MinimumConfigurationRequirements, new[]
            {
                "TargetFile",
                "TargetStream",
                "UsePdfA",
                "ColorProfile",
                "AdditionalFontDirectories",
                "LicenseKey"
            }, new[]
            {
                typeof(string),
                typeof(Stream),
                typeof(bool),
                typeof(string),
                typeof(string[]),
                typeof(string)
            });

            Configuration.SetValue("PageRectangle", TranslateToDrawing(new XRect(0, 0, A4Width, A4Height)));
            Configuration.SetValue("ContentArea", new RectangleF(10, 10, PageRectangle.Width - 20, PageRectangle.Height - 50));
            Configuration.SetValue("Landscape", false);
        }

        /// <summary>
        /// Gets or sets additional directories containing TrueType/OpenType fonts. Must be set before the first text is drawn or measured
        /// </summary>
        public string[] AdditionalFontDirectories
        {
            get { return Configuration.GetValue<string[]>("AdditionalFontDirectories"); }
            set { Configuration.SetValue<string[]>("AdditionalFontDirectories", value); }
        }

        public string TargetFile
        {
            get { return Configuration.GetValue<string>("TargetFile"); }
            set { Configuration.SetValue<string>("TargetFile", value); }
        }

        /// <summary>
        /// Gets or sets the target stream. A stream that is provided by the caller is flushed but not closed
        /// </summary>
        public Stream TargetStream
        {
            get { return Configuration.GetValue<Stream>("TargetStream"); }
            set { Configuration.SetValue<Stream>("TargetStream", value); }
        }

        public bool UsePdfA
        {
            get { return Configuration.GetValue<bool>("UsePdfA"); }
            set { Configuration.SetValue<bool>("UsePdfA", value); }
        }

        /// <summary>
        /// Gets or sets the color profile. Kept for configuration compatibility with the iTextSharp generator; PDFsharp uses its built-in sRGB profile for PDF/A
        /// </summary>
        public string ColorProfile
        {
            get { return Configuration.GetValue<string>("ColorProfile"); }
            set { Configuration.SetValue<string>("ColorProfile", value); }
        }

        /// <summary>
        /// Gets or sets the PDFsharp license key (base64) that is loaded before the document is created.
        /// When no key is configured, PDFsharp runs under the AGPL license and a warning is logged
        /// </summary>
        public string LicenseKey
        {
            get { return Configuration.GetValue<string>("LicenseKey"); }
            set { Configuration.SetValue<string>("LicenseKey", value); }
        }

        public sealed override DocumentConfiguration Configuration { get; }

        /// <summary>
        /// Gets the pdf-document that is currently generated
        /// </summary>
        protected PdfDocument Document { get; private set; }

        /// <summary>
        /// Gets the layer definitions of the current document
        /// </summary>
        protected List<PdfLayerHelper> PdfLayers => layers;

        /// <summary>
        /// Gets a value indicating whether adding pages is supported by this Printer
        /// </summary>
        protected override bool AllowAddingPages => true;

        /// <summary>
        /// Gets a value indicating whether Block-Move operations are supported by this Printer
        /// </summary>
        protected override bool AllowBlockMoveOperations => true;

        protected override DocumentConfiguration GetPageConfiguration(DocumentConfiguration baseConfig)
        {
            return new DocumentConfiguration($"Page{CurrentPage + 1}", baseConfig, Configuration, new string[] { }, new Type[] { });
        }

        protected override void WritePages(Page[] pages)
        {
            for (int i = 0; i < pages.Length; i++)
            {
                var page = pages[i];
                var target = GetTargetPage(i, page);
                var objects = page.GetObjects().ToArray();
                var under = objects.Where(n => !IsForeground(n)).ToArray();
                var over = objects.Where(IsForeground).ToArray();
                if (under.Length != 0)
                {
                    DrawObjects(target, under, XGraphicsPdfPageOptions.Prepend);
                }

                if (over.Length != 0)
                {
                    DrawObjects(target, over, XGraphicsPdfPageOptions.Append);
                }
            }
        }

        protected override void PrepareDocument()
        {
            layers.Clear();
            transparentTextMovedLogged = false;
            EnsureLicense();
            InitializeFontFactory();
            fontsInitialized = true;
            Document = CreateDocument();
            // opened after the document was created, so a failing license check does not leave a locked, empty target file behind
            OpenTargetStream();
            structure = null;
            if (UsePdfA)
            {
                Document.SetPdfA();
                // PDFsharp requires every drawing operation of a PDF/A document to be part of the structure tree
                structure = UAManager.ForDocument(Document).StructureBuilder;
            }

            optionalContent = new OptionalContentRegistry(Document);
            if (!UsePdfA)
            {
                InitializeLayers(optionalContent);
            }
            else if (Layers.Any())
            {
                // PDF/A-1 does not allow optional content: the objects of the layers are drawn as regular page content
                LogEnvironment.LogEvent($"PDF/A does not support layers. The layers {string.Join(", ", Layers.Select(n => n.LayerName))} are drawn as regular page content.", LogSeverity.Warning);
            }
        }

        /// <summary>
        /// Finalizes the document when all work is done
        /// </summary>
        protected override void FinalizeDocument()
        {
            if (Document == null)
            {
                return;
            }

            try
            {
                Document.Info.Creator = "IT-Venture GmbH Simple Reporting PDF Generator";
                Document.Info.Author = "Simple Reporting";
                Document.Info.Title = "Simple reporting generated document";
                Document.Info.Subject = "generated Document";
                Document.Save(TargetStream, false);
                TargetStream.Flush();
            }
            finally
            {
                Document.Dispose();
                Document = null;
                optionalContent = null;
                structure = null;
                foreach (var resource in documentResources)
                {
                    resource.Dispose();
                }

                documentResources.Clear();
                if (ownsTargetStream)
                {
                    TargetStream.Dispose();
                    TargetStream = null;
                    ownsTargetStream = false;
                }
            }
        }

        /// <summary>Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.</summary>
        public override void Dispose()
        {
            try
            {
                base.Dispose();
            }
            finally
            {
                measureContext?.Dispose();
                measureContext = null;
            }
        }

        /// <summary>
        /// Creates the document that is rendered
        /// </summary>
        /// <returns>a new pdf-document</returns>
        protected virtual PdfDocument CreateDocument()
        {
            return new PdfDocument();
        }

        /// <summary>
        /// Gets the pdf-page on which the objects of the given reporting-page are drawn
        /// </summary>
        /// <param name="index">the zero-based index of the page</param>
        /// <param name="page">the reporting page</param>
        /// <returns>the pdf page that receives the content</returns>
        protected virtual PdfPage GetTargetPage(int index, Page page)
        {
            var size = TranslateToPdf(page.PageRectangle);
            var retVal = Document.AddPage();
            retVal.Width = XUnit.FromPoint(size.Width);
            retVal.Height = XUnit.FromPoint(size.Height);
            return retVal;
        }

        /// <summary>
        /// Creates the pdf layers for all layers of this document
        /// </summary>
        /// <param name="registry">the registry that manages the optional content groups of the document</param>
        internal virtual void InitializeLayers(OptionalContentRegistry registry)
        {
            foreach (Layer layer in Layers)
            {
                layers.Add(new PdfLayerHelper { Layer = layer, OptionalContentGroup = registry.CreateGroup(layer.LayerName, layer.Show, layer.Print) });
            }
        }

        /// <summary>
        /// Registers the font directories at the PDFsharp font resolver
        /// </summary>
        protected virtual void InitializeFontFactory()
        {
            var resolver = DirectoryFontResolver.Instance;
            resolver.RegisterSystemDirectories();
            if (AdditionalFontDirectories != null)
            {
                foreach (string dir in AdditionalFontDirectories)
                {
                    resolver.RegisterDirectory(dir, true);
                }
            }

            var current = GlobalFontSettings.FontResolver;
            if (current == null)
            {
                try
                {
                    GlobalFontSettings.FontResolver = resolver;
                }
                catch (InvalidOperationException ex)
                {
                    LogEnvironment.LogEvent($"Unable to register the SimpleReporting font resolver, PDFsharp keeps its current font configuration: {ex.OutlineException()}", LogSeverity.Warning);
                }
            }
            else if (!ReferenceEquals(current, resolver))
            {
                LogEnvironment.LogEvent($"PDFsharp already uses the font resolver {current.GetType().FullName}. AdditionalFontDirectories are ignored.", LogSeverity.Warning);
            }
        }

        protected virtual void PdfAddImage(XGraphics gfx, Image img)
        {
            var drawRect = TranslateToPdf(img.ObjectRegion);
            var data = img.ImageData;
            if (UsePdfA)
            {
                // PDF/A-1 does not allow transparency -> flatten the image onto white
                data = PngAlphaFlattener.FlattenOntoWhite(data);
            }

            // PDFsharp reads BMP, PNG and JPEG
            var stream = new MemoryStream(data, false);
            documentResources.Add(stream);
            var image = XImage.FromStream(stream);
            documentResources.Add(image);

            // same behavior as the iTextSharp generator: scale to fit with a 2pt padding, anchored at the bottom left
            double maxWidth = drawRect.Width - 4;
            double maxHeight = drawRect.Height - 4;
            double scale = Math.Min(maxWidth / image.PointWidth, maxHeight / image.PointHeight);
            double width = image.PointWidth * scale;
            double height = image.PointHeight * scale;
            gfx.DrawImage(image, drawRect.Left + 2, drawRect.Bottom - 2 - height, width, height);
        }

        protected virtual void PdfAddFrame(XGraphics gfx, Frame frame)
        {
            var drawRect = TranslateToPdf(frame.ObjectRegion);
            XBrush brush = frame.FillColor != Color.Transparent ? new XSolidBrush(ToOpaqueColor(frame.FillColor)) : null;
            XPen pen = frame.BorderColor != Color.Transparent ? new XPen(ToOpaqueColor(frame.BorderColor), 1) : null;
            if (pen != null && brush != null)
            {
                gfx.DrawRectangle(pen, brush, drawRect);
            }
            else if (brush != null)
            {
                gfx.DrawRectangle(brush, drawRect);
            }
            else if (pen != null)
            {
                gfx.DrawRectangle(pen, drawRect);
            }
        }

        protected virtual void PdfAddLine(XGraphics gfx, Line line)
        {
            var pen = new XPen(ToOpaqueColor(line.LineColor), 1);
            gfx.DrawLine(pen, TranslateToPdf(line.Point1), TranslateToPdf(line.Point2));
        }

        protected virtual void PdfAddText(XGraphics gfx, Text text)
        {
            var font = GetFont(text.FontName, text.FontSize, text.FontStyle);
            // like the iTextSharp generator, texts keep their transparency (e.g. watermarks). PDF/A-1 does not allow transparency,
            // there a transparent text is drawn opaque behind the page content (see IsForeground)
            var brush = new XSolidBrush(UsePdfA ? ToOpaqueColor(text.TextColor) : ToTransparentColor(text.TextColor));
            var drawRect = TranslateToPdf(text.ObjectRegion);
            var alignment = text.HorizontalAlignment == StringAlignment.Near
                ? XStringAlignment.Near
                : (text.HorizontalAlignment == StringAlignment.Far ? XStringAlignment.Far : XStringAlignment.Center);
            var format = new XStringFormat { Alignment = alignment, LineAlignment = XLineAlignment.BaseLine };
            if (Math.Abs(text.Rotation) < 0.7F)
            {
                // like iTextSharp's ColumnText with leading = font size: the first base line is one font size below the top
                double baseLine = drawRect.Top + text.FontSize;
                // a rectangle that only holds one line is never wrapped: a slightly different measurement would otherwise push the text over the next line
                double wrapWidth = drawRect.Height >= 2 * text.FontSize ? drawRect.Width : double.MaxValue;
                // same line breaking as the measurement of BaseDocumentPrinter
                foreach (var line in TextLayout.WrapLines(text.TextValue, wrapWidth, n => gfx.MeasureString(n, font).Width))
                {
                    gfx.DrawString(line, font, brush, new XRect(drawRect.Left, baseLine, drawRect.Width, 0), format);
                    baseLine += text.FontSize;
                }
            }
            else
            {
                var center = new XPoint(drawRect.Left + drawRect.Width / 2, drawRect.Top + drawRect.Height / 2);
                var state = gfx.Save();
                try
                {
                    // pdf rotation is counter-clockwise, XGraphics (top-down) rotates clockwise
                    gfx.RotateAtTransform(-text.Rotation, center);
                    // explicit line breaks only (no wrapping), the block of lines is centered vertically around the center of the rectangle
                    var lines = TextLayout.WrapLines(text.TextValue, double.MaxValue, n => 0);
                    double baseLine = center.Y - (lines.Count - 1) * text.FontSize / 2;
                    foreach (var line in lines)
                    {
                        gfx.DrawString(line, font, brush, new XRect(center.X - drawRect.Width / 2, baseLine, drawRect.Width, 0), format);
                        baseLine += text.FontSize;
                    }
                }
                finally
                {
                    gfx.Restore(state);
                }
            }
        }

        /// <summary>
        /// Measures the width of a single-line text with PDFsharp, so measurement and rendering use the same fonts
        /// </summary>
        protected override float MeasureTextWidth(string text, string fontName, float fontSize, FontStyle fontStyle)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            var font = GetFont(fontName, fontSize, fontStyle);
            return (float)((decimal)MeasureContext.MeasureString(text, font).Width * pdf2Gdi);
        }

        /// <summary>
        /// Gets the vertical metrics of a font from PDFsharp
        /// </summary>
        protected override FontMetrics GetFontMetrics(string fontName, float fontSize, FontStyle fontStyle)
        {
            var font = GetFont(fontName, fontSize, fontStyle);
            double lineSpacing = font.GetHeight();
            double descent = (double)font.CellDescent / font.Metrics.UnitsPerEm * font.Size;
            return new FontMetrics((float)((decimal)lineSpacing * pdf2Gdi), (float)((decimal)descent * pdf2Gdi));
        }

        /// <summary>
        /// Gets (and caches) a PDFsharp font
        /// </summary>
        protected XFont GetFont(string fontName, float fontSize, FontStyle fontStyle)
        {
            EnsureFontsInitialized();
            var name = string.IsNullOrEmpty(fontName) ? "Arial" : fontName;
            var key = $"{name}|{fontSize}|{(int)fontStyle}";
            XFont retVal;
            if (!fonts.TryGetValue(key, out retVal))
            {
                // the FontStyle of SimpleReporting and XFontStyleEx share the same flag values
                retVal = new XFont(name, fontSize, (XFontStyleEx)(int)fontStyle, new XPdfFontOptions(PdfFontEncoding.Unicode));
                fonts.Add(key, retVal);
            }

            return retVal;
        }

        /// <summary>
        /// Performs a reverse translation from a Pdf-Rectangle (points, top-left origin) to a drawing rectangle
        /// </summary>
        /// <param name="ori">the rectangle for which to calculate the drawing equivalent</param>
        /// <returns>a rectangleF representing the given rectangle as System.Drawing rect</returns>
        public static RectangleF TranslateToDrawing(XRect ori)
        {
            float x = (float)((decimal)ori.Left * pdf2Gdi);
            float y = (float)((decimal)ori.Top * pdf2Gdi);
            float width = (float)((decimal)ori.Width * pdf2Gdi);
            float height = (float)((decimal)ori.Height * pdf2Gdi);
            return new RectangleF(x, y, width, height);
        }

        /// <summary>
        /// Translates a Drawing Rectangle to a PDF-Rectangle. XGraphics uses the same top-left origin as System.Drawing, therefore only the unit is converted
        /// </summary>
        /// <param name="ori">the original rectangle that needs to be translated</param>
        /// <returns>a rectangle in points</returns>
        public static XRect TranslateToPdf(RectangleF ori)
        {
            return new XRect((double)((decimal)ori.Left * gdi2Pdf),
                (double)((decimal)ori.Top * gdi2Pdf),
                (double)((decimal)ori.Width * gdi2Pdf),
                (double)((decimal)ori.Height * gdi2Pdf));
        }

        /// <summary>
        /// Translates a drawing point to a Pdf-Point
        /// </summary>
        /// <param name="ori">the original point</param>
        /// <returns>the point in points</returns>
        public static XPoint TranslateToPdf(PointF ori)
        {
            return new XPoint((double)((decimal)ori.X * gdi2Pdf), (double)((decimal)ori.Y * gdi2Pdf));
        }

        /// <summary>
        /// Opens the target stream (if a target file is configured)
        /// </summary>
        protected void OpenTargetStream()
        {
            ownsTargetStream = false;
            if (TargetFile != null)
            {
                TargetStream = new FileStream(TargetFile, FileMode.Create, FileAccess.ReadWrite);
                ownsTargetStream = true;
            }

            if (TargetStream == null)
            {
                throw new InvalidOperationException("Unable to dump document to file without a target-stream");
            }
        }

        /// <summary>
        /// Loads the configured PDFsharp license key (if any). Must be called before any PDFsharp document is created or opened
        /// </summary>
        protected void EnsureLicense()
        {
            if (!string.IsNullOrWhiteSpace(LicenseKey))
            {
                global::PdfSharp.PdfSharpLicense.LoadLicense(LicenseKey);
                return;
            }

            global::PdfSharp.PdfSharpLicense.SetAgplLicense();
            if (!agplWarningLogged)
            {
                agplWarningLogged = true;
                LogEnvironment.LogEvent("No PDFsharp license key is configured (LicenseKey). PDFsharp is used under the terms of the AGPL-3.0 license.", LogSeverity.Warning);
            }
        }

        /// <summary>
        /// Gets the graphics context that is used to measure texts before the document is rendered
        /// </summary>
        private XGraphics MeasureContext => measureContext ??= XGraphics.CreateMeasureContext(new XSize(A4Width, A4Height), XGraphicsUnit.Point, XPageDirection.Downwards);

        /// <summary>
        /// Registers the license and the font resolver before the first font is created. Text is measured while the document is built, long before it is rendered
        /// </summary>
        private void EnsureFontsInitialized()
        {
            if (!fontsInitialized)
            {
                EnsureLicense();
                InitializeFontFactory();
                fontsInitialized = true;
            }
        }

        private void DrawObjects(PdfPage target, LayerObject[] objects, XGraphicsPdfPageOptions options)
        {
            using (var gfx = XGraphics.FromPdfPage(target, options))
            {
                int index = 0;
                while (index < objects.Length)
                {
                    var layer = objects[index].Layer;
                    int end = index;
                    while (end < objects.Length && objects[end].Layer == layer)
                    {
                        end++;
                    }

                    if (layer == null)
                    {
                        for (int i = index; i < end; i++)
                        {
                            DrawObject(gfx, objects[i]);
                        }
                    }
                    else
                    {
                        var helper = layers.FirstOrDefault(n => n.Layer == layer);
                        if (helper == null)
                        {
                            // no optional content (PDF/A): the layer is drawn as regular page content
                            for (int i = index; i < end; i++)
                            {
                                DrawObject(gfx, objects[i]);
                            }

                            index = end;
                            continue;
                        }

                        var propertyName = OptionalContentRegistry.GetPropertyName(target, helper.OptionalContentGroup);
                        var content = gfx.Internals.ContentStringBuilder;
                        // q /OC /name BDC q ... Q EMC Q -> the marked content never crosses a text object or graphics-state boundary
                        var outer = gfx.Save();
                        content.Append($"/OC {propertyName} BDC\n");
                        var inner = gfx.Save();
                        for (int i = index; i < end; i++)
                        {
                            DrawObject(gfx, objects[i]);
                        }

                        gfx.Restore(inner);
                        content.Append("EMC\n");
                        gfx.Restore(outer);
                    }

                    index = end;
                }
            }
        }

        private void DrawObject(XGraphics gfx, LayerObject element)
        {
            if (structure == null)
            {
                DrawObjectInternal(gfx, element);
                return;
            }

            // texts are content, frames, lines and images are treated as decoration
            if (element.Object is Text)
            {
                structure.BeginElement(PdfBlockLevelElementTag.Paragraph);
            }
            else
            {
                structure.BeginArtifact();
            }

            try
            {
                DrawObjectInternal(gfx, element);
            }
            finally
            {
                structure.End();
            }
        }

        private void DrawObjectInternal(XGraphics gfx, LayerObject element)
        {
            var text = element.Object as Text;
            var frame = element.Object as Frame;
            var image = element.Object as Image;
            var line = element.Object as Line;
            if (text != null)
            {
                PdfAddText(gfx, text);
            }
            else if (frame != null)
            {
                PdfAddFrame(gfx, frame);
            }
            else if (image != null)
            {
                PdfAddImage(gfx, image);
            }
            else if (line != null)
            {
                PdfAddLine(gfx, line);
            }
            else
            {
                LogEnvironment.LogEvent($"Drawing object of type {element.Object?.GetType().FullName} is not supported by the PDFsharp generator and is skipped.", LogSeverity.Warning);
            }
        }

        /// <summary>
        /// Same placement as the iTextSharp generator: texts and images go to the direct content, frames and lines to the under content.
        /// Objects on a layer are placed according to the layer location.
        /// In a PDF/A document a transparent text is always placed behind the content: it is drawn opaque and would otherwise cover the page
        /// </summary>
        private bool IsForeground(LayerObject element)
        {
            if (UsePdfA && element.Object is Text text && text.TextColor.A < 255)
            {
                if (!transparentTextMovedLogged && IsForegroundByLocation(element))
                {
                    transparentTextMovedLogged = true;
                    LogEnvironment.LogEvent("PDF/A does not allow transparency. Transparent texts are drawn opaque behind the page content instead of in front of it.", LogSeverity.Warning);
                }

                return false;
            }

            return IsForegroundByLocation(element);
        }

        private static bool IsForegroundByLocation(LayerObject element)
        {
            if (element.Layer != null)
            {
                return element.Layer.Location == LayerLocation.Front;
            }

            return element.Object is Text || element.Object is Image;
        }

        private static XColor ToTransparentColor(Color color)
        {
            return XColor.FromArgb(color.A, color.R, color.G, color.B);
        }

        private static XColor ToOpaqueColor(Color color)
        {
            return XColor.FromArgb(RemoveAlphaComponent(color.R, color.A, 255),
                RemoveAlphaComponent(color.G, color.A, 255),
                RemoveAlphaComponent(color.B, color.A, 255));
        }

        /// <summary>
        /// Calculates for every Color-Channel in a color the appropriate resulting value when no alpha channel is available
        /// </summary>
        private static byte RemoveAlphaComponent(byte colorComponent, byte alphaComponent, byte backgroundColorComponent)
        {
            decimal alphaScaled = alphaComponent / 255M;
            decimal rcm = colorComponent * alphaScaled + backgroundColorComponent * (1 - alphaScaled);
            return (byte)rcm;
        }
    }
}
