using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Blazor.Extensions;
using ITVComponents.WebCoreToolkit.Blazor.Security;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Models;
using ITVComponents.WebCoreToolkit.Security;
using ITVComponents.WebCoreToolkit.Security.UserScopes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    /// <summary>
    /// A host running MVC and Blazor side by side registers both permission-scope strategies easily. These
    /// tests pin down which one serves, that the choice is visible at startup, and that the eligible scopes
    /// the path middleware already looked up are not read from the database a second time in the same request.
    /// </summary>
    [TestClass]
    public class PermissionScopeMixedHostTests
    {
        [TestMethod]
        public void Blazor_Scope_Replaces_A_Cookie_Scope_Registered_Before()
        {
            var services = new ServiceCollection();
            services.UseCookiePermissionScope(_ => { });
            services.AddBlazorPermissionScope(_ => { });

            var registrations = services.Where(d => d.ServiceType == typeof(IPermissionScope)).ToArray();
            Assert.AreEqual(1, registrations.Length);
            Assert.AreEqual(typeof(ScopedPermissionScope), registrations[0].ImplementationType);
        }

        [TestMethod]
        public async Task Report_Names_The_Single_Active_Strategy()
        {
            var services = new ServiceCollection();
            services.UseCookiePermissionScope(_ => { });
            services.AddBlazorPermissionScope(_ => { });
            var log = new CapturingLogger();

            await new PermissionScopeRegistrationReport(services, log).StartAsync(CancellationToken.None);

            var entry = log.Entries.Single();
            Assert.AreEqual(LogLevel.Information, entry.Level);
            StringAssert.Contains(entry.Message, nameof(ScopedPermissionScope));
        }

        [TestMethod]
        public async Task Report_Warns_When_A_Strategy_Is_Registered_After_The_Blazor_Scope()
        {
            // The order is often decided by web parts and not visible in code - the log has to say it.
            var services = new ServiceCollection();
            services.AddBlazorPermissionScope(_ => { });
            services.UseCookiePermissionScope(_ => { });
            var log = new CapturingLogger();

            await new PermissionScopeRegistrationReport(services, log).StartAsync(CancellationToken.None);

            var entry = log.Entries.Single();
            Assert.AreEqual(LogLevel.Warning, entry.Level);
            StringAssert.Contains(entry.Message, nameof(CookiePermissionScope));
            StringAssert.Contains(entry.Message, nameof(ScopedPermissionScope));
        }

        [TestMethod]
        public void Report_Is_Registered_Once()
        {
            var services = new ServiceCollection();
            services.UseCookiePermissionScope(_ => { });
            services.AddBlazorPermissionScope(_ => { });

            Assert.AreEqual(1, services.Count(d => d.ServiceType == typeof(PermissionScopeRegistrationReport)));
            Assert.AreEqual(1, services.Count(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)));
        }

        [TestMethod]
        public void Scope_Uses_The_Eligible_Scopes_The_Request_Already_Looked_Up()
        {
            var repo = new FakeSecurityRepository("TenantA", "TenantB");
            var ctx = TestSecurity.AuthenticatedContext(repo, route: ("tenant", "TenantB"));
            var http = new DefaultHttpContext();
            ((FakeServiceProvider)ctx.Services).HttpContextAccessor = new HttpContextAccessor { HttpContext = http };
            RequestEligibleScopes.Store(http, LabelsOf("tester"), Scopes("TenantA", "TenantB"));

            var scope = NewScope(ctx);

            Assert.AreEqual("TenantB", scope.PermissionPrefix);
            Assert.AreEqual(0, repo.EligibleScopeQueries);
            Assert.IsFalse(http.Items.ContainsKey(RequestEligibleScopes.ItemKey), "the hand-over is one-shot");
        }

        [TestMethod]
        public void Scope_Ignores_Eligible_Scopes_Looked_Up_For_Someone_Else()
        {
            var repo = new FakeSecurityRepository("TenantA");
            var ctx = TestSecurity.AuthenticatedContext(repo, route: ("tenant", "TenantB"));
            var http = new DefaultHttpContext();
            ((FakeServiceProvider)ctx.Services).HttpContextAccessor = new HttpContextAccessor { HttpContext = http };
            RequestEligibleScopes.Store(http, LabelsOf("somebody-else"), Scopes("TenantA", "TenantB"));

            var scope = NewScope(ctx);

            Assert.AreEqual("TenantA", scope.PermissionPrefix);
            Assert.AreEqual(1, repo.EligibleScopeQueries);
        }

        [TestMethod]
        public void Stored_Scopes_Are_Taken_At_Most_Once()
        {
            var http = new DefaultHttpContext();
            RequestEligibleScopes.Store(http, LabelsOf("tester"), Scopes("TenantA"));

            Assert.IsTrue(RequestEligibleScopes.TryTake(http, LabelsOf("tester"), out var first));
            Assert.AreEqual("TenantA", first.Single().ScopeName);
            Assert.IsFalse(RequestEligibleScopes.TryTake(http, LabelsOf("tester"), out _));
        }

        [TestMethod]
        public void Identity_Comparison_Treats_A_Missing_Authentication_Type_Like_An_Empty_One()
        {
            // The middleware writes "" where the engine writes null for the same identity.
            var http = new DefaultHttpContext();
            RequestEligibleScopes.Store(http, new[] { new AuthTypeUserLabels { AuthenticationType = "", UserLabels = new[] { "tester" } } }, Scopes("TenantA"));

            Assert.IsTrue(RequestEligibleScopes.TryTake(http, new[] { new AuthTypeUserLabels { AuthenticationType = null, UserLabels = new[] { "tester" } } }, out _));
        }

        private static ScopedPermissionScope NewScope(IContextUserProvider ctx)
        {
            var options = Microsoft.Extensions.Options.Options.Create(new ScopedPermissionScopeOptions { RouteOverrideParam = "tenant" });
            return new ScopedPermissionScope(ctx, options, NullLogger<ScopedPermissionScope>.Instance);
        }

        private static AuthTypeUserLabels[] LabelsOf(string label)
            => new[] { new AuthTypeUserLabels { AuthenticationType = TestSecurity.AuthType, UserLabels = new[] { label } } };

        private static ScopeInfo[] Scopes(params string[] names)
            => names.Select(n => new ScopeInfo { ScopeName = n, ScopeDisplayName = n }).ToArray();

        private sealed class CapturingLogger : ILogger<PermissionScopeRegistrationReport>
        {
            public List<(LogLevel Level, string Message)> Entries { get; } = new();

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
                => Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
