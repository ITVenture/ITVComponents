using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Handlers.Impl;

/// <summary>
/// Sends a user with a parked, not yet completed direct-onboarding to "My tenants", where the tenant is created.
/// Before, only the same-browser auto-login led there; a user who confirmed the mail elsewhere and logged in later
/// landed on a start page without any tenant, and the log pointed at permissions instead of the open onboarding.
/// Active when the host calls <c>app.UsePendingSignInSteps()</c>.
/// </summary>
/// <remarks>
/// <para>"Nothing pending" is buffered per user: a pending record is created together with the account, so a user
/// once seen without one does not get one later — and the check runs on every page request.</para>
/// <para>The user is redirected at most once per <see cref="RedirectPause"/>. If the completion keeps failing (it
/// logs its own error on the page), a redirect on every request would lock the user onto that page; in between, a
/// warning keeps the open onboarding visible in the log.</para>
/// </remarks>
internal class PendingOnboardingSignInStep : IPendingSignInStep
{
    /// <summary>The page that completes a parked onboarding.</summary>
    public const string Destination = "/Account/Onboarding/MyTenants";

    private static readonly TimeSpan NothingPendingBuffer = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RedirectPause = TimeSpan.FromMinutes(5);

    private readonly IOnboardingHandler handler;
    private readonly IMemoryCache? cache;
    private readonly ILogger<PendingOnboardingSignInStep> logger;

    public PendingOnboardingSignInStep(IOnboardingHandler handler, ILogger<PendingOnboardingSignInStep> logger, IMemoryCache? cache = null)
    {
        this.handler = handler;
        this.logger = logger;
        this.cache = cache;
    }

    public async Task<string?> GetDestinationAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        var name = user.Identity?.Name;
        if (string.IsNullOrEmpty(name))
        {
            logger.LogDebug("Pending onboarding check skipped: the signed-in principal carries no name.");
            return null;
        }

        var nothingKey = $"ITV.Onboarding.NothingPending:{name}";
        if (cache != null && cache.TryGetValue(nothingKey, out _))
        {
            return null;
        }

        if (!await handler.HasPendingOnboardingAsync(user, cancellationToken))
        {
            cache?.Set(nothingKey, true, NothingPendingBuffer);
            return null;
        }

        var redirectedKey = $"ITV.Onboarding.Redirected:{name}";
        if (cache != null && cache.TryGetValue(redirectedKey, out _))
        {
            logger.LogWarning("Pending onboarding for {User} is still not completed after the redirect to {Destination}; it completes there. If the user was sent there already, check the log of that page for the failure.",
                name, Destination);
            return null;
        }

        cache?.Set(redirectedKey, true, RedirectPause);
        logger.LogWarning("Pending onboarding for {User} not completed yet - the user has no tenant until it is; sending the user to {Destination}, where it completes.",
            name, Destination);
        return Destination;
    }
}
