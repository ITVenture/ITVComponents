using System;
using ITVComponents.WebCoreToolkit.Routing;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    /// <summary>
    /// What code outside Blazor sees of a request whose tenant <c>UseTenantPathPrefix()</c> has moved out of
    /// the path: the tenant through <see cref="DefaultContextUserProvider.RouteData"/>, and no tenant route
    /// matching a segment that is not the request's tenant.
    /// </summary>
    [TestClass]
    public class TenantPathRequestDataTests
    {
        [TestMethod]
        public void DefaultContextUserProvider_Reports_The_Stashed_Tenant()
        {
            var http = PathModeRequest("BKB");
            http.Request.RouteValues["controller"] = "Converter";

            var provider = new DefaultContextUserProvider(new HttpContextAccessor { HttpContext = http }, null);

            Assert.AreEqual("BKB", provider.RouteData["tenant"]);
            Assert.AreEqual("Converter", provider.RouteData["controller"]);
            Assert.IsFalse(http.Request.RouteValues.ContainsKey("tenant"), "reading must not write into the request's route values");
        }

        [TestMethod]
        public void DefaultContextUserProvider_Prefers_The_Stashed_Tenant_Over_A_Route_Value()
        {
            // In path mode a "tenant" route value can only come from a LATER path segment.
            var http = PathModeRequest("BKB");
            http.Request.RouteValues["tenant"] = "Other";

            var provider = new DefaultContextUserProvider(new HttpContextAccessor { HttpContext = http }, null);

            Assert.AreEqual("BKB", provider.RouteData["tenant"]);
        }

        [TestMethod]
        public void DefaultContextUserProvider_Without_Path_Mode_Returns_The_Route_Values()
        {
            var http = new DefaultHttpContext();
            http.Request.RouteValues["tenant"] = "BKB";

            var provider = new DefaultContextUserProvider(new HttpContextAccessor { HttpContext = http }, null);

            Assert.AreSame(http.Request.RouteValues, provider.RouteData);
        }

        [TestMethod]
        public void Tenant_Route_Does_Not_Match_On_A_Validated_Path_Mode_Request()
        {
            // The repository is never asked: FakeSecurityRepository.PermissionScopeExists throws.
            var http = PathModeRequest(null);
            http.RequestServices = new FakeServiceProvider(new FakeSecurityRepository("Foreign"), new FakeUserNameMapper());
            var values = new RouteValueDictionary { ["tenant"] = "Foreign" };

            var matched = new CheckPermissionScopeExists().Match(http, null, "tenant", values, RouteDirection.IncomingRequest);

            Assert.IsFalse(matched);
        }

        private static DefaultHttpContext PathModeRequest(string tenant)
        {
            var http = new DefaultHttpContext();
            http.Items[Global.TenantPathParameterItemKey] = "tenant";
            if (tenant != null)
            {
                http.Items[Global.TenantSegmentItemKey] = tenant;
            }

            return http;
        }
    }
}
