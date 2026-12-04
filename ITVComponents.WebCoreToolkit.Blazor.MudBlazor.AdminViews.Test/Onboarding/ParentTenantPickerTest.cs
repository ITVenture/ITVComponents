using System;
using System.Globalization;
using System.Linq;
using Bunit;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Components.Shared;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Handlers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MudBlazor.Services;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test.Onboarding
{
    /// <summary>
    /// Stellung eines neuen Mandanten im Baum: oberste Ebene oder unter einem eigenen Mandanten (Leitfaden §136).
    /// </summary>
    [TestClass]
    public class ParentTenantPickerTest : BunitContext
    {
        private CultureInfo? previousCulture;

        private static readonly TenantPickerItem[] Own =
        {
            new(1, "Holding"),
            new(2, "Branch North", 1),
            new(3, "Branch South", 1),
            new(4, "Shop North", 2),
            new(9, "Other company")
        };

        [TestInitialize]
        public void Arrange()
        {
            previousCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            JSInterop.Mode = JSRuntimeMode.Loose;
            Services.AddMudServices();
            Services.AddLocalization(o => o.ResourcesPath = "Resources");
        }

        [TestCleanup]
        public void Restore() => CultureInfo.CurrentUICulture = previousCulture!;

        [TestMethod]
        public void Tree_FollowsTheParents_WithinTheList()
        {
            var tree = ParentTenantPicker.BuildTree(Own);

            CollectionAssert.AreEqual(new[] { 1, 9 }, tree.Select(n => n.Value).ToArray());
            var holding = tree.First();
            CollectionAssert.AreEqual(new[] { 2, 3 }, holding.Children!.Select(n => n.Value).ToArray());
            Assert.AreEqual(4, holding.Children!.First().Children!.Single().Value);
            Assert.IsNull(tree.Last().Children);
        }

        [TestMethod]
        public void Tree_ShowsEntriesWithAParentOutsideTheList_AtTheTop_AndSurvivesACycle()
        {
            var tree = ParentTenantPicker.BuildTree(new TenantPickerItem[] { new(5, "Orphan", 77), new(6, "A", 7), new(7, "B", 6) });

            CollectionAssert.AreEqual(new[] { 5 }, tree.Select(n => n.Value).ToArray(),
                "A cycle has no top; it is dropped instead of looping.");
        }

        [TestMethod]
        public void TopLevel_IsTheDefault_AndNamesTheConfiguredDefaultParent()
        {
            var cut = Render<ParentTenantPicker>(p => p
                .Add(x => x.Items, Own)
                .Add(x => x.TopLevelParent, "ADM"));

            StringAssert.Contains(cut.Markup, "Top-level tenant");
            StringAssert.Contains(cut.Markup, "it is created below \"ADM\"");
            Assert.AreEqual(0, cut.FindAll(".mud-input-control input[readonly]").Count, "No tree while top level is chosen.");
        }

        [TestMethod]
        public void Required_OffersNoTopLevel_AndPreselectsTheFirstRoot()
        {
            int? picked = null;
            var cut = Render<ParentTenantPicker>(p => p
                .Add(x => x.Items, Own)
                .Add(x => x.ParentRequired, true)
                .Add(x => x.ValueChanged, v => picked = v));

            Assert.AreEqual(1, picked);
            Assert.IsFalse(cut.Markup.Contains("Top-level tenant", StringComparison.Ordinal));
        }

        [TestMethod]
        public void WithoutOwnTenants_BelowIsDisabled()
        {
            var cut = Render<ParentTenantPicker>(p => p.Add(x => x.Items, Array.Empty<TenantPickerItem>()));

            Assert.AreEqual(1, cut.FindAll("input[type=radio][disabled]").Count);
        }
    }
}
