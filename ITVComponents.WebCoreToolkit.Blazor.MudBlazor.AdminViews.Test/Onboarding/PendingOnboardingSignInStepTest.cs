using System;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Handlers;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Handlers.Impl;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test.Onboarding
{
    /// <summary>
    /// Ein offenes Direkt-Onboarding fuehrt nach "Meine Mandanten", wo der Mandant entsteht
    /// (Issue MiniStore-Onboarding-PendingNotCompletedAfterLogin).
    /// </summary>
    [TestClass]
    public class PendingOnboardingSignInStepTest
    {
        /// <summary>
        /// Attrappe nur fuer <see cref="IOnboardingHandler.HasPendingOnboardingAsync"/>; jeder andere Aufruf ist ein
        /// Testfehler. So muss der grosse Vertrag nicht nachgebaut werden und bleibt bei Erweiterungen kompilierbar.
        /// </summary>
        public class HandlerProxy : DispatchProxy
        {
            public Func<bool> Pending = () => false;
            public int Calls;

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                if (targetMethod?.Name == nameof(IOnboardingHandler.HasPendingOnboardingAsync))
                {
                    Calls++;
                    return Task.FromResult(Pending());
                }

                throw new NotSupportedException($"{targetMethod?.Name} is not expected here.");
            }
        }

        private static (PendingOnboardingSignInStep step, HandlerProxy handler) Create(bool pending, IMemoryCache? cache)
        {
            var handler = DispatchProxy.Create<IOnboardingHandler, HandlerProxy>();
            var proxy = (HandlerProxy)(object)handler;
            proxy.Pending = () => pending;
            return (new PendingOnboardingSignInStep(handler, NullLogger<PendingOnboardingSignInStep>.Instance, cache), proxy);
        }

        private static ClaimsPrincipal User(string name = "n.b@example.org")
            => new(new ClaimsIdentity(new[] { new Claim(System.Security.Claims.ClaimTypes.Name, name) }, "Test"));

        [TestMethod]
        public async Task OpenOnboardingLeadsToMyTenants()
        {
            var (step, _) = Create(true, new MemoryCache(new MemoryCacheOptions()));
            Assert.AreEqual(PendingOnboardingSignInStep.Destination, await step.GetDestinationAsync(User()));
        }

        [TestMethod]
        public async Task NothingPendingIsBufferedPerUser()
        {
            var cache = new MemoryCache(new MemoryCacheOptions());
            var (step, handler) = Create(false, cache);

            Assert.IsNull(await step.GetDestinationAsync(User()));
            Assert.IsNull(await step.GetDestinationAsync(User()));
            Assert.AreEqual(1, handler.Calls, "the answer 'nothing pending' is buffered");

            Assert.IsNull(await step.GetDestinationAsync(User("other@example.org")));
            Assert.AreEqual(2, handler.Calls, "per user, not globally");
        }

        [TestMethod]
        public async Task AFailingCompletionDoesNotLockTheUserOntoThePage()
        {
            // Bleibt der Abschluss haengen, darf nicht jeder Seitenaufruf wieder nach "Meine Mandanten" fuehren.
            var (step, _) = Create(true, new MemoryCache(new MemoryCacheOptions()));

            Assert.AreEqual(PendingOnboardingSignInStep.Destination, await step.GetDestinationAsync(User()));
            Assert.IsNull(await step.GetDestinationAsync(User()), "within the pause the user may go elsewhere");
        }

        [TestMethod]
        public async Task WithoutCacheEveryRequestAsks()
        {
            var (step, handler) = Create(false, null);
            await step.GetDestinationAsync(User());
            await step.GetDestinationAsync(User());
            Assert.AreEqual(2, handler.Calls);
        }
    }
}
