using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ITVComponents.Reporting.Design;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Layout;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using ITVComponents.Reporting.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Reporting.Test
{
    /// <summary>
    /// The preview of the designer: sample data, approximate measurement, lines of the texts
    /// </summary>
    [TestClass]
    public class PreviewTest
    {
        private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

        /// <summary>
        /// The properties of the sample data become parameters: objects, numbers and ISO dates
        /// </summary>
        [TestMethod]
        public async Task SampleDataBecomesParameters()
        {
            var report = Build.Report(Build.Band(10, Build.Text("{Customer.Name} {Order.Date:dd.MM.yyyy} {Order.Count}")));
            report.SampleData = Json("{ \"Customer\": { \"Name\": \"Muster AG\" }, \"Order\": { \"Date\": \"2026-03-05\", \"Count\": 3 } }");

            var preview = await ReportPreview.CreateAsync(report, Build.Context());

            Assert.AreEqual("Muster AG 05.03.2026 3", preview.Layout.Pages.Single().Texts().Single().Text);
        }

        /// <summary>
        /// An array of the sample data feeds a loop
        /// </summary>
        [TestMethod]
        public async Task LoopOverSampleArray()
        {
            var loop = new LoopElement
            {
                Source = "Lines",
                ItemName = "Line",
                Body = new List<IFlowElement> { Build.Band(10, Build.Text("{Line.Article}: {Line.Amount}")) }
            };
            var report = Build.Report(loop);
            report.SampleData = Json("{ \"Lines\": [ { \"Article\": \"A1\", \"Amount\": 1.5 }, { \"Article\": \"A2\", \"Amount\": 2 } ] }");

            var preview = await ReportPreview.CreateAsync(report, Build.Context());

            CollectionAssert.AreEqual(new[] { "A1: 1.5", "A2: 2" }, preview.Layout.Pages.Single().Texts().Select(n => n.Text).ToArray());
        }

        /// <summary>
        /// Sample data that is no object is rejected with a message
        /// </summary>
        [TestMethod]
        public async Task SampleDataMustBeAnObject()
        {
            var report = Build.Report(Build.Band(10, Build.Text("x")));
            report.SampleData = Json("[1, 2]");

            await Assert.ThrowsExactlyAsync<ReportExecutionException>(() => ReportPreview.CreateAsync(report, Build.Context()));
        }

        /// <summary>
        /// The sample data travels with the markup
        /// </summary>
        [TestMethod]
        public void SampleDataInMarkup()
        {
            var registry = new ReportElementRegistry();
            var report = Build.Report(Build.Band(10, Build.Text("x")));
            report.SampleData = Json("{ \"Name\": \"Muster\" }");

            var read = ReportMarkup.Read(ReportMarkup.Write(report, registry), registry);

            Assert.AreEqual("Muster", read.SampleData!.Value.GetProperty("Name").GetString());
        }

        /// <summary>
        /// JSON values become what the expressions read
        /// </summary>
        [TestMethod]
        public void JsonConversion()
        {
            var value = (Dictionary<string, object>)ReportPreview.FromJson(Json(
                "{ \"Whole\": 3, \"Fraction\": 2.5, \"Date\": \"2026-03-05T10:15:00\", \"Text\": \"2026\", \"Flag\": true, \"None\": null, \"List\": [1, \"a\"] }"));

            Assert.AreEqual(3L, value["Whole"]);
            Assert.AreEqual(2.5M, value["Fraction"]);
            Assert.AreEqual(new DateTime(2026, 3, 5, 10, 15, 0), value["Date"]);
            Assert.AreEqual("2026", value["Text"]);
            Assert.AreEqual(true, value["Flag"]);
            Assert.IsNull(value["None"]);
            CollectionAssert.AreEqual(new object[] { 1L, "a" }, (List<object>)value["List"]);
        }

        /// <summary>
        /// Without a measurement of its own, the preview measures approximately and says so; texts still get their lines
        /// </summary>
        [TestMethod]
        public async Task WithoutMeasurementItMeasuresApproximately()
        {
            var report = Build.Report(Build.Band(10, Build.Text("one two three four five six seven eight nine ten", 0, 0, 30)));

            var preview = await ReportPreview.CreateAsync(report, new ReportExecutionContext());

            Assert.IsTrue(preview.ApproximateMeasurement);
            var text = preview.Layout.Pages.Single().Texts().Single();
            Assert.IsTrue(text.Lines.Count > 1, "wrapped at 30 mm");
            Assert.IsTrue(text.Lines.All(n => ApproximateTextMeasurer.LineWidth(n.Text, new FontSpec { Size = 10 }) <= 30.01F));
        }

        /// <summary>
        /// With the measurement of the host, the preview is not approximate
        /// </summary>
        [TestMethod]
        public async Task WithMeasurementItIsExact()
        {
            var preview = await ReportPreview.CreateAsync(Build.Report(Build.Band(10, Build.Text("x"))), Build.Context());

            Assert.IsFalse(preview.ApproximateMeasurement);
        }
    }
}
