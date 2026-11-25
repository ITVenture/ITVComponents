using System;
using System.Collections.Generic;
using System.Linq;
using ITVComponents.WebCoreToolkit.Models;
using Microsoft.AspNetCore.Http;

namespace ITVComponents.WebCoreToolkit.Security.UserScopes
{
    /// <summary>
    /// Hands the eligible scopes a request has already looked up on to the scope engine of the same request,
    /// so they are read from the database once per request and not twice.
    /// <para>
    /// The case this exists for: in path mode (<c>UseTenantPathPrefix()</c>) the middleware has to know the
    /// user's eligible scopes before routing, to validate the tenant segment. A strategy without a persisted
    /// token (<c>ScopedPermissionScope</c> serving a full MVC request, whose DI scope is that one request)
    /// then asks the very same question again a few microseconds later.
    /// </para>
    /// <para>
    /// The hand-over is one-shot: <see cref="TryTake"/> removes the entry. A long-lived HttpContext - the
    /// one a Blazor circuit may still see through <see cref="IHttpContextAccessor"/> - must never turn into
    /// a source of eligible scopes that outlives the token renewal; after the first take there is nothing
    /// left to outlive it. And it is only taken for exactly the identities it was looked up for.
    /// </para>
    /// </summary>
    public static class RequestEligibleScopes
    {
        /// <summary>
        /// Key in <see cref="HttpContext.Items"/>.
        /// </summary>
        public const string ItemKey = "ITVComponents.WebCoreToolkit.RequestEligibleScopes";

        /// <summary>
        /// Stores the raw (not yet de-duplicated) result of <see cref="ISecurityRepository.GetEligibleScopes"/>
        /// for the given identities.
        /// </summary>
        /// <param name="context">the request</param>
        /// <param name="userLabels">the identities the lookup was made for</param>
        /// <param name="scopes">every scope the repository returned, over all identities</param>
        public static void Store(HttpContext context, AuthTypeUserLabels[] userLabels, ScopeInfo[] scopes)
        {
            if (context == null || userLabels == null || scopes == null)
            {
                return;
            }

            context.Items[ItemKey] = new Entry(userLabels, scopes);
        }

        /// <summary>
        /// Takes the stored scopes when they were looked up for exactly the given identities. The entry is
        /// removed in either case, so it can serve at most one resolution.
        /// </summary>
        /// <param name="context">the request, or null outside one</param>
        /// <param name="userLabels">the identities the caller resolves for</param>
        /// <param name="scopes">the raw scopes, when the result is true</param>
        /// <returns>true when the stored scopes belong to these identities</returns>
        public static bool TryTake(HttpContext context, AuthTypeUserLabels[] userLabels, out ScopeInfo[] scopes)
        {
            scopes = null;
            if (context?.Items == null
                || !context.Items.TryGetValue(ItemKey, out var raw)
                || raw is not Entry entry)
            {
                return false;
            }

            context.Items.Remove(ItemKey);
            if (!SameIdentities(entry.UserLabels, userLabels))
            {
                return false;
            }

            scopes = entry.Scopes;
            return true;
        }

        private static bool SameIdentities(AuthTypeUserLabels[] a, AuthTypeUserLabels[] b)
        {
            if (a == null || b == null)
            {
                return false;
            }

            return Normalize(a).SetEquals(Normalize(b));
        }

        private static HashSet<string> Normalize(AuthTypeUserLabels[] labels)
            => new HashSet<string>(
                labels.SelectMany(l => (l.UserLabels ?? Array.Empty<string>())
                    .Select(u => $"{l.AuthenticationType ?? string.Empty}\u0001{u}")),
                StringComparer.Ordinal);

        private sealed record Entry(AuthTypeUserLabels[] UserLabels, ScopeInfo[] Scopes);
    }
}
