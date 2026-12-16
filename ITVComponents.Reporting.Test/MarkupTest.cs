using System.Linq;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using ITVComponents.Reporting.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Reporting.Test
{
    [TestClass]
    public class MarkupTest
    {
        private static ReportDefinition SampleReport()
        {
            var report = Build.Report(
                new LoopElement
                {
                    Source = "Lines",
                    ItemName = "Line",
                    Header = { Build.Band(10, Build.Text("Header"), new FrameElement { Width = 80, Height = 10, FillColor = "#EEEEEE" }) },
                    Body = { Build.Band(5, Build.Text("{Line.Article}"), new LineElement { Y = 5, Width = 80, Height = 0, Color = "Gray" }) },
                    Empty = { Build.Band(5, Build.Text("none")) }
                },
                new PageBreakElement(),
                new SwitchElement
                {
                    Cases = { new SwitchCase { When = "Flag", Elements = { new SectionElement { Elements = { Build.Band(5, new ImageElement { Source = "Logo" }) } } } } }
                });
            report.Name = "Sample";
            report.Page.Mode = PageMode.Continuous;
            report.Layers.Add(new LayerDefinition { Name = "Watermark", InFront = true, Print = false });
            report.PageFooter.Add(Build.Band(5, new TextElement { Text = "{#Page}", HorizontalAlignment = HorizontalTextAlignment.Right, Layer = "Watermark" }));
            return report;
        }

        /// <summary>
        /// Writing, reading and writing again gives the same markup; the kinds are written as registered
        /// </summary>
        [TestMethod]
        public void RoundTrip()
        {
            var registry = new ReportElementRegistry();
            var markup = ReportMarkup.Write(SampleReport(), registry);

            StringAssert.Contains(markup, "\"kind\": \"loop\"");
            StringAssert.Contains(markup, "\"kind\": \"pageBreak\"");
            StringAssert.Contains(markup, "\"mode\": \"continuous\"");
            var read = ReportMarkup.Read(markup, registry);
            Assert.AreEqual(markup, ReportMarkup.Write(read, registry));
            var loop = (LoopElement)read.Body[0];
            Assert.IsInstanceOfType<LineElement>(((BandElement)loop.Body[0]).Elements[1]);
            Assert.AreEqual(HorizontalTextAlignment.Right, ((TextElement)((BandElement)read.PageFooter[0]).Elements[0]).HorizontalAlignment);
        }

        /// <summary>
        /// A kind nobody registered is not read (a markup cannot make the reader create other types)
        /// </summary>
        [TestMethod]
        public void UnknownKindIsRejected()
        {
            var registry = new ReportElementRegistry();
            var markup = ReportMarkup.Write(SampleReport(), registry).Replace("\"kind\": \"frame\"", "\"kind\": \"System.IO.FileInfo, System.IO.FileSystem\"");

            Assert.ThrowsExactly<ReportMarkupException>(() => ReportMarkup.Read(markup, registry));
        }

        /// <summary>
        /// A kind of the wrong place is not read: a band element where a flow element is expected
        /// </summary>
        [TestMethod]
        public void KindMustFitItsPlace()
        {
            var markup = "{ \"body\": [ { \"kind\": \"text\", \"text\": \"misplaced\" } ] }";

            Assert.ThrowsExactly<ReportMarkupException>(() => ReportMarkup.Read(markup, new ReportElementRegistry()));
        }

        /// <summary>
        /// Elements of an extension can be written and read only with a registry that has the extension switched on
        /// </summary>
        [TestMethod]
        public void ExtensionElementsNeedRegistration()
        {
            var report = Build.Report(new ServiceDataSource { VariableName = "Data", Key = "k" });
            var plain = new ReportElementRegistry();
            var extended = new ReportElementRegistry().Register<ServiceDataSource>("serviceData");

            Assert.ThrowsExactly<ReportMarkupException>(() => ReportMarkup.Write(report, plain));
            var markup = ReportMarkup.Write(report, extended);
            StringAssert.Contains(markup, "\"kind\": \"serviceData\"");
            var read = ReportMarkup.Read(markup, extended);
            Assert.AreEqual("k", ((ServiceDataSource)read.Body.Single()).Key);
            Assert.ThrowsExactly<ReportMarkupException>(() => ReportMarkup.Read(markup, plain));
        }

        /// <summary>
        /// Registering after the options were used still takes effect
        /// </summary>
        [TestMethod]
        public void LateRegistrationTakesEffect()
        {
            var registry = new ReportElementRegistry();
            ReportMarkup.Write(SampleReport(), registry);
            registry.Register<ServiceDataSource>("serviceData");

            var markup = ReportMarkup.Write(Build.Report(new ServiceDataSource { VariableName = "Data", Key = "k" }), registry);
            Assert.IsInstanceOfType<ServiceDataSource>(ReportMarkup.Read(markup, registry).Body.Single());
        }

        /// <summary>
        /// Hand-written markup: the kind need not come first, comments and trailing commas are allowed, missing values keep their defaults
        /// </summary>
        [TestMethod]
        public void HandWrittenMarkup()
        {
            var markup = """
                         {
                           // a minimal report
                           "body": [ { "height": 7, "kind": "band", "elements": [ { "text": "Hi", "kind": "text", }, ], }, ],
                         }
                         """;

            var report = ReportMarkup.Read(markup, new ReportElementRegistry());

            var band = (BandElement)report.Body.Single();
            Assert.AreEqual(7, band.Height);
            Assert.AreEqual("Hi", ((TextElement)band.Elements.Single()).Text);
            Assert.AreEqual(210, report.Page.Width, "default A4");
            Assert.AreEqual(ReportDefinition.CurrentFormatVersion, report.FormatVersion);
        }

        /// <summary>
        /// A markup of a newer format is not read with an older version
        /// </summary>
        [TestMethod]
        public void NewerFormatIsRejected()
        {
            var ex = Assert.ThrowsExactly<ReportMarkupException>(() => ReportMarkup.Read("{ \"formatVersion\": 99 }", new ReportElementRegistry()));
            StringAssert.Contains(ex.Message, "99");
        }

        /// <summary>
        /// A kind name or a type is registered only once
        /// </summary>
        [TestMethod]
        public void KindsAreUnique()
        {
            var registry = new ReportElementRegistry();

            Assert.ThrowsExactly<System.InvalidOperationException>(() => registry.Register<ServiceDataSource>("text"));
            Assert.ThrowsExactly<System.InvalidOperationException>(() => registry.Register<TextElement>("label"));
            registry.Register<TextElement>("text");
        }
    }
}
