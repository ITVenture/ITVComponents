using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.Reporting.Layout;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Reporting.Test
{
    [TestClass]
    public class LayoutEngineTest
    {
        private static Task<LayoutDocument> Layout(ReportDefinition report, ReportExecutionContextSetup setup = null)
        {
            var context = Build.Context(setup?.Services);
            if (setup != null)
            {
                foreach (var parameter in setup.Parameters)
                {
                    context.Parameters[parameter.Key] = parameter.Value;
                }
            }

            return new ReportLayoutEngine().LayoutAsync(report, context);
        }

        /// <summary>
        /// A growing text pushes the elements below it down (only those it overlaps horizontally), the band grows with them
        /// </summary>
        [TestMethod]
        public async Task BandGrowsAndPushesElementsBelow()
        {
            var report = Build.Report(
                Build.Band(10,
                    Build.Text("aaaa bbbb cccc dddd eeee ffff gggg hhhh", 0, 0, 40),
                    Build.Text("below", 0, 6, 40),
                    Build.Text("beside", 50, 6, 30)),
                Build.Band(10, Build.Text("next")));

            var page = (await Layout(report)).Pages.Single();
            var texts = page.Texts().ToDictionary(n => n.Text);
            Assert.AreEqual(8, texts["aaaa bbbb cccc dddd eeee ffff gggg hhhh"].Height, 0.001, "two lines of 4 mm");
            Assert.AreEqual(20, texts["below"].Y, 0.001, "moved down by the growth of 4 mm");
            Assert.AreEqual(16, texts["beside"].Y, 0.001, "not below the growing text: stays");
            Assert.AreEqual(24, texts["next"].Y, 0.001, "the first band grew to 14 mm");
            Assert.AreEqual(10, texts["below"].X, 0.001, "x includes the left margin");
        }

        private const string ThreeLines = "aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll";

        /// <summary>
        /// The layout breaks texts into lines: each with its base line, one font size below the top of the lines, the vertical
        /// alignment applied
        /// </summary>
        [TestMethod]
        public async Task TextIsBrokenIntoLines()
        {
            var top = Build.Text(ThreeLines, 0, 0, 40);
            var bottom = Build.Text("one\ntwo", 50, 0, 30, 20);
            bottom.VerticalAlignment = VerticalTextAlignment.Bottom;
            bottom.HorizontalAlignment = HorizontalTextAlignment.Right;

            var page = (await Layout(Build.Report(Build.Band(20, top, bottom)))).Pages.Single();

            float ascent = 10 * TextMeasurement.PointToMm;
            var first = page.Texts().Single(n => n.Text == ThreeLines);
            CollectionAssert.AreEqual(new[] { "aaaa bbbb cccc dddd", "eeee ffff gggg hhhh", "iiii jjjj kkkk llll" }, first.Lines.Select(n => n.Text).ToArray());
            AssertBaselines(new[] { ascent, ascent + 4, ascent + 8 }, first);
            Assert.AreEqual(4, first.LineHeight, 0.001);
            var second = page.Texts().Single(n => n.Text.StartsWith("one"));
            // two lines of 4 mm at the bottom of 20 mm
            AssertBaselines(new[] { 12 + ascent, 16 + ascent }, second);
            Assert.AreEqual(HorizontalTextAlignment.Right, second.HorizontalAlignment);
        }

        /// <summary>
        /// The line spacing is a multiple of the font size: it follows the font; a fixed line height wins over it
        /// </summary>
        [TestMethod]
        public async Task LineSpacingFollowsTheFontSize()
        {
            var spaced = Build.Text("one\ntwo", 0, 0, 40, 4);
            spaced.LineSpacing = 1.5F;
            var large = Build.Text("one\ntwo", 0, 20, 40, 4);
            large.LineSpacing = 1.5F;
            large.Font.Size = 20;
            var fixedHeight = Build.Text("one\ntwo", 50, 0, 30, 4);
            fixedHeight.LineSpacing = 1.5F;
            fixedHeight.LineHeight = 3;

            var page = (await Layout(Build.Report(Build.Band(40, spaced, large, fixedHeight)))).Pages.Single();

            var texts = page.Texts().OrderBy(n => n.Y).ThenBy(n => n.X).ToList();
            float point = TextMeasurement.PointToMm;
            Assert.AreEqual(10 * point * 1.5, texts[0].LineHeight, 0.001, "1.5 x 10 pt");
            Assert.AreEqual(2 * 10 * point * 1.5, texts[0].Height, 0.001, "the box grows with the spacing");
            Assert.AreEqual(3, texts[1].LineHeight, 0.001, "the fixed line height wins");
            Assert.AreEqual(20 * point * 1.5, texts[2].LineHeight, 0.001, "follows the font size");
            Assert.AreEqual(texts[0].Lines[0].Baseline + 10 * point * 1.5, texts[0].Lines[1].Baseline, 0.001);
        }

        private static void AssertBaselines(float[] expected, TextPrimitive text)
        {
            Assert.AreEqual(expected.Length, text.Lines.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.AreEqual(expected[i], text.Lines[i].Baseline, 0.001, $"line {i + 1}");
            }
        }

        /// <summary>
        /// A text cut off at its maximum height keeps the lines that fit, the last one ending with the ellipsis
        /// </summary>
        [TestMethod]
        public async Task CutOffTextHasTheLinesThatFit()
        {
            var text = Build.Text(ThreeLines, 0, 0, 40);
            text.MaxHeight = 8;

            var primitive = (await Layout(Build.Report(Build.Band(10, text)))).Pages.Single().Texts().Single();

            CollectionAssert.AreEqual(new[] { "aaaa bbbb cccc dddd", "eeee ffff gggg..." }, primitive.Lines.Select(n => n.Text).ToArray());
        }

        /// <summary>
        /// A text grows up to its maximum height; what does not fit is cut off after the last whole word, with an ellipsis
        /// </summary>
        [TestMethod]
        public async Task TextIsCutOffAtMaxHeight()
        {
            var text = Build.Text(ThreeLines, 0, 0, 40);
            text.MaxHeight = 8;

            var primitive = (await Layout(Build.Report(Build.Band(10, text)))).Pages.Single().Texts().Single();

            Assert.AreEqual("aaaa bbbb cccc dddd eeee ffff gggg...", primitive.Text);
            Assert.AreEqual(8, primitive.Height, 0.001);
        }

        /// <summary>
        /// A text that may not grow is cut off at its designed height
        /// </summary>
        [TestMethod]
        public async Task FixedTextIsCutOff()
        {
            var text = Build.Text(ThreeLines, 0, 0, 40);
            text.CanGrow = false;

            var primitive = (await Layout(Build.Report(Build.Band(10, text)))).Pages.Single().Texts().Single();

            Assert.AreEqual("aaaa bbbb cccc...", primitive.Text);
            Assert.AreEqual(4, primitive.Height, 0.001);
        }

        /// <summary>
        /// A band with a maximum height: its texts stay inside (cut off), elements pushed beyond it are left out
        /// </summary>
        [TestMethod]
        public async Task BandMaxHeightCutsContent()
        {
            var band = Build.Band(10, Build.Text(ThreeLines, 0, 0, 40), Build.Text("below", 0, 6, 40));
            band.MaxHeight = 10;

            var page = (await Layout(Build.Report(band, Build.Band(10, Build.Text("next"))))).Pages.Single();

            CollectionAssert.AreEqual(new[] { "aaaa bbbb cccc dddd eeee ffff gggg...", "next" }, page.Texts().OrderBy(n => n.Y).Select(n => n.Text).ToArray());
            Assert.AreEqual(20, page.Texts().Single(n => n.Text == "next").Y, 0.001, "the band kept its maximum of 10 mm");
        }

        /// <summary>
        /// A shrinking band keeps its minimum height
        /// </summary>
        [TestMethod]
        public async Task BandMinHeight()
        {
            var empty = Build.Text("", 0, 0, 40);
            empty.CanShrink = true;
            var band = Build.Band(4, empty);
            band.CanShrink = true;
            band.MinHeight = 6;

            var page = (await Layout(Build.Report(band, Build.Band(10, Build.Text("next"))))).Pages.Single();

            Assert.AreEqual(16, page.Texts().Single().Y, 0.001);
        }

        private static LoopElement OrderLoop(int count, bool withFooter = true)
        {
            var loop = new LoopElement
            {
                Source = "Lines",
                ItemName = "Line",
                Header = new List<IFlowElement> { Build.Band(10, Build.Text("Header")) },
                Body = new List<IFlowElement> { Build.Band(10, Build.Text("{Line.Article}")) }
            };
            if (withFooter)
            {
                loop.Footer.Add(Build.Band(10, Build.Text("Total {Loop.Count}")));
            }

            return loop;
        }

        /// <summary>
        /// The header of a loop is repeated at the top of every page the items continue on
        /// </summary>
        [TestMethod]
        public async Task LoopRepeatsHeaderOnEveryPage()
        {
            var layout = await Layout(Build.Report(OrderLoop(20)), new ReportExecutionContextSetup().With("Lines", Build.Lines(20).ToList()));

            Assert.AreEqual(3, layout.Pages.Count);
            foreach (var page in layout.Pages)
            {
                var first = page.Texts().OrderBy(n => n.Y).First();
                Assert.AreEqual("Header", first.Text, $"page {page.Number} starts with the header");
                Assert.AreEqual(10, first.Y, 0.001);
                Assert.AreEqual(1, page.Texts().Count(n => n.Text == "Header"), $"page {page.Number}: header once");
            }

            CollectionAssert.AreEqual(new[] { "Header", "A1", "A2", "A3", "A4", "A5", "A6", "A7" }, layout.Pages[0].Texts().OrderBy(n => n.Y).Select(n => n.Text).ToArray());
            Assert.AreEqual("A8", layout.Pages[1].Texts().OrderBy(n => n.Y).ElementAt(1).Text);
            Assert.AreEqual("Total 20", layout.Pages[2].Texts().OrderBy(n => n.Y).Last().Text, "the footer fits exactly on the last page");
            Assert.AreEqual(0, layout.Warnings.Count);
        }

        /// <summary>
        /// A loop header never stays alone at the bottom of a page: it moves to the next page with the first item, and is not
        /// drawn twice there
        /// </summary>
        [TestMethod]
        public async Task HeaderMovesWithFirstItem()
        {
            var layout = await Layout(Build.Report(Build.Band(65, Build.Text("Filler")), OrderLoop(3)),
                new ReportExecutionContextSetup().With("Lines", Build.Lines(3).ToList()));

            Assert.AreEqual(2, layout.Pages.Count);
            CollectionAssert.AreEqual(new[] { "Filler" }, layout.Pages[0].Texts().Select(n => n.Text).ToArray());
            CollectionAssert.AreEqual(new[] { "Header", "A1", "A2", "A3", "Total 3" }, layout.Pages[1].Texts().OrderBy(n => n.Y).Select(n => n.Text).ToArray());
        }

        /// <summary>
        /// Page number and page count are known only after the layout; they are filled in per page
        /// </summary>
        [TestMethod]
        public async Task PageNumbersInFooter()
        {
            var report = Build.Report(Enumerable.Range(1, 20).Select(i => (IFlowElement)Build.Band(10, Build.Text($"Row {i}"))).ToArray());
            report.PageFooter.Add(Build.Band(10, Build.Text("Page {#Page} of {#PageCount}")));

            var layout = await Layout(report);

            Assert.AreEqual(3, layout.Pages.Count, "70 mm per page for the body: 7 rows");
            var footer = layout.Pages[1].Texts().Single(n => n.Text.StartsWith("Page"));
            Assert.AreEqual("Page 2 of 3", footer.Text);
            Assert.AreEqual("Page 2 of 3", footer.Lines.Single().Text, "the lines get the page numbers as well");
            Assert.AreEqual("Page 3 of 3", layout.Pages[2].Texts().Single(n => n.Text.StartsWith("Page")).Lines.Single().Text,
                "every page its own: the copies do not share the filled lines");
            Assert.AreEqual(80, footer.Y, 0.001, "at the bottom, above the margin");
            Assert.AreEqual("Row 15", layout.Pages[2].Texts().OrderBy(n => n.Y).First().Text);
        }

        /// <summary>
        /// Continuous paper: one page as long as the content, the loop header once, page header and footer once
        /// </summary>
        [TestMethod]
        public async Task ContinuousModeMakesOneLongPage()
        {
            var report = Build.Report(OrderLoop(20), new PageBreakElement(), Build.Band(10, Build.Text("After break")));
            report.Page.Mode = PageMode.Continuous;
            report.PageHeader.Add(Build.Band(10, Build.Text("Receipt")));
            report.PageFooter.Add(Build.Band(10, Build.Text("Page {#Page} of {#PageCount}")));

            var layout = await Layout(report, new ReportExecutionContextSetup().With("Lines", Build.Lines(20).ToList()));

            var page = layout.Pages.Single();
            Assert.AreEqual(100, page.Width, 0.001);
            // margin 10 + page header 10 + loop (header 10, 20 items, footer 10) 220 + band 10 + page footer 10 + margin 10
            Assert.AreEqual(270, page.Height, 0.001);
            Assert.AreEqual(1, page.Texts().Count(n => n.Text == "Header"));
            var ordered = page.Texts().OrderBy(n => n.Y).ToList();
            Assert.AreEqual("Receipt", ordered.First().Text);
            Assert.AreEqual("Page 1 of 1", ordered.Last().Text);
            Assert.AreEqual(250, ordered.Last().Y, 0.001, "the footer follows the body");
        }

        /// <summary>
        /// A short continuous report keeps the minimum height of the page
        /// </summary>
        [TestMethod]
        public async Task ContinuousModeKeepsMinimumHeight()
        {
            var report = Build.Report(Build.Band(10, Build.Text("Short")));
            report.Page.Mode = PageMode.Continuous;

            var layout = await Layout(report);

            Assert.AreEqual(100, layout.Pages.Single().Height, 0.001);
        }

        /// <summary>
        /// A page break starts a new page, but none on an empty page
        /// </summary>
        [TestMethod]
        public async Task PageBreaks()
        {
            var startsWithBand = new BandElement { Height = 10, PageBreakBefore = true, Elements = { Build.Text("Third") } };
            var report = Build.Report(new PageBreakElement(), Build.Band(10, Build.Text("First")), new PageBreakElement(), Build.Band(10, Build.Text("Second")), startsWithBand);

            var layout = await Layout(report);

            CollectionAssert.AreEqual(new[] { "First", "Second", "Third" }, layout.Pages.Select(n => n.Texts().Single().Text).ToArray());
        }

        /// <summary>
        /// Loop variables (n of m, last item), formats, and the flow shown when there are no items
        /// </summary>
        [TestMethod]
        public async Task LoopVariablesAndEmptyLoop()
        {
            var loop = new LoopElement
            {
                Source = "Lines",
                ItemName = "Line",
                Body =
                {
                    Build.Band(5, Build.Text("{Loop.Number}/{Loop.Count} {Line.Article} {Line.Amount:0.00}")),
                    new BandElement { Height = 5, VisibleWhen = "Loop.IsLast", Elements = { Build.Text("last") } }
                }
            };
            var empty = new LoopElement { Source = "None", Body = { Build.Band(5, Build.Text("item")) }, Empty = { Build.Band(5, Build.Text("none")) } };

            var layout = await Layout(Build.Report(loop, empty), new ReportExecutionContextSetup().With("Lines", Build.Lines(3).ToList()).With("None", new List<OrderLine>()));

            CollectionAssert.AreEqual(new[] { "1/3 A1 1.00", "2/3 A2 2.00", "3/3 A3 3.00", "last", "none" },
                layout.Pages.Single().Texts().OrderBy(n => n.Y).Select(n => n.Text).ToArray());
        }

        /// <summary>
        /// A switch takes the first case that applies; visibility conditions may be negated
        /// </summary>
        [TestMethod]
        public async Task SwitchAndVisibility()
        {
            var switchElement = new SwitchElement
            {
                Cases =
                {
                    new SwitchCase { When = "Flags.ShowA", Elements = { Build.Band(5, Build.Text("A")) } },
                    new SwitchCase { When = "Flags.ShowB", Elements = { Build.Band(5, Build.Text("B")) } }
                },
                Default = { Build.Band(5, Build.Text("Default")) }
            };
            var notA = new SectionElement { VisibleWhen = "!Flags.ShowA", Elements = { Build.Band(5, Build.Text("not A")) } };
            var onlyA = new SectionElement { VisibleWhen = "Flags.ShowA", Elements = { Build.Band(5, Build.Text("only A")) } };
            var hiddenElement = Build.Band(5, Build.Text("shown"), new TextElement { Text = "hidden", VisibleWhen = "Flags.ShowA", X = 40, Width = 20, Height = 4 });

            var layout = await Layout(Build.Report(switchElement, notA, onlyA, hiddenElement),
                new ReportExecutionContextSetup().With("Flags", new Dictionary<string, object> { ["ShowA"] = false, ["ShowB"] = true }));

            CollectionAssert.AreEqual(new[] { "B", "not A", "shown" }, layout.Pages.Single().Texts().OrderBy(n => n.Y).Select(n => n.Text).ToArray());
        }

        /// <summary>
        /// A data source of an extension gets the services of the host through the execution context; its data is visible to
        /// the following elements and to page header and footer
        /// </summary>
        [TestMethod]
        public async Task DataSourceUsesServicesOfTheHost()
        {
            var store = new TestDataStore();
            store.Data["customer"] = "ACME";
            store.Data["lines"] = Build.Lines(2).ToList();
            var report = Build.Report(
                new ServiceDataSource { VariableName = "Customer", Key = "customer" },
                new ServiceDataSource { VariableName = "Lines", Key = "lines" },
                new LoopElement { Source = "Lines", Body = { Build.Band(5, Build.Text("{Item.Article}")) } });
            report.PageHeader.Add(Build.Band(5, Build.Text("Customer: {Customer}")));

            var layout = await Layout(report, new ReportExecutionContextSetup { Services = new SingleServiceProvider(store) });

            CollectionAssert.AreEqual(new[] { "Customer: ACME", "A1", "A2" }, layout.Pages.Single().Texts().OrderBy(n => n.Y).Select(n => n.Text).ToArray());
        }

        /// <summary>
        /// A block taller than a page is placed on a page of its own and reported
        /// </summary>
        [TestMethod]
        public async Task OversizedBlockIsReported()
        {
            var layout = await Layout(Build.Report(Build.Band(10, Build.Text("Before")), Build.Band(200, Build.Text("Huge"))));

            Assert.AreEqual(2, layout.Pages.Count);
            Assert.AreEqual("Huge", layout.Pages[1].Texts().Single().Text);
            Assert.AreEqual(1, layout.Warnings.Count, string.Join("; ", layout.Warnings));
        }

        /// <summary>
        /// A failing expression names the expression
        /// </summary>
        [TestMethod]
        public async Task UnknownVariableIsReported()
        {
            var ex = await Assert.ThrowsExactlyAsync<Execution.ReportExecutionException>(() => Layout(Build.Report(Build.Band(5, Build.Text("{Missing.Value}")))));
            StringAssert.Contains(ex.Message, "Missing");
        }
    }

    internal sealed class ReportExecutionContextSetup
    {
        public System.IServiceProvider Services { get; set; }

        public Dictionary<string, object> Parameters { get; } = new();

        public ReportExecutionContextSetup With(string name, object value)
        {
            Parameters[name] = value;
            return this;
        }
    }
}
