using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Models;
using ITVComponents.WebCoreToolkit.Security;
using ITVComponents.WebCoreToolkit.Security.SharedAssets;
using ITVComponents.WebCoreToolkit.Security.UserScopes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITVComponents.WebCoreToolkit.Blazor.Security
{
    /// <summary>
    /// Validates the first URL path segment in <see cref="TenantSource.PathSegment"/> mode against the
    /// authenticated user's eligible scopes BEFORE Blazor renders. Eliminates the need for hosts to write
    /// their own tenant-segment validation: an unknown or non-eligible segment yields a 404; the root
    /// ("/") redirects to the default eligible scope; auth/static/Blazor-internal paths are skipped; the
    /// validated segment is stashed in <see cref="HttpContext.Items"/> under <see cref="TenantSegmentItemKey"/>
    /// so <see cref="TenantBaseHref"/> can emit the matching <c>&lt;base href&gt;</c>.
    /// <para>
    /// Configured entirely through <see cref="ScopedPermissionScopeOptions"/>: <c>RouteOverrideParam</c>,
    /// <c>TenantSource</c>, <c>AuthPathExclusions</c>. No-op when <c>TenantSource</c> is not
    /// <see cref="TenantSource.PathSegment"/>.
    /// </para>
    /// </summary>
    public sealed class TenantPathPrefixMiddleware
    {
        /// <summary>
        /// Key under which the validated tenant segment is stored in <see cref="HttpContext.Items"/>. Lives in
        /// the core package (<see cref="Global.TenantSegmentItemKey"/>) so code without a Blazor reference -
        /// <c>DefaultContextUserProvider</c>, the route constraint - can read it; kept here for existing callers.
        /// </summary>
        public const string TenantSegmentItemKey = Global.TenantSegmentItemKey;

        /// <summary>
        /// Guards the "UseSharedAssetPath() is missing or too late" message: the cause is a startup
        /// configuration and does not change at runtime, so it is worth exactly one line per process.
        /// </summary>
        private static int assetPipelineOrderWarned;

        private readonly RequestDelegate next;
        private readonly IOptions<ScopedPermissionScopeOptions> options;
        private readonly ILogger<TenantPathPrefixMiddleware> logger;

        public TenantPathPrefixMiddleware(RequestDelegate next, IOptions<ScopedPermissionScopeOptions> options, ILogger<TenantPathPrefixMiddleware> logger)
        {
            this.next = next;
            this.options = options;
            this.logger = logger;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            var opts = options.Value;
            if (opts.TenantSource != TenantSource.PathSegment
                || string.IsNullOrEmpty(opts.RouteOverrideParam))
            {
                await next(context);
                return;
            }

            var path = context.Request.Path.Value ?? "/";

            // Skip Blazor internals (/_blazor, /_framework, /_content/...) and host-configured exclusions
            // (auth endpoints, callback URLs, etc.). Conventional static-file paths are NOT covered here: the
            // default AuthPathExclusions hold auth routes only, and fingerprinted assets in the web root
            // ("/app.<hash>.css") have no directory prefix a host could enter anyway. They are handled where
            // the 404 is decided instead — see the file check further down.
            if (path.StartsWith("/_", StringComparison.Ordinal)
                || IsExcluded(path, opts.AuthPathExclusions))
            {
                await next(context);
                return;
            }

            // A status-code re-execution (UseStatusCodePagesWithReExecute) carries the error path the HOST
            // configured — typically "/not-found" — not one the user asked for. Validating THAT against the
            // eligible scopes turns the error page itself into an error: the visitor gets this middleware's
            // bare 404 instead of the designed page, and the circuit is gone. Letting it through is safe
            // precisely because the path is not user-controlled; the diagnostics middleware sets it.
            // The original path is logged, because it is the one piece of information the error page cannot
            // show and the only hint at WHAT was actually missing — typically a sub-resource of a page that
            // itself rendered fine. Information, not Warning: a missing asset is an application matter, not
            // a failure of the tenant resolution.
            var reExecute = context.Features.Get<IStatusCodeReExecuteFeature>();
            if (reExecute != null)
            {
                logger.LogInformation(
                    "TenantPathPrefix: passing through the status-code re-execution to {Path}; the request that actually failed was {OriginalPath}{OriginalQuery}.",
                    path, reExecute.OriginalPath, reExecute.OriginalQueryString);
                await next(context);
                return;
            }

            var user = context.User;
            if (user?.Identity == null || !user.Identity.IsAuthenticated)
            {
                // An anonymous shared-asset link has its principal, it just does not have it YET: the asset
                // scheme is only reached through the authorization policy, which needs an endpoint, which
                // needs routing - and routing happens after this middleware. So the request would arrive
                // here anonymous, keep its tenant segment, and 404 before any asset logic ever runs. Asking
                // the scheme directly is what turns that into the ordinary case one line further down.
                user = await AuthenticateSharedAssetAsync(context, opts, path);
            }

            if (user?.Identity == null || !user.Identity.IsAuthenticated)
            {
                // Let downstream [Authorize] / authentication challenge decide; the segment will be
                // re-validated after sign-in when the user lands here again.
                await next(context);
                return;
            }

            var mapper = context.RequestServices.GetService<IUserNameMapper>();
            var repo = context.RequestServices.GetService<ISecurityRepository>();
            if (mapper == null || repo == null)
            {
                logger.LogWarning("TenantPathPrefix: skipping validation; IUserNameMapper or ISecurityRepository not in DI.");
                await next(context);
                return;
            }

            // Stored for the scope engine of this request: a strategy without a persisted token would
            // otherwise ask the database the same question again right after routing.
            var eligible = ResolveEligibleScopes(user, mapper, repo, context);
            if (eligible.Length == 0)
            {
                // An authenticated user who is a member of no tenant has no tenant segment to validate or strip.
                // Don't lock them out here: let the request flow through to the tenant-neutral pages that only
                // require a signed-in user (Home, account management, …). The scope engine resolves them to a
                // null scope, so any page that genuinely needs an active tenant enforces that itself — its
                // permission/feature checks (SecureView, [Authorize] policies, …) fail against the null scope
                // and that module responds 403/redirect. Keeping the middleware transparent here makes
                // tenant-gating a per-module concern instead of an all-or-nothing gate at the front door.
                if (SharedAssetPathMiddleware.HasRun(context))
                {
                    // Fuer einen gewoehnlichen Benutzer ohne Mandanten ist das ein Alltagszustand. Traegt
                    // die Anfrage aber einen Asset-Abschnitt, ist es die letzte Abzweigung vor einem 404,
                    // dem man nichts von einer Freigabe ansieht - und ein Host mit den ueblichen
                    // Log-Filtern saehe an dieser Stelle sonst gar nichts.
                    logger.LogWarning(
                        "TenantPathPrefix: {Path} carries a shared-asset segment, but its principal has no eligible scope - the tenant segment stays in the path and the request will 404. The asset's tenant reaches this point through the asset security repository; check that ISecurityRepository is registered via GetAssetSecurityRepository.",
                        path);
                }
                else
                {
                    logger.LogDebug("TenantPathPrefix: authenticated user has no eligible scopes; passing {Path} through untouched", path);
                }

                await next(context);
                return;
            }

            // From here on the first segment of this request has been validated against the eligible scopes:
            // either it is stripped below, or it is no tenant and stays (pass-through), or the request ends.
            // Either way its tenant is not in the path any more - see Global.TenantPathParameterItemKey.
            context.Items[Global.TenantPathParameterItemKey] = opts.RouteOverrideParam;

            var firstSegment = ExtractFirstSegment(path);
            if (string.IsNullOrEmpty(firstSegment))
            {
                // URL is "/" → redirect to the user's default scope so the rest of the app boots inside a
                // valid tenant context. The default is the one the host configured: once the redirect has
                // put a tenant into the URL, the route override wins on every later request, so this is the
                // ONLY place the DefaultScopeExpression ever gets a say in path mode.
                var defaultScope = ResolveDefaultScope(context, opts, eligible);
                // PathBase gehoert davor. Root-absolut geredirected verlaesst die Antwort jeden Praefix,
                // den eine vorgelagerte Middleware bereits aus dem Pfad genommen hat - die Kultur aus
                // UseCulturePath(), den Asset-Abschnitt, ein virtuelles Verzeichnis -, und der Besucher
                // landet unbemerkt ausserhalb des Kontextes, in dem er seinen Link geoeffnet hat.
                var basePath = context.Request.PathBase.Value ?? string.Empty;
                context.Response.Redirect($"{basePath}/{defaultScope}/", permanent: false);
                return;
            }

            if (!eligible.Any(s => string.Equals(s.ScopeName, firstSegment, StringComparison.Ordinal)))
            {
                // A file is not a tenant. Every page delivered WITHOUT a prefix — and that is the whole
                // /Account/ area, which the exclusions above hand through untouched — has its browser ask for
                // "/app.<hash>.css", "/lib/…", "/js/…", "/favicon.png" exactly like this, and answering those
                // with 404 costs that page its styling, its icon font and its script while nothing but the
                // server log shows an error. Rejecting them protects nothing: a file says nothing about which
                // tenants exist, and what does not exist the static file handling answers with its own 404.
                // The check belongs HERE and not next to the "/_" exclusion at the top: up there it would also
                // catch "/{tenant}/app.css", whose prefix must still be stripped, or MapStaticAssets looks for
                // a file that does not exist under that path. HasExtension only looks at the last segment, so
                // a tenant-shaped segment carrying a dot ("/othertenant.ch/page") still takes the 404 below.
                if (System.IO.Path.HasExtension(path))
                {
                    logger.LogDebug(
                        "TenantPathPrefix: {Path} looks like a file and its first segment '{Segment}' is no eligible scope; passing it to the static file handling instead of answering 404. The page behind it was delivered without a tenant prefix.",
                        path, firstSegment);
                    await next(context);
                    return;
                }

                if (opts.UnknownSegmentHandling == UnknownTenantSegmentHandling.PassThrough)
                {
                    // A host that serves its own pages without a tenant prefix (MVC controllers, swagger,
                    // hubs, callbacks) next to the tenant-prefixed Blazor pages: whatever is not a tenant
                    // of this user is the host's to answer. The path stays as it is. Tenant isolation does
                    // not depend on the 404: a {tenant:permissionScope} route refuses to match on this
                    // request (TenantPathParameterItemKey is set), so a foreign tenant segment cannot be
                    // routed as a tenant and ends in the same 404 as a segment that names nothing.
                    logger.LogDebug(
                        "TenantPathPrefix: first segment '{Segment}' of {Path} is no eligible scope; passing the request through unchanged (UnknownSegmentHandling = PassThrough).",
                        firstSegment, path);
                    await next(context);
                    return;
                }

                // Same response whether the tenant doesn't exist or the user just isn't eligible — no
                // information leak about which tenants exist. The *log* may say more, though: see below.
                LogRejectedSegment(context, path, firstSegment, eligible);
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            context.Items[TenantSegmentItemKey] = firstSegment;

            // Strip the tenant segment from Request.Path and append it to Request.PathBase — same
            // shape as app.UsePathBase, but per-tenant. Without the strip, endpoint routing would
            // look for @page "/{tenant}/foo" instead of @page "/foo", and every page 404'd. With the
            // PathBase set, Blazor's NavigationManager / link-generation stay tenant-aware downstream
            // (relative redirects automatically carry the prefix).
            var prefix = "/" + firstSegment;
            context.Request.PathBase = context.Request.PathBase.Add(new PathString(prefix));
            context.Request.Path = path.Length > prefix.Length
                ? new PathString(path.Substring(prefix.Length))
                : new PathString("/");

            await next(context);
        }

        /// <summary>
        /// Fetches the principal of an anonymous shared-asset link for a request that arrived unauthenticated.
        /// Only ever asked when the asset middleware has already recognized a segment for this request, so a
        /// host without shared assets never reaches the scheme lookup at all.
        /// <para>
        /// Silence is the one outcome this must not produce. Both ways this can come up empty - the segment
        /// was never processed (<c>UseSharedAssetPath()</c> missing or registered too late), or the scheme
        /// answered with nothing - end in the same symptom: a 404 from routing that mentions no asset
        /// anywhere. Each of them says so in the log, once resp. per request.
        /// </para>
        /// </summary>
        /// <param name="context">the current request</param>
        /// <param name="opts">the scope options, carrying the scheme name to ask</param>
        /// <param name="path">the request path, for the log messages</param>
        /// <returns>the asset principal when one could be established, otherwise the unchanged current user</returns>
        private async Task<ClaimsPrincipal> AuthenticateSharedAssetAsync(HttpContext context, ScopedPermissionScopeOptions opts, string path)
        {
            if (SharedAssetPathMiddleware.HasUnprocessedSegment(context)
                && Interlocked.Exchange(ref assetPipelineOrderWarned, 1) == 0)
            {
                logger.LogError(
                    "TenantPathPrefix: request {Path} still carries an unprocessed shared-asset segment. UseSharedAssetPath() is either missing or registered too late: it must run BEFORE UseStaticFiles, UseAuthentication, UseRouting and UseTenantPathPrefix. Shared-asset links will 404 until that is fixed.",
                    path);
            }

            if (!SharedAssetPathMiddleware.HasRun(context))
            {
                return context.User;
            }

            if (string.IsNullOrEmpty(opts.SharedAssetAuthenticationScheme))
            {
                logger.LogWarning(
                    "TenantPathPrefix: request {Path} carries a shared-asset segment, but ScopedPermissionScopeOptions.SharedAssetAuthenticationScheme is empty. The tenant segment stays in the path, so the request will 404 without ever reaching the asset.",
                    path);
                return context.User;
            }

            var schemes = context.RequestServices.GetService<IAuthenticationSchemeProvider>();
            if (schemes == null || await schemes.GetSchemeAsync(opts.SharedAssetAuthenticationScheme) == null)
            {
                // A host that shares assets only with signed-in recipients does not register the scheme, and
                // for those links the cookie already delivered the principal - so this is a legitimate state
                // and not an error. It is still worth a line, because it is indistinguishable from a
                // forgotten web part when an anonymous link is what someone is holding.
                logger.LogWarning(
                    "TenantPathPrefix: request {Path} carries a shared-asset segment, but no authentication scheme '{Scheme}' is registered. Anonymous asset links need the AnonymousAssetShares web part; links for signed-in recipients are unaffected.",
                    path, opts.SharedAssetAuthenticationScheme);
                return context.User;
            }

            var result = await context.AuthenticateAsync(opts.SharedAssetAuthenticationScheme);
            if (!result.Succeeded || result.Principal?.Identity?.IsAuthenticated != true)
            {
                logger.LogWarning(
                    "TenantPathPrefix: the '{Scheme}' scheme established no principal for {Path} ({Reason}). The link is expired, revoked, carries a wrong access token, belongs to a different tenant than the one in the URL, or is one for signed-in recipients opened by a visitor who is not signed in. An ad-hoc ticket additionally logs its own reason from GetTicketInfo.",
                    opts.SharedAssetAuthenticationScheme, path, result.Failure?.Message ?? "no result");
                return context.User;
            }

            // The rest of this middleware - and everything downstream - now sees an ordinary authenticated
            // request. The asset claims come from the claims transformation that AuthenticateAsync runs.
            context.User = result.Principal;
            logger.LogDebug("TenantPathPrefix: {Path} runs as an anonymous shared-asset request.", path);
            return result.Principal;
        }

        /// <summary>
        /// Picks the scope "/" redirects to: the answer of <see cref="ScopedPermissionScopeOptions.DefaultScopeExpression"/>
        /// when it names one of the eligible scopes, otherwise the first eligible scope.
        /// <para>
        /// The expression is a host delegate and may answer with anything - a claim that outlived the
        /// membership, a different spelling, nothing at all. Only an eligible scope may ever become the
        /// redirect target: anything else would 404 on arrival, and the visitor would be stuck in front of
        /// the door. The comparison ignores case like the scope engine does, and the redirect carries the
        /// ELIGIBLE spelling, so the segment passes the (ordinal) check of this middleware on the next request.
        /// </para>
        /// </summary>
        /// <param name="context">the current request</param>
        /// <param name="opts">the scope options carrying the expression</param>
        /// <param name="eligible">the user's eligible scopes, never empty here</param>
        /// <returns>the name of the scope to redirect to</returns>
        private string ResolveDefaultScope(HttpContext context, ScopedPermissionScopeOptions opts, ScopeInfo[] eligible)
        {
            var fallback = eligible[0].ScopeName;
            if (opts.DefaultScopeExpression == null
                || opts.DefaultScopeExpression == ScopedPermissionScopeOptions.FirstEligibleScope)
            {
                return fallback;
            }

            var contextUser = context.RequestServices.GetService<IContextUserProvider>();
            if (contextUser == null)
            {
                logger.LogWarning(
                    "TenantPathPrefix: DefaultScopeExpression is configured, but no IContextUserProvider is registered (AddBlazorContextUser()); redirecting '/' to the first eligible scope '{Fallback}'.",
                    fallback);
                return fallback;
            }

            string wanted;
            try
            {
                wanted = opts.DefaultScopeExpression(contextUser, eligible);
            }
            catch (Exception ex)
            {
                logger.LogError(ex,
                    "TenantPathPrefix: DefaultScopeExpression threw; redirecting '/' to the first eligible scope '{Fallback}'.",
                    fallback);
                return fallback;
            }

            if (string.IsNullOrEmpty(wanted))
            {
                logger.LogDebug("TenantPathPrefix: DefaultScopeExpression named no scope; redirecting '/' to the first eligible scope '{Fallback}'.", fallback);
                return fallback;
            }

            var match = eligible.FirstOrDefault(s => string.Equals(s.ScopeName, wanted, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                logger.LogWarning(
                    "TenantPathPrefix: DefaultScopeExpression returned '{Wanted}', which is not among the eligible scopes ({Eligible}); redirecting '/' to the first eligible scope '{Fallback}'.",
                    wanted, string.Join(", ", eligible.Select(s => s.ScopeName)), fallback);
                return fallback;
            }

            return match.ScopeName;
        }

        /// <summary>
        /// Resolves the union of eligible scopes for every authenticated identity on the given principal.
        /// Shared with <see cref="TenantUrlGuard"/> so the same set drives both server-side path validation
        /// and client-side cross-tenant-switch detection.
        /// </summary>
        internal static ScopeInfo[] ResolveEligibleScopes(System.Security.Claims.ClaimsPrincipal user, IUserNameMapper mapper, ISecurityRepository repo)
            => ResolveEligibleScopes(user, mapper, repo, null);

        /// <summary>
        /// Same as the overload above; additionally hands the raw lookup to the scope engine of the given
        /// request via <see cref="RequestEligibleScopes"/>.
        /// </summary>
        internal static ScopeInfo[] ResolveEligibleScopes(System.Security.Claims.ClaimsPrincipal user, IUserNameMapper mapper, ISecurityRepository repo, HttpContext? storeFor)
        {
            var perAuth = (from id in user.Identities
                           where id.IsAuthenticated
                           select new { Labels = mapper.GetUserLabels(id), AuthType = id.AuthenticationType ?? string.Empty })
                .GroupBy(m => m.AuthType)
                .Select(g => new AuthTypeUserLabels
                {
                    UserLabels = g.SelectMany(x => x.Labels).Distinct().ToArray(),
                    AuthenticationType = g.Key
                }).ToArray();

            var raw = perAuth
                .SelectMany(t => repo.GetEligibleScopes(t.UserLabels, t.AuthenticationType))
                .ToArray();
            if (storeFor != null)
            {
                RequestEligibleScopes.Store(storeFor, perAuth, raw);
            }

            return raw
                .GroupBy(s => s.ScopeName, StringComparer.Ordinal)
                .Select(g => g.First())
                .ToArray();
        }

        /// <summary>
        /// Explains the 404 in the log. Two cases have to be told apart, because they cost very different
        /// amounts of time to diagnose: a genuinely foreign/mistyped tenant segment (expected, Information),
        /// and a request that came <em>from a page inside one of the user's own tenants</em> — that one is
        /// almost always a root-absolute link emitted by a component, which the browser resolves outside the
        /// base-URI space and therefore never routes through the circuit, so <see cref="TenantUrlGuard"/>
        /// cannot rewrite it. The response is identical in both cases (no information leak); only the log
        /// entry differs, and it names the probable cause so the next occurrence is a one-line diagnosis
        /// instead of a hunt through the host wiring.
        /// </summary>
        private void LogRejectedSegment(HttpContext context, string path, string firstSegment, ScopeInfo[] eligible)
        {
            var referer = context.Request.Headers["Referer"].ToString();
            if (!string.IsNullOrEmpty(referer)
                && Uri.TryCreate(referer, UriKind.Absolute, out var refererUri)
                && string.Equals(refererUri.Host, context.Request.Host.Host, StringComparison.OrdinalIgnoreCase))
            {
                var refererSegment = ExtractFirstSegment(refererUri.AbsolutePath);
                if (!string.IsNullOrEmpty(refererSegment)
                    && eligible.Any(s => string.Equals(s.ScopeName, refererSegment, StringComparison.Ordinal)))
                {
                    logger.LogWarning(
                        "TenantPathPrefix: responding 404 for {Path} — first segment '{Segment}' is not one of the user's eligible scopes, but the referring page ({Referer}) was inside the eligible tenant '{RefererScope}'. This is almost always a root-absolute link or navigation emitted by a component: it resolves outside the base-URI space, the browser therefore leaves the Blazor circuit and TenantUrlGuard never sees it. Emit view targets relative (without a leading slash).",
                        path, firstSegment, referer, refererSegment);
                    return;
                }
            }

            logger.LogInformation("TenantPathPrefix: segment '{Segment}' not in user's eligible scopes; responding 404 for {Path}", firstSegment, path);
        }

        private static string ExtractFirstSegment(string path)
        {
            var trimmed = path.Trim('/');
            if (trimmed.Length == 0) return string.Empty;
            var slash = trimmed.IndexOf('/');
            return slash < 0 ? trimmed : trimmed.Substring(0, slash);
        }

        private static bool IsExcluded(string path, IList<string> exclusions)
        {
            for (var i = 0; i < exclusions.Count; i++)
            {
                if (!string.IsNullOrEmpty(exclusions[i])
                    && path.StartsWith(exclusions[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
