using System.Text.Json;
using ITVComponents.Reporting.Design;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Serialization;
using ITVComponents.WebCoreToolkit.EntityFramework.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Reporting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Test
{
    /// <summary>
    /// The choices of <see cref="StoredQuerySource.QueryName"/> in the designer
    /// </summary>
    [TestClass]
    public class StoredQueryChoicesTest
    {
        [TestMethod]
        public async Task OffersTheAvailableQueries()
        {
            using var host = new Host(currentTenant: 3);
            await host.AddQueryAsync("Inherited", assignTo: (1, true), description: "from the root");
            await host.AddQueryAsync("NotInherited", assignTo: (1, false));
            var (provider, context, _, _) = Create(host);

            var choices = await provider.GetChoicesAsync(context);
            Assert.AreEqual(1, choices.Count);
            Assert.AreEqual("Inherited", choices[0].Value);
            Assert.AreEqual("from the root", choices[0].Description);
        }

        [TestMethod]
        public async Task ChoosingFillsArgumentsVariableAndSample()
        {
            using var host = new Host(currentTenant: 1);
            await host.AddQueryAsync("Open invoices", assignTo: (1, true), sample: "[{\"Name\":\"Anna\",\"Age\":25}]", parameters: new[]
            {
                new ReportQueryParameter { ParameterName = "To", ParameterType = QueryParameterTypes.DateTime, SortOrder = 2 },
                new ReportQueryParameter { ParameterName = "From", ParameterType = QueryParameterTypes.DateTime, SortOrder = 1 }
            });
            var (provider, context, model, source) = Create(host);
            source.Arguments.Add(new StoredQueryArgument { Name = "To", Value = "Today" });
            source.Arguments.Add(new StoredQueryArgument { Name = "Gone", Value = "1" });

            await provider.ChooseAsync(context, "Open invoices");

            Assert.AreEqual("Open invoices", source.QueryName);
            Assert.AreEqual("OpenInvoices", source.VariableName);
            CollectionAssert.AreEqual(new[] { "From", "To" }, source.Arguments.Select(n => n.Name).ToArray());
            Assert.IsNull(source.Arguments[0].Value);
            Assert.AreEqual("Today", source.Arguments[1].Value, "the value of an argument with the same name stays");
            Assert.AreEqual("Anna", model.Report.SampleData!.Value.GetProperty("OpenInvoices")[0].GetProperty("Name").GetString());

            model.Undo();
            Assert.IsNull(model.Report.SampleData, "undone as one step");
            Assert.IsFalse(model.CanUndo);
        }

        [TestMethod]
        public async Task ExistingSampleAndVariableStay()
        {
            using var host = new Host(currentTenant: 1);
            await host.AddQueryAsync("Q", assignTo: (1, true), sample: "[{\"Name\":\"new\"}]");
            var (provider, context, model, source) = Create(host);
            source.VariableName = "Rows";
            model.Report.SampleData = JsonSerializer.SerializeToElement(new { Rows = new[] { new { Name = "mine" } } });

            await provider.ChooseAsync(context, "Q");

            Assert.AreEqual("Rows", source.VariableName);
            Assert.AreEqual("mine", model.Report.SampleData!.Value.GetProperty("Rows")[0].GetProperty("Name").GetString());
        }

        [TestMethod]
        public async Task UnknownNameOnlySetsTheName()
        {
            using var host = new Host(currentTenant: 1);
            var (provider, context, model, source) = Create(host);
            source.Arguments.Add(new StoredQueryArgument { Name = "A", Value = "1" });

            await provider.ChooseAsync(context, "Typed by hand");

            Assert.AreEqual("Typed by hand", source.QueryName);
            Assert.AreEqual(1, source.Arguments.Count);
            Assert.IsNull(source.VariableName);
            Assert.IsNull(model.Report.SampleData);
        }

        [TestMethod]
        public async Task InvalidSampleIsIgnored()
        {
            using var host = new Host(currentTenant: 1);
            await host.AddQueryAsync("Q", assignTo: (1, true), sample: "{ not json");
            var (provider, context, model, source) = Create(host);

            await provider.ChooseAsync(context, "Q");

            Assert.AreEqual("Q", source.QueryName);
            Assert.IsNull(model.Report.SampleData);
        }

        [TestMethod]
        public void VariableNamesAreIdentifiers()
        {
            Assert.AreEqual("OpenInvoices", StoredQueryChoices.VariableNameFor("open invoices"));
            Assert.AreEqual("_2024Sales", StoredQueryChoices.VariableNameFor("2024 sales"));
            Assert.AreEqual("KundenÜbersicht", StoredQueryChoices.VariableNameFor("Kunden-übersicht"));
            Assert.AreEqual("Data", StoredQueryChoices.VariableNameFor("--"));
        }

        [TestMethod]
        public void QueryNameIsMarkedForChoices()
        {
            var property = DesignReflection.PropertiesOf(typeof(StoredQuerySource)).Single(n => n.Property.Name == nameof(StoredQuerySource.QueryName));
            Assert.AreEqual(typeof(StoredQueryChoices), property.Choices!.ProviderType);
        }

        private static (StoredQueryChoices Provider, ReportChoiceContext Context, ReportDesignModel Model, StoredQuerySource Source) Create(Host host)
        {
            var registry = new ReportElementRegistry().UseReportQueries();
            var model = new ReportDesignModel(registry);
            var source = new StoredQuerySource();
            model.Report.Body.Add(source);
            var provider = ActivatorUtilities.CreateInstance<StoredQueryChoices>(host.Scope.ServiceProvider);
            var context = new ReportChoiceContext(model, source, typeof(StoredQuerySource).GetProperty(nameof(StoredQuerySource.QueryName))!, host.Scope.ServiceProvider);
            return (provider, context, model, source);
        }
    }
}
