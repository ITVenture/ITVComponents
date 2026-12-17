using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using ITVComponents.Reporting.Output;
using ITVComponents.SimpleReporting.PdfSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpReader = global::PdfSharp.Pdf.IO.PdfReader;
using SharpOpenMode = global::PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace ITVComponents.Reporting.Test
{
    /// <summary>
    /// The way to paper: layout drawn with the PDF generator, measured with its fonts
    /// </summary>
    [TestClass]
    public class PdfOutputTest
    {
        private static string licenseKey;

        [ClassInitialize]
        public static void Init(TestContext context)
        {
            licenseKey = Environment.GetEnvironmentVariable("PDFSHARP_LICENSE");
            if (string.IsNullOrWhiteSpace(licenseKey))
            {
                licenseKey = null;
                global::PdfSharp.PdfSharpLicense.SetAgplLicense();
            }
            else
            {
                global::PdfSharp.PdfSharpLicense.LoadLicense(licenseKey);
            }
        }

        private static ReportDefinition Report(PageMode mode)
        {
            var loop = new LoopElement
            {
                Source = "Lines",
                Header = { Build.Band(10, Build.Text("Article"), new FrameElement { Width = 80, Height = 10, LineColor = null, FillColor = "#DDDDDD", Layer = "Back" }) },
                Body = { Build.Band(10, Build.Text("{Item.Article} - a longer text that needs more than one line in a box of 80 mm at 10 points")) },
                Footer = { Build.Band(10, new LineElement { Width = 80, Height = 0 }, Build.Text("{Loop.Count} lines", 0, 2)) }
            };
            var report = Build.Report(loop);
            report.Page.Mode = mode;
            report.Layers.Add(new LayerDefinition { Name = "Back" });
            report.PageFooter.Add(Build.Band(8, Build.Text("Page {#Page} of {#PageCount}")));
            return report;
        }

        private static async Task<(global::PdfSharp.Pdf.PdfDocument Pdf, Layout.LayoutDocument Layout)> Render(PageMode mode, int lines)
        {
            var target = new MemoryStream();
            var generator = new PdfDocumentGenerator { LicenseKey = licenseKey, TargetStream = target };
            var context = new Execution.ReportExecutionContext();
            context.Parameters["Lines"] = Build.Lines(lines).ToList();
            var layout = await SimpleReportingOutput.RenderAsync(Report(mode), context, generator);
            generator.Flush();
            target.Position = 0;
            return (SharpReader.Open(target, SharpOpenMode.Import), layout);
        }

        /// <summary>
        /// Paged: as many PDF pages as the layout has, each of the designed size; the text grows with the real font
        /// </summary>
        [TestMethod]
        public async Task PagedReportToPdf()
        {
            var (pdf, layout) = await Render(PageMode.Paged, 12);
            using (pdf)
            {
                Assert.IsTrue(layout.Pages.Count > 1, "the items continue on further pages");
                Assert.AreEqual(layout.Pages.Count, pdf.PageCount);
                var item = layout.Pages[0].Texts().First(n => n.Text.StartsWith("A1 "));
                Assert.IsTrue(item.Height > 4.5F, $"the long text wraps to more than one line: {item.Height} mm");
                foreach (var page in pdf.Pages.Cast<global::PdfSharp.Pdf.PdfPage>())
                {
                    Assert.AreEqual(100 / 25.4 * 72, page.Width.Point, 1, "width 100 mm");
                    Assert.AreEqual(100 / 25.4 * 72, page.Height.Point, 1, "height 100 mm");
                }
            }
        }

        /// <summary>
        /// Laid out once, stored, read again and drawn into two documents: both get the same pages, with the layers of the report
        /// </summary>
        [TestMethod]
        public async Task OneLayoutTwoDocuments()
        {
            var measuring = new PdfDocumentGenerator { LicenseKey = licenseKey, TargetStream = new MemoryStream() };
            measuring.InitializeDocument();
            var context = new Execution.ReportExecutionContext { TextMeasurer = new DocumentTextMeasurer(measuring) };
            context.Parameters["Lines"] = Build.Lines(12).ToList();
            var layout = await new Layout.ReportLayoutEngine().LayoutAsync(Report(PageMode.Paged), context);
            var markup = new Serialization.LayoutMarkup();
            var stored = markup.Read(markup.Write(layout));

            foreach (var source in new[] { layout, stored })
            {
                var target = new MemoryStream();
                using (var generator = new PdfDocumentGenerator { LicenseKey = licenseKey, TargetStream = target })
                {
                    SimpleReportingOutput.Render(source, generator);
                    Assert.AreEqual("Back", generator.Layers.Single().LayerName, "the layers come with the layout");
                    generator.Flush();
                }

                target.Position = 0;
                using var pdf = SharpReader.Open(target, SharpOpenMode.Import);
                Assert.AreEqual(layout.Pages.Count, pdf.PageCount);
            }
        }

        /// <summary>
        /// Continuous: one PDF page as long as the content
        /// </summary>
        [TestMethod]
        public async Task ContinuousReportToPdf()
        {
            var (pdf, layout) = await Render(PageMode.Continuous, 12);
            using (pdf)
            {
                var page = layout.Pages.Single();
                Assert.IsTrue(page.Height > 150, $"longer than a page: {page.Height} mm");
                Assert.AreEqual(1, pdf.PageCount);
                Assert.AreEqual(page.Height / 25.4 * 72, pdf.Pages[0].Height.Point, 1);
                Assert.AreEqual(100 / 25.4 * 72, pdf.Pages[0].Width.Point, 1);
            }
        }
    }
}
