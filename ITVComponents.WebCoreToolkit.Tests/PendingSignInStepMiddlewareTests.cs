#nullable enable
using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    /// <summary>
    /// The middleware behind <c>UsePendingSignInSteps()</c> sends a signed-in user to a pending step (e.g. the
    /// completion of a registration) on page requests — and leaves everything else alone: anonymous requests, the
    /// account pages, the Blazor circuit, static files, API calls (Issue MiniStore-Onboarding-PendingNotCompletedAfterLogin).
    /// </summary>
    [TestClass]
    public class PendingSignInStepMiddlewareTests
    {
        private sealed class FixedStep : IPendingSignInStep
        {
            private readonly Func<string?> answer;
            public int Calls;

            public FixedStep(Func<string?> answer) => this.answer = answer;

            public Task<string?> GetDestinationAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
            {
                Calls++;
                return Task.FromResult(answer());
            }
        }

        private static (RequestDelegate pipeline, IServiceProvider services) Build(params IPendingSignInStep[] steps)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddOptions();
            foreach (var step in steps)
            {
                services.AddSingleton(step);
            }

            var provider = services.BuildServiceProvider();
            var app = new ApplicationBuilder(provider);
            app.UsePendingSignInSteps();
            app.Run(ctx =>
            {
                ctx.Items["reached"] = true;
                return Task.CompletedTask;
            });
            return (app.Build(), provider);
        }

        private static DefaultHttpContext Request(IServiceProvider services, string path, bool signedIn = true, string accept = "text/html,application/xhtml+xml", string method = "GET")
        {
            var ctx = new DefaultHttpContext { RequestServices = services };
            ctx.Request.Method = method;
            ctx.Request.Path = path;
            ctx.Request.Headers.Accept = accept;
            ctx.User = signedIn
                ? new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(System.Security.Claims.ClaimTypes.Name, "n.b@example.org") }, "Test"))
                : new ClaimsPrincipal(new ClaimsIdentity());
            return ctx;
        }

        [TestMethod]
        public async Task PageRequestOfASignedInUserIsRedirectedToThePendingStep()
        {
            var (pipeline, services) = Build(new FixedStep(() => "/Account/Onboarding/MyTenants"));
            var ctx = Request(services, "/");

            await pipeline(ctx);

            Assert.AreEqual(StatusCodes.Status302Found, ctx.Response.StatusCode);
            Assert.AreEqual("/Account/Onboarding/MyTenants", ctx.Response.Headers.Location.ToString());
            Assert.IsFalse(ctx.Items.ContainsKey("reached"));
        }

        [TestMethod]
        public async Task TheRedirectKeepsThePathBase()
        {
            var (pipeline, services) = Build(new FixedStep(() => "/Account/Onboarding/MyTenants"));
            var ctx = Request(services, "/orders");
            ctx.Request.PathBase = "/c/de-CH";

            await pipeline(ctx);

            Assert.AreEqual("/c/de-CH/Account/Onboarding/MyTenants", ctx.Response.Headers.Location.ToString());
        }

        [TestMethod]
        public async Task NonPageRequestsAndAnonymousUsersPassWithoutAsking()
        {
            var step = new FixedStep(() => "/Account/Onboarding/MyTenants");
            var (pipeline, services) = Build(step);

            foreach (var ctx in new[]
                     {
                         Request(services, "/", signedIn: false),
                         Request(services, "/Account/Login"),
                         Request(services, "/Account/Onboarding/MyTenants"),
                         Request(services, "/_blazor/negotiate"),
                         Request(services, "/_framework/blazor.web.js"),
                         Request(services, "/css/site.css"),
                         Request(services, "/orders", accept: "application/json"),
                         Request(services, "/orders", method: "POST")
                     })
            {
                await pipeline(ctx);
                Assert.IsTrue(ctx.Items.ContainsKey("reached"), $"{ctx.Request.Method} {ctx.Request.Path} must pass");
            }

            Assert.AreEqual(0, step.Calls, "the steps are only asked for page requests of signed-in users");
        }

        [TestMethod]
        public async Task NothingPendingOrAFailingStepServesThePage()
        {
            var (pipeline, services) = Build(new FixedStep(() => null), new FixedStep(() => throw new InvalidOperationException("db down")));
            var ctx = Request(services, "/");

            await pipeline(ctx);

            Assert.IsTrue(ctx.Items.ContainsKey("reached"));
        }

        [TestMethod]
        public async Task ANonLocalDestinationIsIgnored()
        {
            var (pipeline, services) = Build(new FixedStep(() => "//evil.example.org/x"), new FixedStep(() => "https://evil.example.org"));
            var ctx = Request(services, "/");

            await pipeline(ctx);

            Assert.IsTrue(ctx.Items.ContainsKey("reached"));
        }
    }
}
