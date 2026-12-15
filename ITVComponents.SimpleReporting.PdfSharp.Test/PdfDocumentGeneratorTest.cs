using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using ITVComponents.SimpleReporting.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDocument = global::PdfSharp.Pdf.PdfDocument;
using SharpReader = global::PdfSharp.Pdf.IO.PdfReader;
using SharpOpenMode = global::PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace ITVComponents.SimpleReporting.PdfSharp.Test
{
    /// <summary>
    /// Renders reports with the PDFsharp generator. The results are written to bin\...\ReportOutput so they can be checked visually
    /// </summary>
    [TestClass]
    public class PdfDocumentGeneratorTest
    {
        private const string BackgroundLayer = "Watermark";

        private const string ForegroundLayer = "Stamp";

        private static string OutputDirectory => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ReportOutput");

        private static string licenseKey;

        [ClassInitialize]
        public static void Init(TestContext context)
        {
            Directory.CreateDirectory(OutputDirectory);
            licenseKey = Environment.GetEnvironmentVariable("PDFSHARP_LICENSE");
            if (string.IsNullOrWhiteSpace(licenseKey))
            {
                licenseKey = null;
                // the verification of the results reads the files with PDFsharp as well
                global::PdfSharp.PdfSharpLicense.SetAgplLicense();
            }
            else
            {
                global::PdfSharp.PdfSharpLicense.LoadLicense(licenseKey);
            }
        }

        [TestMethod]
        public void Report()
        {
            var file = OutputFile("report");
            RenderReport(CreateGenerator(file, false));

            using (var doc = Open(file))
            {
                Assert.AreEqual(2, doc.PageCount, "page count");
                for (int i = 0; i < doc.PageCount; i++)
                {
                    Assert.AreEqual(595, doc.Pages[i].Width.Point, 1, $"width of page {i + 1}");
                    Assert.AreEqual(842, doc.Pages[i].Height.Point, 1, $"height of page {i + 1}");
                }

                CollectionAssert.AreEquivalent(new[] { BackgroundLayer, ForegroundLayer }, GetLayerNames(doc), "layers");
                Assert.IsTrue(GetImages(doc).Any(n => n.Elements.ContainsKey("/SMask")), "the transparent png must keep its alpha channel outside PDF/A");
            }
        }

        [TestMethod]
        public void Layers()
        {
            var file = OutputFile("layers");
            RenderReport(CreateGenerator(file, false));

            using (var doc = Open(file))
            {
                var ocProperties = doc.Internals.Catalog.Elements.GetDictionary("/OCProperties");
                Assert.IsNotNull(ocProperties, "no /OCProperties in catalog");
                var ocgs = ocProperties.Elements.GetArray("/OCGs");
                Assert.AreEqual(2, ocgs.Elements.Count);
                var watermark = Enumerable.Range(0, ocgs.Elements.Count).Select(i => ocgs.Elements.GetDictionary(i))
                    .Single(n => n.Elements.GetString("/Name") == BackgroundLayer);
                var printState = watermark.Elements.GetDictionary("/Usage")?.Elements.GetDictionary("/Print")?.Elements.GetName("/PrintState");
                Assert.AreEqual("/OFF", printState, "watermark layer must not be printed");

                var properties = doc.Pages[0].Resources.Elements.GetDictionary("/Properties");
                Assert.IsNotNull(properties, "page 1 has no /Properties resources");
                Assert.AreEqual(2, properties.Elements.Count);
            }
        }

        /// <summary>
        /// PDF/A output: no layers (no optional content in PDF/A-1), no unknown font and the transparent image is flattened onto white
        /// </summary>
        [TestMethod]
        public void PdfA()
        {
            var file = OutputFile("pdfa");
            RenderReport(CreateGenerator(file, true), false, true);

            using (var doc = Open(file))
            {
                Assert.IsNotNull(doc.Internals.Catalog.Elements.GetDictionary("/Metadata"), "PDF/A metadata missing");
                Assert.IsNotNull(doc.Internals.Catalog.Elements.GetArray("/OutputIntents"), "PDF/A output intent missing");
                var images = GetImages(doc).ToArray();
                Assert.AreNotEqual(0, images.Length, "image missing");
                Assert.IsFalse(images.Any(n => n.Elements.ContainsKey("/SMask")), "PDF/A-1 does not allow soft masks");
            }
        }

        /// <summary>
        /// Stamps a generated report and adds an existing and a new layer
        /// </summary>
        [TestMethod]
        public void Stamp()
        {
            var source = OutputFile("stampsource");
            var target = OutputFile("stamp");
            RenderReport(CreateGenerator(source, false));

            var stamper = new PdfDocumentStamper { LicenseKey = licenseKey, TargetFile = target };
            stamper.ReadDocument(source);
            stamper.AddLayer(new Layer(ForegroundLayer) { Location = LayerLocation.Front });
            stamper.AddLayer(new Layer("Approval") { Location = LayerLocation.Front });
            stamper.MoveToPage(1);
            stamper.WriteText("STAMPED (existing layer)", "Arial", 14, FontStyle.Bold, new RectangleF(100, 950, 500, 40),
                StringAlignment.Near, StringAlignment.Near, textColor: Color.DarkRed, layerName: ForegroundLayer);
            stamper.DrawFrame(new RectangleF(400, 900, 300, 120), Color.Green, Color.FromArgb(80, Color.LightGreen), "Approval");
            stamper.WriteText("APPROVED (new layer)", "Arial", 16, FontStyle.Bold, new RectangleF(410, 940, 280, 40),
                StringAlignment.Center, StringAlignment.Near, textColor: Color.DarkGreen, layerName: "Approval");
            stamper.Flush();

            using (var doc = Open(target))
            {
                CollectionAssert.AreEquivalent(new[] { BackgroundLayer, ForegroundLayer, "Approval" }, GetLayerNames(doc), "existing layer was duplicated or new layer missing");
            }
        }

        /// <summary>
        /// BUG PRE304: a transparent watermark on a front layer must stay transparent, otherwise it covers the stamped page
        /// </summary>
        [TestMethod]
        public void WatermarkKeepsTransparency()
        {
            var source = OutputFile("watermarksource");
            var target = OutputFile("watermark");
            RenderReport(CreateGenerator(source, false), false);

            var stamper = new PdfDocumentStamper { LicenseKey = licenseKey, TargetFile = target };
            stamper.ReadDocument(source);
            stamper.AddLayer(new Layer("Watermark") { Location = LayerLocation.Front, Print = true, Show = true });
            stamper.MoveToPage(1);
            stamper.WriteText("PRINTED FROM ELECTRONIC FILE", "Arial", 55F, FontStyle.Bold, stamper.PageRectangle,
                StringAlignment.Center, StringAlignment.Center, 0F, 33F, Color.FromArgb(99, 180, 180, 180), false, "Watermark");
            stamper.Flush();

            using (var doc = Open(target))
            {
                var opacities = GetFillOpacities(doc.Pages[0]).ToArray();
                Assert.IsTrue(opacities.Any(n => Math.Abs(n - 99 / 255.0) < 0.01), $"no fill opacity of ~0.39 found (found: {string.Join(", ", opacities)})");
            }
        }

        /// <summary>
        /// PDF/A does not allow transparency and optional content: the watermark is drawn opaque (behind the content) and the layer is omitted
        /// </summary>
        [TestMethod]
        public void PdfAWatermarkIsOpaqueAndWithoutLayers()
        {
            var file = OutputFile("pdfa_watermark");
            var generator = CreateGenerator(file, true);
            generator.AddLayer(new Layer("Watermark") { Location = LayerLocation.Front });
            generator.InitializeDocument();
            var area = generator.ContentArea;
            generator.WriteText("Content below the watermark", "Arial", 12, FontStyle.Regular, new RectangleF(area.Left, area.Top + 400, area.Width, 30),
                StringAlignment.Center, StringAlignment.Near);
            generator.WriteText("PRINTED FROM ELECTRONIC FILE", "Arial", 55F, FontStyle.Bold, generator.PageRectangle,
                StringAlignment.Center, StringAlignment.Center, 0F, 33F, Color.FromArgb(99, 180, 180, 180), false, "Watermark");
            generator.Flush();

            using (var doc = Open(file))
            {
                Assert.IsNull(doc.Internals.Catalog.Elements.GetDictionary("/OCProperties"), "PDF/A-1 does not allow optional content");
                var opacities = GetFillOpacities(doc.Pages[0]).ToArray();
                Assert.IsFalse(opacities.Any(n => n < 0.999), $"PDF/A-1 does not allow transparency (found: {string.Join(", ", opacities)})");
            }
        }

        /// <summary>
        /// The text measurement uses PDFsharp: a longer text in a narrow box is split into several lines, all of them fit into the box width
        /// </summary>
        [TestMethod]
        public void MeasureAndWrap()
        {
            var generator = CreateGenerator(OutputFile("measure"), false);
            generator.InitializeDocument();
            const string text = "Lorem ipsum dolor sit amet, consetetur sadipscing elitr, sed diam nonumy eirmod tempor invidunt ut labore et dolore magna aliquyam erat.";
            var single = generator.MeasureText("Lorem ipsum", "Arial", 10, FontStyle.Regular, new SizeF(0, 0), StringAlignment.Near, StringAlignment.Near);
            Assert.IsTrue(single.Width > 50 && single.Width < 120, $"unexpected width of 'Lorem ipsum' at 10pt: {single.Width}");
            Assert.IsTrue(single.Height > 13 && single.Height < 18, $"unexpected line height at 10pt: {single.Height}");

            var wrapped = generator.MeasureText(text, "Arial", 10, FontStyle.Regular, new SizeF(200, 1000), StringAlignment.Near, StringAlignment.Near);
            Assert.IsTrue(wrapped.Width <= 200, $"wrapped text is wider than the box: {wrapped.Width}");
            Assert.IsTrue(wrapped.Height > 3 * single.Height, $"text was not wrapped: {wrapped.Height}");

            var fixedLines = generator.WriteText(text, "Arial", 10, FontStyle.Regular, new RectangleF(0, 0, 210, 1000), StringAlignment.Near, StringAlignment.Near, 20);
            Assert.IsTrue(fixedLines.Height > 60, $"line height was not applied: {fixedLines.Height}");

            Assert.AreEqual(SizeF.Empty, generator.MeasureText(string.Empty, "Arial", 10, FontStyle.Regular, new SizeF(200, 100), StringAlignment.Near, StringAlignment.Near));
            generator.Flush();
        }

        [TestMethod]
        public void TextLayoutBreaksWordsAndKeepsParagraphs()
        {
            // every character is one unit wide
            Func<string, double> measure = n => n.Length;
            CollectionAssert.AreEqual(new[] { "abc def", "ghi" }, TextLayout.WrapLines("abc def ghi", 7, measure).ToArray());
            CollectionAssert.AreEqual(new[] { "abcd", "efgh", "ij k" }, TextLayout.WrapLines("abcdefghij k", 4, measure).ToArray());
            CollectionAssert.AreEqual(new[] { "first", "", "second" }, TextLayout.WrapLines("first\r\n\nsecond", 100, measure).ToArray());
            CollectionAssert.AreEqual(new[] { "  indented" }, TextLayout.WrapLines("  indented", 100, measure).ToArray());
            CollectionAssert.AreEqual(new[] { "no wrap at all" }, TextLayout.WrapLines("no wrap at all", double.MaxValue, measure).ToArray());
        }

        /// <summary>
        /// BUG PRE305: tabs and other control characters are removed before measuring and wrapping, \r and \r\n are line breaks
        /// </summary>
        [TestMethod]
        public void TextLayoutRemovesControlCharacters()
        {
            Func<string, double> measure = n =>
            {
                Assert.IsFalse(n.Any(char.IsControl), $"control character passed to the measurement: '{n}'");
                return n.Length;
            };

            CollectionAssert.AreEqual(new[] { "A", "", "BC", "D" }, TextLayout.WrapLines("A\n\t\t\nB\tC\rD", 100, measure).ToArray());
            CollectionAssert.AreEqual(new[] { "A", "B" }, TextLayout.WrapLines("A\r\nB\u007F\f\v", 100, measure).ToArray());
            Assert.AreEqual("a  b\nc", TextLayout.Normalize("a  b\r\nc\u0001"));
        }

        /// <summary>
        /// BUG PRE305: tabs must not be drawn as .notdef glyph (box), neither in normal nor in rotated texts
        /// </summary>
        [TestMethod]
        public void ControlCharactersAreNotRendered()
        {
            var file = OutputFile("controlchars");
            var generator = CreateGenerator(file, false);
            generator.InitializeDocument();
            var area = generator.ContentArea;
            generator.WriteText("A\n\t\t\nB\tC\rD", "Arial", 14, FontStyle.Regular, new RectangleF(area.Left, area.Top, area.Width, 200),
                StringAlignment.Center, StringAlignment.Near);
            generator.WriteText("A\n\t\t\nB\tC\rD", "Arial", 14, FontStyle.Regular, new RectangleF(area.Left, area.Top + 300, 300, 300),
                StringAlignment.Center, StringAlignment.Center, rotation: 30, measure: false);
            generator.Flush();

            using (var doc = Open(file))
            {
                var page = doc.Pages[0];
                var content = new StringBuilder();
                for (int i = 0; i < page.Contents.Elements.Count; i++)
                {
                    content.Append(Encoding.ASCII.GetString(page.Contents.Elements.GetDictionary(i).Stream.UnfilteredValue));
                }

                var glyphStrings = System.Text.RegularExpressions.Regex.Matches(content.ToString(), "<([0-9A-Fa-f]+)>\\s*Tj")
                    .Select(n => n.Groups[1].Value).ToArray();
                Assert.AreEqual(6, glyphStrings.Count(n => n.Length != 0), $"expected the lines A, BC and D twice: {string.Join(" | ", glyphStrings)}");
                Assert.IsFalse(glyphStrings.Any(n => Enumerable.Range(0, n.Length / 4).Any(i => n.Substring(i * 4, 4) == "0000")),
                    $".notdef glyph rendered: {string.Join(" | ", glyphStrings)}");
            }
        }

        private static string OutputFile(string testCase)
        {
            return Path.Combine(OutputDirectory, $"{testCase}_pdfsharp.pdf");
        }

        // The generators are not disposed on purpose: Dispose flushes again when Flush failed and would hide the original exception
        private static PdfDocumentGenerator CreateGenerator(string file, bool pdfA)
        {
            return new PdfDocumentGenerator { LicenseKey = licenseKey, TargetFile = file, UsePdfA = pdfA };
        }

        private static void RenderReport(BaseDocumentPrinter doc, bool withLayers = true, bool pdfA1Content = false)
        {
            if (withLayers)
            {
                doc.AddLayer(new Layer(BackgroundLayer) { Location = LayerLocation.Back, Print = false });
                doc.AddLayer(new Layer(ForegroundLayer) { Location = LayerLocation.Front });
            }

            doc.InitializeDocument();
            var area = doc.ContentArea;
            float y = area.Top;

            doc.WriteText("SimpleReporting – PDFsharp", "Arial", 18, FontStyle.Bold, new RectangleF(area.Left, y, area.Width, 40),
                StringAlignment.Center, StringAlignment.Near);
            y += 50;
            doc.DrawLine(new PointF(area.Left, y), new PointF(area.Right, y), Color.DarkBlue);
            y += 10;

            var fonts = new List<string> { "Arial", "Times New Roman", "Courier New", "Verdana" };
            if (!pdfA1Content)
            {
                fonts.Add("Font that does not exist");
            }

            foreach (var font in fonts)
            {
                foreach (var style in new[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic, FontStyle.Bold | FontStyle.Italic })
                {
                    var used = doc.WriteText($"{font} {style} – äöü ÄÖÜ ß € 0123456789", font, 10, style, new RectangleF(area.Left, y, area.Width, 20),
                        StringAlignment.Near, StringAlignment.Near);
                    doc.DrawFrame(used, Color.LightGray);
                    y += 20;
                }
            }

            y += 10;
            foreach (var align in new[] { StringAlignment.Near, StringAlignment.Center, StringAlignment.Far })
            {
                var used = doc.WriteText($"Ausrichtung {align}", "Arial", 11, FontStyle.Regular, new RectangleF(area.Left, y, area.Width, 22),
                    align, StringAlignment.Near, textColor: Color.DarkGreen);
                doc.DrawFrame(used, Color.Orange);
                y += 24;
            }

            y += 10;
            var block = new RectangleF(area.Left, y, 350, 200);
            doc.DrawFrame(block, Color.Black, Color.FromArgb(40, Color.SteelBlue));
            var written = doc.WriteText("Mehrzeiliger Text mit fixer Zeilenhöhe. Lorem ipsum dolor sit amet, consetetur sadipscing elitr, sed diam nonumy eirmod tempor invidunt ut labore et dolore magna aliquyam erat, sed diam voluptua.",
                "Times New Roman", 11, FontStyle.Regular, new RectangleF(block.Left + 5, block.Top + 5, block.Width - 10, block.Height - 10),
                StringAlignment.Near, StringAlignment.Near, 18);
            doc.DrawFrame(written, Color.Red);

            var block2 = new RectangleF(area.Left + 380, y, 350, 200);
            doc.DrawFrame(block2, Color.Black);
            doc.WriteText("Mehrzeilig ohne Zeilenhöhe (Umbruch durch PDFsharp-Messung). Lorem ipsum dolor sit amet, consetetur sadipscing elitr.",
                "Arial", 10, FontStyle.Regular, new RectangleF(block2.Left + 5, block2.Top + 5, block2.Width - 10, block2.Height - 10),
                StringAlignment.Near, StringAlignment.Near);
            y += 220;

            var rotRect = new RectangleF(area.Left, y, 200, 150);
            doc.DrawFrame(rotRect, Color.Purple);
            doc.WriteText("Rotiert 45°", "Arial", 14, FontStyle.Bold, rotRect, StringAlignment.Center, StringAlignment.Center, rotation: 45, measure: false);

            var imgRect = new RectangleF(area.Left + 250, y, 300, 150);
            doc.DrawFrame(imgRect, Color.Gray);
            doc.DrawImage(CreateTestPng(400, 200), imgRect);

            doc.WriteText("Seite %cp von %pc ", "Arial", 9, FontStyle.Italic, new RectangleF(area.Left, area.Bottom - 20, area.Width, 20),
                StringAlignment.Far, StringAlignment.Near);

            if (withLayers)
            {
                doc.WriteText("ENTWURF – nur Ansicht", "Arial", 40, FontStyle.Bold, new RectangleF(area.Left, 500, area.Width, 80),
                    StringAlignment.Center, StringAlignment.Near, textColor: Color.FromArgb(90, Color.Red), layerName: BackgroundLayer);
                doc.DrawFrame(new RectangleF(area.Right - 220, area.Top, 220, 40), Color.Blue, Color.LightYellow, ForegroundLayer);
                doc.WriteText("Stempel-Layer", "Arial", 12, FontStyle.Bold, new RectangleF(area.Right - 215, area.Top + 8, 210, 30),
                    StringAlignment.Center, StringAlignment.Near, textColor: Color.Blue, layerName: ForegroundLayer);
            }

            doc.NextPage();
            area = doc.ContentArea;
            doc.WriteText("Zweite Seite", "Verdana", 16, FontStyle.Bold, new RectangleF(area.Left, area.Top, area.Width, 30),
                StringAlignment.Near, StringAlignment.Near);
            doc.FillFrame(new RectangleF(area.Left, area.Top + 50, 300, 100), Color.Bisque);
            doc.WriteText("Seite %cp von %pc ", "Arial", 9, FontStyle.Italic, new RectangleF(area.Left, area.Bottom - 20, area.Width, 20),
                StringAlignment.Far, StringAlignment.Near);
            doc.Flush();
        }

        /// <summary>
        /// Creates an rgba png (an ellipse with a horizontal blue -> transparent gradient) without System.Drawing
        /// </summary>
        private static byte[] CreateTestPng(int width, int height)
        {
            var raw = new byte[height * (width * 4 + 1)];
            for (int y = 0; y < height; y++)
            {
                int row = y * (width * 4 + 1);
                raw[row] = 0;
                for (int x = 0; x < width; x++)
                {
                    double dx = (x - width / 2.0) / (width / 2.0), dy = (y - height / 2.0) / (height / 2.0);
                    bool inside = dx * dx + dy * dy <= 1;
                    int p = row + 1 + x * 4;
                    raw[p] = 100;
                    raw[p + 1] = 149;
                    raw[p + 2] = 237;
                    raw[p + 3] = inside ? (byte)(255 - 255 * x / width) : (byte)0;
                }
            }

            using (var output = new MemoryStream())
            {
                output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
                var header = new byte[13];
                WriteUInt32(header, 0, (uint)width);
                WriteUInt32(header, 4, (uint)height);
                header[8] = 8;
                header[9] = 6;
                WriteChunk(output, "IHDR", header);
                using (var compressed = new MemoryStream())
                {
                    using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, true))
                    {
                        zlib.Write(raw, 0, raw.Length);
                    }

                    WriteChunk(output, "IDAT", compressed.ToArray());
                }

                WriteChunk(output, "IEND", Array.Empty<byte>());
                return output.ToArray();
            }
        }

        private static void WriteChunk(Stream output, string type, byte[] data)
        {
            var buffer = new byte[4];
            WriteUInt32(buffer, 0, (uint)data.Length);
            output.Write(buffer, 0, 4);
            var typeAndData = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            output.Write(typeAndData, 0, typeAndData.Length);
            uint crc = 0xFFFFFFFF;
            foreach (var b in typeAndData)
            {
                crc ^= b;
                for (int k = 0; k < 8; k++)
                {
                    crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
                }
            }

            WriteUInt32(buffer, 0, crc ^ 0xFFFFFFFF);
            output.Write(buffer, 0, 4);
        }

        private static void WriteUInt32(byte[] data, int offset, uint value)
        {
            data[offset] = (byte)(value >> 24);
            data[offset + 1] = (byte)(value >> 16);
            data[offset + 2] = (byte)(value >> 8);
            data[offset + 3] = (byte)value;
        }

        private static SharpDocument Open(string file)
        {
            return SharpReader.Open(file, SharpOpenMode.Import);
        }

        private static IEnumerable<global::PdfSharp.Pdf.PdfDictionary> GetImages(SharpDocument doc)
        {
            foreach (var page in doc.Pages)
            {
                var xObjects = page.Resources.Elements.GetDictionary("/XObject");
                if (xObjects == null)
                {
                    continue;
                }

                foreach (var key in xObjects.Elements.Keys)
                {
                    var obj = xObjects.Elements.GetDictionary(key);
                    if (obj != null && obj.Elements.GetName("/Subtype") == "/Image")
                    {
                        yield return obj;
                    }
                }
            }
        }

        private static IEnumerable<double> GetFillOpacities(global::PdfSharp.Pdf.PdfPage page)
        {
            var states = page.Resources.Elements.GetDictionary("/ExtGState");
            if (states == null)
            {
                yield break;
            }

            foreach (var key in states.Elements.Keys)
            {
                var state = states.Elements.GetDictionary(key);
                if (state != null && state.Elements.ContainsKey("/ca"))
                {
                    yield return state.Elements.GetReal("/ca");
                }
            }
        }

        private static List<string> GetLayerNames(SharpDocument doc)
        {
            var retVal = new List<string>();
            var ocgs = doc.Internals.Catalog.Elements.GetDictionary("/OCProperties")?.Elements.GetArray("/OCGs");
            if (ocgs != null)
            {
                for (int i = 0; i < ocgs.Elements.Count; i++)
                {
                    retVal.Add(ocgs.Elements.GetDictionary(i).Elements.GetString("/Name"));
                }
            }

            return retVal;
        }
    }
}
