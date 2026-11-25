using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Blazor.Security;
using ITVComponents.WebCoreToolkit.Models;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    /// <summary>
    /// The tenant switcher: addresses that replace the tenant instead of prepending it, and tenant lists that
    /// look the same for flat and tree hosts.
    /// </summary>
    [TestClass]
    public class TenantSwitcherTests
    {
        [TestMethod]
        public void Path_Mode_Replaces_The_Tenant_Behind_The_Culture_Prefix()
        {
            var url = DefaultTenantSwitcher.ReplaceTenantInBase("/c/de/A/", "A", "B", "Converter/Batch?x=1#top");

            Assert.AreEqual("/c/de/B/Converter/Batch?x=1#top", url);
        }

        [TestMethod]
        public void Path_Mode_Keeps_An_Asset_Segment_In_Front_Of_The_Tenant()
        {
            Assert.AreEqual("/~key/B/page", DefaultTenantSwitcher.ReplaceTenantInBase("/~key/A", "A", "B", "page"));
        }

        [TestMethod]
        public void Path_Mode_Does_Not_Stack_Prefixes_Over_Several_Switches()
        {
            var first = DefaultTenantSwitcher.ReplaceTenantInBase("/A/", "A", "B", "x");
            var second = DefaultTenantSwitcher.ReplaceTenantInBase("/B/", "B", "C", "x");

            Assert.AreEqual("/B/x", first);
            Assert.AreEqual("/C/x", second);
        }

        [TestMethod]
        public void Path_Mode_Without_A_Tenant_In_The_Base_Appends_It()
        {
            // A page served without a tenant prefix (MVC pass-through): the tenant goes where the middleware looks.
            Assert.AreEqual("/B/swagger", DefaultTenantSwitcher.ReplaceTenantInBase("", null, "B", "swagger"));
            Assert.AreEqual("/c/de/B/", DefaultTenantSwitcher.ReplaceTenantInBase("/c/de/", null, "B", ""));
        }

        [TestMethod]
        public void Path_Mode_Compares_The_Current_Tenant_Ignoring_Case()
        {
            Assert.AreEqual("/B/x", DefaultTenantSwitcher.ReplaceTenantInBase("/a/", "A", "B", "x"));
        }

        [TestMethod]
        public void Query_Mode_Puts_The_Tenant_First_And_Keeps_The_Rest()
        {
            Assert.AreEqual("/c/de/Converter/Batch?tenant=B&x=1#top",
                DefaultTenantSwitcher.SetQueryValue("/c/de/Converter/Batch?x=1#top", "tenant", "B"));
        }

        [TestMethod]
        public void Query_Mode_Replaces_An_Existing_Tenant_Value()
        {
            // Replaced in place; the key takes the configured spelling - the scope engine reads it case-insensitively.
            Assert.AreEqual("/p?x=1&tenant=B", DefaultTenantSwitcher.SetQueryValue("/p?x=1&Tenant=A", "tenant", "B"));
        }

        [TestMethod]
        public void Outside_A_Circuit_The_Address_Comes_From_The_Request()
        {
            var http = new DefaultHttpContext();
            http.Request.PathBase = "/c/de/A";
            http.Request.Path = "/Converter/Batch";
            http.Request.QueryString = new QueryString("?x=1");
            http.Items[Global.TenantSegmentItemKey] = "A";

            var switcher = NewSwitcher(http, new FakeSecurityRepository("A", "B"));

            Assert.AreEqual("/c/de/B/Converter/Batch?x=1", switcher.BuildUrlFor("B"));
        }

        [TestMethod]
        public void Start_Page_Outside_A_Circuit_Keeps_The_Prefixes_And_Drops_The_Page()
        {
            var http = new DefaultHttpContext();
            http.Request.PathBase = "/c/de/A";
            http.Request.Path = "/Converter/Batch";
            http.Items[Global.TenantSegmentItemKey] = "A";

            var switcher = NewSwitcher(http, new FakeSecurityRepository("A", "B"));

            Assert.AreEqual("/c/de/B/", switcher.BuildStartUrlFor("B"));
        }

        [TestMethod]
        public async Task Roots_Mark_The_Current_Tenant_And_Expand_Only_Through_This_Instance()
        {
            var http = new DefaultHttpContext();
            http.Items[Global.TenantSegmentItemKey] = "B";
            var repo = TreeRepository();
            var switcher = NewSwitcher(http, repo, route: ("tenant", "B"));

            var roots = await switcher.GetRootsAsync();

            CollectionAssert.AreEqual(new[] { "A", "B" }, roots.Select(n => n.TenantName).ToArray());
            Assert.IsTrue(roots.Single(n => n.TenantName == "B").IsCurrent);
            var children = await switcher.GetChildrenAsync(roots.Single(n => n.TenantName == "A"));
            Assert.AreEqual("A1", children.Single().TenantName);
            CollectionAssert.AreEqual(new[] { 7 }, repo.LastCarriedRoleIds, "the role ids travel server-side");
        }

        [TestMethod]
        public async Task A_Failing_Repository_Yields_An_Empty_List()
        {
            var switcher = NewSwitcher(new DefaultHttpContext(), new FakeSecurityRepository("A") { FailTenantTree = true });

            var roots = await switcher.GetRootsAsync();

            Assert.AreEqual(0, roots.Count);
        }

        private static DefaultTenantSwitcher NewSwitcher(HttpContext http, ISecurityRepository repo, (string key, string value)? route = null)
        {
            var ctx = TestSecurity.AuthenticatedContext(repo, route);
            var services = (FakeServiceProvider)ctx.Services;
            services.ContextUser = ctx;
            var options = Microsoft.Extensions.Options.Options.Create(new ScopedPermissionScopeOptions
            {
                RouteOverrideParam = "tenant",
                TenantSource = TenantSource.PathSegment
            });
            return new DefaultTenantSwitcher(new UninitializedNavigation(), new HttpContextAccessor { HttpContext = http },
                options, services, NullLogger<DefaultTenantSwitcher>.Instance);
        }

        /// <summary>Two roots, one of them with a child that needs the carried role ids.</summary>
        private static FakeSecurityRepository TreeRepository()
        {
            var repo = new FakeSecurityRepository("A", "B")
            {
                RootTenants = new[]
                {
                    new TenantTreeNode { TenantId = 1, TenantName = "A", DisplayName = "A", HasAccessibleChildren = true, CarriedRoleIds = new[] { 7 } },
                    new TenantTreeNode { TenantId = 2, TenantName = "B", DisplayName = "B" }
                }
            };
            repo.ChildTenants[1] = new[] { new TenantTreeNode { TenantId = 3, ParentTenantId = 1, TenantName = "A1", DisplayName = "A1" } };
            return repo;
        }

        /// <summary>A navigation manager outside a circuit: never initialized, so every read throws.</summary>
        private sealed class UninitializedNavigation : NavigationManager
        {
        }
    }
}
