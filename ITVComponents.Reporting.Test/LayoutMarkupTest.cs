using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.Reporting.Layout;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using ITVComponents.Reporting.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Reporting.Test
{
    /// <summary>
    /// The laid out document as a stored format: written, read and drawn later without the report
    /// </summary>
    [TestClass]
    public class LayoutMarkupTest
    {
        internal static async Task<LayoutDocument> SampleLayout()
        {
            var report = Build.Report(
                Build.Band(30,
                    Build.Text("Page {#Page} of {#PageCount}", 0, 0, 40),
                    new LineElement { Y = 6, Width = 80, Height = 0, Color = "#FF0000" },
                    new FrameElement { Y = 8, Width = 20, Height = 10, FillColor = "#80112233", Layer = "Back" },
                    new ImageElement { X = 30, Y = 8, Width = 10, Height = 10, Data = new byte[] { 1, 2, 3 } },
                    new AreaElement { AreaName = "Signature", X = 50, Y = 8, Width = 30, Height = 15 }));
            report.Layers.Add(new LayerDefinition { Name = "Back", Print = false });
            return await new ReportLayoutEngine().LayoutAsync(report, Build.Context());
        }

        /// <summary>
        /// Every primitive, the layers and the areas survive writing and reading
        /// </summary>
        [TestMethod]
        public async Task RoundTrip()
        {
            var markup = new LayoutMarkup();
            var layout = await SampleLayout();

            var json = markup.Write(layout);
            var read = markup.Read(json);

            StringAssert.Contains(json, "\"kind\":\"text\"");
            StringAssert.Contains(json, "\"lineColor\"");
            StringAssert.Contains(json, "\"#80112233\"");
            Assert.AreEqual(json, markup.Write(read), "nothing lost or changed");
            var page = read.Pages.Single();
            var text = page.Primitives.OfType<TextPrimitive>().Single();
            Assert.AreEqual("Page 1 of 1", text.Lines.Single().Text);
            Assert.AreEqual(layout.Pages[0].Texts().Single().Lines[0].Baseline, text.Lines[0].Baseline, 0.0001);
            Assert.AreEqual(Color.FromArgb(255, 0, 0).ToArgb(), page.Primitives.OfType<LinePrimitive>().Single().Color!.Value.ToArgb());
            var frame = page.Primitives.OfType<FramePrimitive>().Single();
            Assert.AreEqual(Color.FromArgb(0x80, 0x11, 0x22, 0x33).ToArgb(), frame.FillColor!.Value.ToArgb());
            Assert.AreEqual(Color.Black.ToArgb(), frame.LineColor!.Value.ToArgb(), "the default border of a frame");
            Assert.AreEqual("Back", frame.Layer);
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, page.Primitives.OfType<ImagePrimitive>().Single().Data);
            Assert.AreEqual("Signature", read.Areas.Single().Name);
            Assert.IsFalse(read.Layers.Single().Print);
            Assert.AreEqual(LayoutDocument.CurrentFormatVersion, read.FormatVersion);
        }

        /// <summary>
        /// A kind nobody registered is not read
        /// </summary>
        [TestMethod]
        public async Task UnknownKindIsRejected()
        {
            var markup = new LayoutMarkup();
            var json = markup.Write(await SampleLayout()).Replace("\"kind\":\"frame\"", "\"kind\":\"System.IO.FileInfo, System.IO.FileSystem\"");

            Assert.ThrowsExactly<ReportMarkupException>(() => markup.Read(json));
        }

        /// <summary>
        /// A document of a newer format is not read
        /// </summary>
        [TestMethod]
        public async Task NewerFormatIsRejected()
        {
            var markup = new LayoutMarkup();
            var json = markup.Write(await SampleLayout()).Replace("\"formatVersion\":1", "\"formatVersion\":99");

            var ex = Assert.ThrowsExactly<ReportMarkupException>(() => markup.Read(json));
            StringAssert.Contains(ex.Message, "99");
        }

        /// <summary>
        /// An extension registers its own primitive; without the registration it is neither written nor read
        /// </summary>
        [TestMethod]
        public void ExtensionPrimitive()
        {
            var layout = new LayoutDocument();
            layout.Pages.Add(new LayoutPage { Number = 1, Width = 100, Height = 100 });
            layout.Pages[0].Primitives.Add(new PathPrimitive { X = 1, Points = "0,0 5,5" });

            Assert.ThrowsExactly<ReportMarkupException>(() => new LayoutMarkup().Write(layout));
            var markup = new LayoutMarkup().Register<PathPrimitive>("testPath");
            var read = markup.Read(markup.Write(layout));
            Assert.AreEqual("0,0 5,5", read.Pages[0].Primitives.OfType<PathPrimitive>().Single().Points);
            Assert.ThrowsExactly<ReportMarkupException>(() => new LayoutMarkup().Read(markup.Write(layout)));
        }

        /// <summary>
        /// Hand-written: lists may be left out, the kind need not come first
        /// </summary>
        [TestMethod]
        public void HandWritten()
        {
            var read = new LayoutMarkup().Read("""
                {
                  // a receipt
                  "pages": [ { "number": 1, "width": 80, "height": 50,
                               "primitives": [ { "x": 5, "y": 5, "width": 70, "height": 5, "kind": "text", "text": "Total",
                                                 "lines": [ { "text": "Total", "baseline": 3.5 } ] } ] } ],
                }
                """);

            Assert.AreEqual("Total", read.Pages.Single().Primitives.OfType<TextPrimitive>().Single().Lines.Single().Text);
            Assert.AreEqual(0, read.Areas.Count);
            Assert.AreEqual(0, read.Layers.Count);
        }
    }

    /// <summary>
    /// A primitive of an "extension"
    /// </summary>
    public sealed class PathPrimitive : LayoutPrimitive
    {
        public string Points { get; set; }
    }
}
