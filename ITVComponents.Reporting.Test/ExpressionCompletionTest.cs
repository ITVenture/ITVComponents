using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ITVComponents.Reporting.Design;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Reporting.Test
{
    /// <summary>
    /// What the expression editor of the designer knows: the variables at an element, suggestions, checks
    /// </summary>
    [TestClass]
    public class ExpressionCompletionTest
    {
        private const string Sample = "{ \"Customer\": { \"Name\": \"Muster AG\", \"Since\": \"2020-01-01\" }, \"Lines\": [ { \"Article\": \"A1\", \"Amount\": 2.5 }, { \"Article\": \"A2\", \"Note\": \"x\" } ] }";

        private static (ReportDefinition Report, TextElement Header, TextElement Body, TextElement After, SwitchCase Case) SampleReport()
        {
            var header = Build.Text("header");
            var body = Build.Text("body");
            var after = Build.Text("after");
            var switchCase = new SwitchCase { When = "Line.Article" };
            var loop = new LoopElement
            {
                Source = "Lines",
                ItemName = "Line",
                Header = { Build.Band(5, header) },
                Body = { Build.Band(5, body), new SwitchElement { Cases = { switchCase } } }
            };
            var report = Build.Report(loop, Build.Band(5, after));
            report.SampleData = JsonDocument.Parse(Sample).RootElement.Clone();
            return (report, header, body, after, switchCase);
        }

        private static string[] Names(IEnumerable<ScopeVariable> scope) => scope.Select(n => n.Name).ToArray();

        /// <summary>
        /// In the body of a loop: the parameters, the item (with the members of all sample items) and the loop information
        /// </summary>
        [TestMethod]
        public void ScopeInLoopBody()
        {
            var (report, _, body, _, switchCase) = SampleReport();

            var scope = ExpressionScope.At(report, body);

            CollectionAssert.AreEquivalent(new[] { "Customer", "Lines", "Line", "Loop", "LineLoop" }, Names(scope));
            var line = scope.Single(n => n.Name == "Line").Type;
            CollectionAssert.AreEquivalent(new[] { "Article", "Amount", "Note" }, line.Members.Select(n => n.Name).ToArray());
            Assert.AreEqual(ValueCategory.Number, line.Member("Amount")!.Type.Category);
            Assert.IsTrue(scope.Single(n => n.Name == "Loop").Type.Members.Any(n => n.Name == "IsLast"));
            CollectionAssert.AreEquivalent(Names(scope), Names(ExpressionScope.At(report, switchCase)), "a switch case sees the same");
        }

        /// <summary>
        /// The header of a loop runs before the items: no item, but the loop information; after the loop neither
        /// </summary>
        [TestMethod]
        public void ScopeInLoopHeaderAndAfter()
        {
            var (report, header, _, after, _) = SampleReport();

            CollectionAssert.AreEquivalent(new[] { "Customer", "Lines", "Loop", "LineLoop" }, Names(ExpressionScope.At(report, header)));
            CollectionAssert.AreEquivalent(new[] { "Customer", "Lines" }, Names(ExpressionScope.At(report, after)));
        }

        /// <summary>
        /// A data source is seen by what follows it, and by page header and footer (they run after the body); parameters of the
        /// host come with their .NET type
        /// </summary>
        [TestMethod]
        public void DataSourcesAndHostParameters()
        {
            var before = Build.Text("before");
            var after = Build.Text("after");
            var footer = Build.Text("footer");
            var report = Build.Report(Build.Band(5, before), new ServiceDataSource { VariableName = "Data", Key = "x" }, Build.Band(5, after));
            report.PageFooter.Add(Build.Band(5, footer));
            var parameters = new Dictionary<string, Type> { ["Order"] = typeof(OrderLine) };

            Assert.IsFalse(Names(ExpressionScope.At(report, before, parameters)).Contains("Data"));
            CollectionAssert.AreEquivalent(new[] { "Data", "Order" }, Names(ExpressionScope.At(report, after, parameters)));
            CollectionAssert.AreEquivalent(new[] { "Data", "Order" }, Names(ExpressionScope.At(report, footer, parameters)));
            var order = ExpressionScope.At(report, after, parameters).Single(n => n.Name == "Order").Type;
            CollectionAssert.AreEquivalent(new[] { "Amount", "Article" }, order.Members.Select(n => n.Name).ToArray());
        }

        /// <summary>
        /// Variables at the start, members after a dot; the part typed so far is replaced
        /// </summary>
        [TestMethod]
        public void CompletesVariablesAndMembers()
        {
            var (report, _, body, _, _) = SampleReport();
            var scope = ExpressionScope.At(report, body);

            var root = ExpressionCompletion.Complete("Cu", 2, ReportExpressionKind.Expression, scope);
            Assert.AreEqual(0, root.Start);
            Assert.IsTrue(root.Items.Any(n => n.Label == "Customer" && n.Kind == CompletionKind.Variable));
            Assert.IsTrue(root.Items.Any(n => n.Label == "true"));

            var members = ExpressionCompletion.Complete("!Line.Ar", 8, ReportExpressionKind.Expression, scope);
            Assert.AreEqual(6, members.Start);
            Assert.AreEqual(8, members.End);
            Assert.IsTrue(members.Items.Any(n => n.Label == "Article" && n.Kind == CompletionKind.Member));
        }

        /// <summary>
        /// In a text: suggestions only inside a placeholder; page placeholders; formats after the colon by type
        /// </summary>
        [TestMethod]
        public void CompletesInTemplates()
        {
            var (report, _, body, _, _) = SampleReport();
            var scope = ExpressionScope.At(report, body);

            Assert.AreEqual(0, ExpressionCompletion.Complete("Total ", 6, ReportExpressionKind.Template, scope).Items.Count, "outside a placeholder");
            Assert.AreEqual(0, ExpressionCompletion.Complete("{{Li", 4, ReportExpressionKind.Template, scope).Items.Count, "escaped brace");
            Assert.AreEqual(0, ExpressionCompletion.Complete("{Line} x", 8, ReportExpressionKind.Template, scope).Items.Count, "after a closed placeholder");

            var inside = ExpressionCompletion.Complete("Total {Line.Am", 14, ReportExpressionKind.Template, scope);
            Assert.AreEqual(12, inside.Start);
            Assert.IsTrue(inside.Items.Any(n => n.Label == "Amount"));
            Assert.IsTrue(ExpressionCompletion.Complete("Page {#", 7, ReportExpressionKind.Template, scope).Items.Any(n => n.Label == "#PageCount"));

            var date = ExpressionCompletion.Complete("{Customer.Since:", 16, ReportExpressionKind.Template, scope);
            Assert.AreEqual(16, date.Start);
            Assert.IsTrue(date.Items.Any(n => n.Label == "dd.MM.yyyy" && n.Kind == CompletionKind.Format));
            Assert.IsTrue(ExpressionCompletion.Complete("{Line.Amount:", 13, ReportExpressionKind.Template, scope).Items.Any(n => n.Label == "N2"));
        }

        /// <summary>
        /// Unknown variables and members are found with their position, an unclosed placeholder is an error
        /// </summary>
        [TestMethod]
        public void ChecksExpressions()
        {
            var (report, _, body, _, _) = SampleReport();
            var scope = ExpressionScope.At(report, body);

            Assert.AreEqual(0, ExpressionCompletion.Check("{Customer.Name}, {Line.Amount:N2} {#Page}", ReportExpressionKind.Template, scope).Count);
            Assert.AreEqual(0, ExpressionCompletion.Check("!Line.Article", ReportExpressionKind.Expression, scope).Count);

            var member = ExpressionCompletion.Check("Total {Line.Nope}", ReportExpressionKind.Template, scope).Single();
            Assert.AreEqual(12, member.Start);
            Assert.AreEqual(4, member.Length);
            Assert.AreEqual(DiagnosticSeverity.Warning, member.Severity);

            var variable = ExpressionCompletion.Check("Missing.Name", ReportExpressionKind.Expression, scope).Single();
            Assert.AreEqual(0, variable.Start);
            Assert.AreEqual(7, variable.Length);

            var unclosed = ExpressionCompletion.Check("Total {Line.Amount", ReportExpressionKind.Template, scope).Single();
            Assert.AreEqual(DiagnosticSeverity.Error, unclosed.Severity);
            Assert.AreEqual(6, unclosed.Start);
        }

        /// <summary>
        /// Expression and template properties are found by their attribute, also on extensions
        /// </summary>
        [TestMethod]
        public void ExpressionPropertiesByAttribute()
        {
            var text = DesignReflection.PropertiesOf(typeof(TextElement));
            Assert.AreEqual(ReportExpressionKind.Template, text.Single(n => n.Property.Name == "Text").ExpressionKind);
            Assert.AreEqual(ReportExpressionKind.Expression, text.Single(n => n.Property.Name == "VisibleWhen").ExpressionKind);
            Assert.IsNull(text.Single(n => n.Property.Name == "Color").ExpressionKind);
            Assert.AreEqual(ReportExpressionKind.Expression, DesignReflection.PropertiesOf(typeof(LoopElement)).Single(n => n.Property.Name == "Source").ExpressionKind);
        }
    }
}
