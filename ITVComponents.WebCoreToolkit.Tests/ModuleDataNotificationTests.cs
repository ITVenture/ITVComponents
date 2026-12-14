using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Models;
using ITVComponents.WebCoreToolkit.Navigation;
using ITVComponents.WebCoreToolkit.Navigation.ModuleData;
using ITVComponents.WebCoreToolkit.Routing;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    /// <summary>
    /// "Die Daten hinter einem Modul haben sich geaendert": wer benachrichtigt wird (Mandant, auf Wunsch seine
    /// Vorfahren, nie die Kinder), und wie das Menue darauf seine Zahl neu zaehlt, ohne sich neu aufzubauen.
    /// Baum: root(1) - branch(2) - shop(3), daneben other(4).
    /// </summary>
    [TestClass]
    public class ModuleDataNotificationTests
    {
        private static readonly FakeHierarchy Hierarchy = new();

        // ---- wer benachrichtigt wird --------------------------------------------------------------------------

        [TestMethod]
        public void TenantOnly_WithoutEscalation()
        {
            var ids = ModuleDataExtensions.ResolveTenants(Hierarchy, "shop", false, "/m");
            CollectionAssert.AreEquivalent(new[] { 3 }, ids.ToArray());
        }

        [TestMethod]
        public void Escalation_AddsAncestors()
        {
            var ids = ModuleDataExtensions.ResolveTenants(Hierarchy, "shop", true, "/m");
            CollectionAssert.AreEquivalent(new[] { 3, 2, 1 }, ids.ToArray());
        }

        [TestMethod]
        public void NoTenant_IsGlobal()
            => Assert.IsNull(ModuleDataExtensions.ResolveTenants(Hierarchy, null, true, "/m"));

        [TestMethod]
        public void UnknownTenant_IsGlobal_NeverNobody()
            => Assert.IsNull(ModuleDataExtensions.ResolveTenants(Hierarchy, "nope", false, "/m"));

        [TestMethod]
        public void NoHierarchy_IsGlobal()
            => Assert.IsNull(ModuleDataExtensions.ResolveTenants(null, "shop", false, "/m"));

        [TestMethod]
        public void ChildrenAreNotConcerned_ModuleDataIsNotInherited()
        {
            var change = new ModuleDataChange("/m", new[] { 2 });
            Assert.IsTrue(change.Concerns("branch", Hierarchy));
            Assert.IsFalse(change.Concerns("shop", Hierarchy));
            Assert.IsFalse(change.Concerns("root", Hierarchy));
            Assert.IsFalse(change.Concerns("other", Hierarchy));
        }

        [TestMethod]
        public void Global_ConcernsEveryone()
        {
            var change = new ModuleDataChange("/m", null);
            Assert.IsTrue(change.Concerns("shop", Hierarchy));
            Assert.IsTrue(change.Concerns("other", Hierarchy));
        }

        [TestMethod]
        public void UnidentifiableReceiver_IsConcerned()
        {
            var change = new ModuleDataChange("/m", new[] { 2 });
            Assert.IsTrue(change.Concerns("nope", Hierarchy));
            Assert.IsTrue(change.Concerns(null, Hierarchy));
        }

        [TestMethod]
        [DataRow("Calendar/Bookings/")]
        [DataRow("/calendar/bookings")]
        [DataRow(" /Calendar/Bookings ")]
        public void ModuleUrl_ComparedNormalized(string spelling)
            => Assert.IsTrue(new ModuleDataChange("/Calendar/Bookings", null).IsAbout(spelling));

        [TestMethod]
        public void Publish_ReachesSubscriberWithTenants()
        {
            var services = new ServiceCollection()
                .AddModuleDataNotifications()
                .AddSingleton<ITenantHierarchy>(Hierarchy)
                .BuildServiceProvider();
            var received = new BlockingCollection<ModuleDataChange>();
            services.GetRequiredService<IModuleDataNotifier>().Changed += received.Add;

            services.NotifyModuleDataChanged("Calendar/Bookings", "shop", new[] { "Bookings.View" }, "list", escalateUpwards: true);

            Assert.IsTrue(received.TryTake(out var change, 5000), "no change arrived");
            Assert.AreEqual("/Calendar/Bookings", change.ModuleUrl);
            CollectionAssert.AreEquivalent(new[] { 3, 2, 1 }, change.TenantIds.ToArray());
            CollectionAssert.AreEqual(new[] { "Bookings.View" }, change.RequiredPermissions);
            Assert.AreEqual("list", change.ListName);
        }

        [TestMethod]
        public void FailingSubscriber_DoesNotStopTheOthers()
        {
            var services = new ServiceCollection().AddModuleDataNotifications().BuildServiceProvider();
            var notifier = services.GetRequiredService<IModuleDataNotifier>();
            var received = new BlockingCollection<ModuleDataChange>();
            notifier.Changed += _ => throw new InvalidOperationException("receiver broke");
            notifier.Changed += received.Add;

            notifier.Publish(new ModuleDataChange("/m", null));

            Assert.IsTrue(received.TryTake(out _, 5000), "the second subscriber was not reached");
        }

        // ---- das Menue zaehlt neu ------------------------------------------------------------------------------

        [TestMethod]
        public void Refresh_UpdatesNumberAndParentDots()
        {
            var (navigator, source) = Navigator();
            var bookings = navigator.SiteNavigation.Single().Children.Single();
            Assert.AreEqual("2", bookings.CounterVal);
            Assert.AreEqual("...", navigator.SiteNavigation.Single().CounterVal);

            int raised = 0;
            navigator.CountersChanged += (_, _) => raised++;
            source.Values["counter4_Calendar_Bookings"] = null;

            Assert.IsTrue(navigator.RefreshCounters("calendar/bookings"));
            Assert.IsNull(bookings.CounterVal);
            Assert.IsNull(navigator.SiteNavigation.Single().CounterVal, "the dots must go with the number");
            Assert.AreEqual(1, raised);
            Assert.AreEqual(1, source.Builds, "a recount must not rebuild the menu");
        }

        [TestMethod]
        public void Refresh_UnchangedNumber_RaisesNothing()
        {
            var (navigator, _) = Navigator();
            _ = navigator.SiteNavigation;
            int raised = 0;
            navigator.CountersChanged += (_, _) => raised++;

            Assert.IsFalse(navigator.RefreshCounters("/Calendar/Bookings"));
            Assert.AreEqual(0, raised);
        }

        [TestMethod]
        public void Refresh_OtherModule_RunsNoQuery()
        {
            var (navigator, source) = Navigator();
            _ = navigator.SiteNavigation;
            source.Reads.Clear();

            Assert.IsFalse(navigator.RefreshCounters("/Something/Else"));
            Assert.AreEqual(0, source.Reads.Count);
            Assert.IsFalse(navigator.HasCounter("/Something/Else"));
            Assert.IsTrue(navigator.HasCounter("/Calendar/Bookings"));
        }

        [TestMethod]
        public void Refresh_BeforeBuild_DoesNothing()
        {
            var (navigator, source) = Navigator();
            Assert.IsFalse(navigator.RefreshCounters());
            Assert.AreEqual(0, source.Builds);
        }

        private static (INavigator navigator, FakeBuilder source) Navigator()
        {
            var builder = new FakeBuilder();
            builder.Values["counter4_Calendar_Bookings"] = "2";
            var services = new ServiceCollection()
                .AddSingleton<INavigationBuilder>(builder)
                .AddSingleton<IContextUserProvider, FakeUser>()
                .AddScoped<IAppLink>(_ => null!)
                .UseNavigator()
                .BuildServiceProvider();
            return (services.CreateScope().ServiceProvider.GetRequiredService<INavigator>(), builder);
        }

        private sealed class FakeBuilder : INavigationBuilder, INavigationCounterSource
        {
            public Dictionary<string, string> Values { get; } = new();

            public List<string> Reads { get; } = new();

            public int Builds { get; private set; }

            public NavigationMenu GetNavigationRoot()
            {
                Builds++;
                var root = new NavigationMenu { DisplayName = "root" };
                var parent = new NavigationMenu { DisplayName = "Kalender" };
                var child = new NavigationMenu
                {
                    DisplayName = "Buchungen", Url = "/Calendar/Bookings", ModuleUrl = "/Calendar/Bookings",
                    CounterQueryName = "counter4_Calendar_Bookings"
                };
                child.CounterVal = ReadCounter(child.CounterQueryName);
                parent.Children.Add(child);
                root.Children.Add(parent);
                return root;
            }

            public string ReadCounter(string counterQueryName)
            {
                Reads.Add(counterQueryName);
                return Values.TryGetValue(counterQueryName, out var v) ? v : null;
            }
        }

        private sealed class FakeUser : IContextUserProvider
        {
            public ClaimsPrincipal User => new(new ClaimsIdentity());
            public IDictionary<string, object> RouteData { get; } = new Dictionary<string, object>();
            public string RequestPath => "/Home";
            public IServiceProvider Services => null;
        }

        private sealed class FakeHierarchy : ITenantHierarchy
        {
            private readonly Dictionary<string, int> ids = new(StringComparer.OrdinalIgnoreCase)
            {
                ["root"] = 1, ["branch"] = 2, ["shop"] = 3, ["other"] = 4
            };

            private readonly Dictionary<int, int?> parents = new() { [1] = null, [2] = 1, [3] = 2, [4] = null };

            public int? IdOf(string tenantName) => tenantName != null && ids.TryGetValue(tenantName, out var id) ? id : null;

            public string NameOf(int tenantId) => ids.FirstOrDefault(kv => kv.Value == tenantId).Key;

            public IReadOnlyList<int> AncestorsOf(int tenantId)
            {
                var result = new List<int>();
                while (parents.TryGetValue(tenantId, out var parent) && parent != null)
                {
                    result.Add(parent.Value);
                    tenantId = parent.Value;
                }

                return result;
            }
        }
    }
}
