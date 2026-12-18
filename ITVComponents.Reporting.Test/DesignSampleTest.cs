using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ITVComponents.Reporting.Design;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using ITVComponents.Reporting.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Reporting.Test
{
    /// <summary>
    /// Batch changes, sample data entries, loading a data source as sample and the choices attribute
    /// </summary>
    [TestClass]
    public class DesignSampleTest
    {
        [TestMethod]
        public void BatchIsUndoneAsOneStep()
        {
            var model = new ReportDesignModel(new ReportElementRegistry());
            var band = (BandElement)model.Report.Body[0];
            model.Batch(() =>
            {
                band.Height = 42;
                band.Name = "Head";
            });

            Assert.AreEqual(42F, ((BandElement)model.Report.Body[0]).Height);
            Assert.IsTrue(model.CanUndo);
            model.Undo();
            var restored = (BandElement)model.Report.Body[0];
            Assert.AreEqual(20F, restored.Height);
            Assert.IsNull(restored.Name);
            Assert.IsFalse(model.CanUndo, "one step only");
        }

        [TestMethod]
        public void FailingBatchRestoresTheReport()
        {
            var model = new ReportDesignModel(new ReportElementRegistry());
            var band = (BandElement)model.Report.Body[0];
            Assert.ThrowsExactly<InvalidOperationException>(() => model.Batch(() =>
            {
                band.Height = 99;
                throw new InvalidOperationException("broken");
            }));

            Assert.AreEqual(20F, ((BandElement)model.Report.Body[0]).Height);
            Assert.IsFalse(model.CanUndo);
        }

        [TestMethod]
        public void SampleEntriesAreSetReplacedAndRemoved()
        {
            var model = new ReportDesignModel(new ReportElementRegistry());
            model.SetSampleData("A", JsonSerializer.SerializeToElement(1));
            model.SetSampleData("B", JsonSerializer.SerializeToElement(new[] { "x" }));
            model.SetSampleData("A", JsonSerializer.SerializeToElement(2));
            Assert.AreEqual("{\"B\":[\"x\"],\"A\":2}", model.Report.SampleData!.Value.GetRawText());
            Assert.IsTrue(ReportPreview.HasSampleValue(model.Report.SampleData, "B"));

            model.SetSampleData("B", null);
            model.SetSampleData("A", null);
            Assert.IsNull(model.Report.SampleData, "empty sample data is removed");
            model.Undo();
            // undo reads the kept markup, which is written indented: compare the content
            var restored = model.Report.SampleData!.Value;
            Assert.AreEqual(1, restored.EnumerateObject().Count());
            Assert.AreEqual(2, restored.GetProperty("A").GetInt32());
        }

        [TestMethod]
        public void SampleJsonCutsListsDepthAndFailingGetters()
        {
            var node = new Node { Name = "root", When = new DateTime(2026, 12, 18, 10, 30, 0, DateTimeKind.Utc) };
            node.Self = node;
            node.Children = Enumerable.Range(1, 30).Select(n => new Node { Name = $"c{n}" }).ToList();
            var json = SampleJson.From(new List<Node> { node }, maxItems: 3);

            var first = json[0];
            Assert.AreEqual("root", first.GetProperty("Name").GetString());
            Assert.AreEqual("2026-12-18T10:30:00.0000000Z", first.GetProperty("When").GetString());
            Assert.AreEqual(3, first.GetProperty("Children").GetArrayLength());
            Assert.AreEqual(JsonValueKind.Null, first.GetProperty("Self").ValueKind, "a cycle ends in null");
            Assert.IsFalse(first.TryGetProperty("Broken", out _), "a failing getter is left out");
            Assert.AreEqual(1, ((List<object>)ReportPreview.FromJson(json)).Count);
            Assert.IsInstanceOfType<DateTime>(((Dictionary<string, object>)((List<object>)ReportPreview.FromJson(json))[0])["When"]);
        }

        [TestMethod]
        public void SampleJsonWritesDictionaries()
        {
            var rows = new List<object>
            {
                new Dictionary<string, object> { ["Id"] = 1, ["Amount"] = 2.5m, ["Kind"] = DayOfWeek.Monday, ["Blob"] = new byte[] { 1 } }
            };
            Assert.AreEqual("[{\"Id\":1,\"Amount\":2.5,\"Kind\":\"Monday\",\"Blob\":null}]", SampleJson.From(rows).GetRawText());
        }

        [TestMethod]
        public async Task DataSourceIsLoadedAsSample()
        {
            var store = new TestDataStore();
            store.Data["lines"] = Enumerable.Range(1, 50).Select(n => new OrderLine { Article = $"A{n}", Amount = n }).ToList();
            var source = new ServiceDataSource { Key = "lines", VariableName = "Lines" };
            var report = Build.Report(source);
            var json = await ReportPreview.LoadSampleAsync(report, source, Build.Context(new SingleServiceProvider(store)), maxItems: 5);

            Assert.AreEqual(5, json.GetArrayLength());
            Assert.AreEqual("A1", json[0].GetProperty("Article").GetString());
            Assert.AreEqual(1m, json[0].GetProperty("Amount").GetDecimal());
        }

        [TestMethod]
        public async Task FailingDataSourceGivesAnExecutionError()
        {
            var source = new ServiceDataSource { Key = "missing", VariableName = "X" };
            var report = Build.Report(source);
            var ex = await Assert.ThrowsExactlyAsync<ReportExecutionException>(() => ReportPreview.LoadSampleAsync(report, source, Build.Context()));
            StringAssert.Contains(ex.Message, "no TestDataStore");
        }

        [TestMethod]
        public void ChoicesAttributeIsFound()
        {
            var property = DesignReflection.PropertiesOf(typeof(ChoiceHolder)).Single(n => n.Property.Name == nameof(ChoiceHolder.Pick));
            Assert.AreEqual(PropertyEditorKind.Text, property.Editor);
            Assert.AreEqual(typeof(FixedChoices), property.Choices!.ProviderType);
            Assert.IsNull(DesignReflection.PropertiesOf(typeof(TextElement)).First().Choices);
        }

        [TestMethod]
        public async Task DefaultChoiceSetsTheProperty()
        {
            var model = new ReportDesignModel(new ReportElementRegistry());
            var holder = new ChoiceHolder();
            var context = new ReportChoiceContext(model, holder, typeof(ChoiceHolder).GetProperty(nameof(ChoiceHolder.Pick))!, null);
            var provider = new FixedChoices();
            Assert.AreEqual("b", (await provider.GetChoicesAsync(context))[1].Value);
            await provider.ChooseAsync(context, "b");
            Assert.AreEqual("b", holder.Pick);
            Assert.IsTrue(model.CanUndo);
        }

        public sealed class Node
        {
            public string Name { get; set; }

            public DateTime When { get; set; }

            public Node Self { get; set; }

            public List<Node> Children { get; set; }

            public string Broken => throw new InvalidOperationException("lazy navigation after dispose");
        }

        public sealed class ChoiceHolder
        {
            [ReportChoices(typeof(FixedChoices))]
            public string Pick { get; set; }
        }

        public sealed class FixedChoices : ReportChoiceProvider
        {
            public override Task<IReadOnlyList<ReportChoice>> GetChoicesAsync(ReportChoiceContext context)
            {
                return Task.FromResult<IReadOnlyList<ReportChoice>>(new[] { new ReportChoice("a"), new ReportChoice("b", "Bee") });
            }
        }
    }
}
