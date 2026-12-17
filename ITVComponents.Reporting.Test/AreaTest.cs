using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Layout;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using ITVComponents.Reporting.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Reporting.Test
{
    /// <summary>
    /// Named areas: drawn nowhere, reported with their place after the layout (e.g. where a signature goes)
    /// </summary>
    [TestClass]
    public class AreaTest
    {
        private static Task<LayoutDocument> Layout(ReportDefinition report, int lines = 0)
        {
            var context = Build.Context();
            context.Parameters["Lines"] = Build.Lines(lines).ToList();
            return new ReportLayoutEngine().LayoutAsync(report, context);
        }

        private static LoopElement Loop(params IFlowElement[] body)
        {
            var retVal = new LoopElement
            {
                Source = "Lines",
                ItemName = "Line",
                Header = new List<IFlowElement> { Build.Band(10, Build.Text("Header")) },
                Body = body.Length != 0 ? body.ToList() : new List<IFlowElement> { Build.Band(10, Build.Text("{Line.Article}")) }
            };
            return retVal;
        }

        private static AreaElement Area(string areaName, float x, float y, float width, float height, string name = null)
        {
            return new AreaElement { AreaName = areaName, Name = name, X = x, Y = y, Width = width, Height = height };
        }

        /// <summary>
        /// The signature field ends up where the layout moved it: on the page and at the height the loop above pushed it to
        /// </summary>
        [TestMethod]
        public async Task AreaIsReportedWhereTheLayoutPutIt()
        {
            var report = Build.Report(
                Loop(),
                Build.Band(20,
                    Build.Text("Signature:", 0, 2, 25),
                    Area("Signature", 30, 2, 50, 15),
                    Area(null, 0, 10, 25, 6, "CurrentDate")));

            // page 1: header + 7 lines; page 2: header + 5 lines (60 mm from y = 10), then the band at y = 70
            var layout = await Layout(report, 12);

            Assert.AreEqual(2, layout.Pages.Count);
            var signature = layout.AreasNamed("Signature").Single();
            Assert.AreEqual(2, signature.Page);
            Assert.AreEqual(40, signature.X, 0.001, "x includes the left margin");
            Assert.AreEqual(72, signature.Y, 0.001);
            Assert.AreEqual(50, signature.Width, 0.001);
            Assert.AreEqual(15, signature.Height, 0.001);
            var date = layout.AreasNamed("CurrentDate").Single();
            Assert.AreEqual(2, date.Page, "without an area name, the name of the element");
            Assert.AreEqual(10, date.X, 0.001);
            Assert.AreEqual(80, date.Y, 0.001);
            Assert.AreEqual(6, date.Height, 0.001);
            Assert.IsFalse(layout.Pages.SelectMany(n => n.Primitives).OfType<AreaPrimitive>().Any(), "areas are not drawn");
            Assert.AreEqual(0, layout.Warnings.Count, string.Join("; ", layout.Warnings));
        }

        /// <summary>
        /// The area name is a template: in a loop, every item gets an area of its own
        /// </summary>
        [TestMethod]
        public async Task AreaNameIsATemplate()
        {
            var report = Build.Report(Loop(Build.Band(10, Build.Text("{Line.Article}"), Area("Check_{Line.Article}", 60, 1, 8, 8))));

            var layout = await Layout(report, 3);

            CollectionAssert.AreEqual(new[] { "Check_A1", "Check_A2", "Check_A3" }, layout.Areas.Select(n => n.Name).ToArray());
            CollectionAssert.AreEqual(new[] { 21F, 31F, 41F }, layout.Areas.Select(n => n.Y).ToArray());
        }

        /// <summary>
        /// An area in the page footer is reported once per page
        /// </summary>
        [TestMethod]
        public async Task AreaInPageFooterOnEveryPage()
        {
            var report = Build.Report(Loop());
            report.PageFooter.Add(Build.Band(10, Area("Initials", 60, 2, 20, 6)));

            var layout = await Layout(report, 20);

            Assert.IsTrue(layout.Pages.Count > 1);
            CollectionAssert.AreEqual(layout.Pages.Select(n => n.Number).ToArray(), layout.AreasNamed("Initials").Select(n => n.Page).ToArray());
            Assert.IsTrue(layout.Areas.All(n => n.Y == 82), "footer at the page bottom: 100 - margin 10 - footer 10 + 2");
        }

        /// <summary>
        /// In continuous mode, the area is on the one long page
        /// </summary>
        [TestMethod]
        public async Task AreaInContinuousMode()
        {
            var report = Build.Report(Loop(), Build.Band(20, Area("Signature", 0, 5, 50, 15)));
            report.Page.Mode = PageMode.Continuous;

            var layout = await Layout(report, 20);

            var signature = layout.Areas.Single();
            Assert.AreEqual(1, signature.Page);
            // margin 10 + loop header 10 + 20 items of 10 mm + 5
            Assert.AreEqual(225, signature.Y, 0.001);
        }

        /// <summary>
        /// An area pushed out of a band with a maximum height is missing from the result
        /// </summary>
        [TestMethod]
        public async Task AreaPushedOutOfBandIsMissing()
        {
            var band = Build.Band(10, Build.Text("aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj", 0, 0, 40), Area("Signature", 0, 5, 40, 4));
            band.MaxHeight = 10;

            var layout = await Layout(Build.Report(band));

            Assert.AreEqual(0, layout.Areas.Count);
        }

        /// <summary>
        /// An area below the bottom of the page (in a block taller than a page) is left out with a warning
        /// </summary>
        [TestMethod]
        public async Task AreaBelowThePageIsReported()
        {
            var layout = await Layout(Build.Report(Build.Band(200, Area("Top", 0, 0, 20, 10), Area("Bottom", 0, 150, 20, 10))));

            Assert.AreEqual("Top", layout.Areas.Single().Name);
            Assert.AreEqual(2, layout.Warnings.Count, string.Join("; ", layout.Warnings));
            Assert.IsTrue(layout.Warnings.Any(n => n.Contains("'Bottom'")));
        }

        /// <summary>
        /// An area without any name cannot be found afterwards: an error
        /// </summary>
        [TestMethod]
        public async Task AreaNeedsAName()
        {
            await Assert.ThrowsExactlyAsync<ReportExecutionException>(() => Layout(Build.Report(Build.Band(10, Area(null, 0, 0, 10, 10)))));
        }

        /// <summary>
        /// The area is a built-in kind of the markup
        /// </summary>
        [TestMethod]
        public void AreaInMarkup()
        {
            var registry = new ReportElementRegistry();
            var markup = ReportMarkup.Write(Build.Report(Build.Band(10, Area("Signature", 1, 2, 3, 4))), registry);

            StringAssert.Contains(markup, "\"kind\": \"area\"");
            var area = (AreaElement)((BandElement)ReportMarkup.Read(markup, registry).Body[0]).Elements[0];
            Assert.AreEqual("Signature", area.AreaName);
            Assert.AreEqual(4, area.Height, 0.001);
        }
    }
}
