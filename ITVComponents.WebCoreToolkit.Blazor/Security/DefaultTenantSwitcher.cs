using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Models;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITVComponents.WebCoreToolkit.Blazor.Security
{
    /// <summary>
    /// Default <see cref="ITenantSwitcher"/>. Scoped: one instance per circuit, or per request outside one.
    /// </summary>
    public sealed class DefaultTenantSwitcher : ITenantSwitcher
    {
        private readonly NavigationManager navigation;
        private readonly IHttpContextAccessor httpContextAccessor;
        private readonly IOptions<ScopedPermissionScopeOptions> options;
        private readonly IServiceProvider services;
        private readonly ILogger<DefaultTenantSwitcher> logger;

        /// <summary>
        /// What a handed-out node needs to be expanded - the repository node with its role ids, and the
        /// identity it was read for. Kept here so the ids never reach a component.
        /// </summary>
        private readonly ConditionalWeakTable<TenantSwitchNode, Origin> origins = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="DefaultTenantSwitcher"/> class.
        /// </summary>
        public DefaultTenantSwitcher(NavigationManager navigation, IHttpContextAccessor httpContextAccessor,
            IOptions<ScopedPermissionScopeOptions> options, IServiceProvider services, ILogger<DefaultTenantSwitcher> logger)
        {
            this.navigation = navigation;
            this.httpContextAccessor = httpContextAccessor;
            this.options = options;
            this.services = services;
            this.logger = logger;
        }

        /// <inheritdoc/>
        public string? CurrentTenant
        {
            get
            {
                // The context user already knows where the tenant of this page comes from - base URI in a
                // circuit, the middleware's stash outside one, the query in query mode. Asking it keeps the
                // switcher in step with the scope engine instead of parsing the URL a second time.
                var param = TenantParameter;
                var routeData = services.GetService<IContextUserProvider>()?.RouteData;
                if (routeData != null && routeData.TryGetValue(param, out var raw) && raw is string fromUrl && !string.IsNullOrEmpty(fromUrl))
                {
                    return fromUrl;
                }

                var scope = services.GetService<IPermissionScope>()?.PermissionPrefix;
                return string.IsNullOrEmpty(scope) ? null : scope;
            }
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<TenantSwitchNode>> GetRootsAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                var repo = services.GetService<ISecurityRepository>();
                var mapper = services.GetService<IUserNameMapper>();
                var user = services.GetService<IContextUserProvider>()?.User ?? httpContextAccessor.HttpContext?.User;
                if (repo == null || mapper == null || user == null)
                {
                    logger.LogWarning(
                        "TenantSwitcher: cannot list tenants - {Missing} is not available.",
                        repo == null ? "ISecurityRepository" : mapper == null ? "IUserNameMapper" : "the current user");
                    return Task.FromResult<IReadOnlyList<TenantSwitchNode>>(Array.Empty<TenantSwitchNode>());
                }

                var current = CurrentTenant;
                var result = new List<TenantSwitchNode>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var identity in Identities(user, mapper))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    foreach (var node in repo.GetRootTenants(identity.Labels, identity.AuthenticationType))
                    {
                        if (seen.Add(node.TenantName))
                        {
                            result.Add(Wrap(node, identity, current));
                        }
                    }
                }

                return Task.FromResult<IReadOnlyList<TenantSwitchNode>>(result);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "TenantSwitcher: listing the root tenants failed; the picker shows the current tenant only.");
                return Task.FromResult<IReadOnlyList<TenantSwitchNode>>(Array.Empty<TenantSwitchNode>());
            }
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<TenantSwitchNode>> GetChildrenAsync(TenantSwitchNode parent, CancellationToken cancellationToken = default)
        {
            if (parent == null || !parent.HasChildren)
            {
                return Task.FromResult<IReadOnlyList<TenantSwitchNode>>(Array.Empty<TenantSwitchNode>());
            }

            if (!origins.TryGetValue(parent, out var origin))
            {
                logger.LogWarning(
                    "TenantSwitcher: the node '{Tenant}' was not handed out by this instance (a different circuit or request); its children cannot be resolved.",
                    parent.TenantName);
                return Task.FromResult<IReadOnlyList<TenantSwitchNode>>(Array.Empty<TenantSwitchNode>());
            }

            try
            {
                var repo = services.GetRequiredService<ISecurityRepository>();
                var current = CurrentTenant;
                var children = repo.GetChildTenants(origin.Identity.Labels, origin.Identity.AuthenticationType,
                    origin.Node.TenantId, origin.Node.CarriedRoleIds ?? Array.Empty<int>());
                return Task.FromResult<IReadOnlyList<TenantSwitchNode>>(
                    children.Select(n => Wrap(n, origin.Identity, current)).ToList());
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "TenantSwitcher: listing the children of tenant '{Tenant}' failed.", parent.TenantName);
                return Task.FromResult<IReadOnlyList<TenantSwitchNode>>(Array.Empty<TenantSwitchNode>());
            }
        }

        /// <inheritdoc/>
        public string BuildUrlFor(string tenant)
        {
            var opts = options.Value;
            var param = TenantParameter;
            if (opts.TenantSource == TenantSource.PathSegment)
            {
                if (TryCircuitAddress(out var baseUri, out var relative))
                {
                    return ReplaceTenantInBase(new Uri(baseUri).AbsolutePath, CurrentTenant, tenant, relative);
                }

                var request = httpContextAccessor.HttpContext?.Request;
                if (request == null)
                {
                    logger.LogDebug("TenantSwitcher: neither a circuit nor a request; the address for '{Tenant}' points at its root.", tenant);
                    return $"/{Uri.EscapeDataString(tenant)}/";
                }

                var stashed = httpContextAccessor.HttpContext!.Items[Global.TenantSegmentItemKey] as string;
                return ReplaceTenantInBase(request.PathBase.Value ?? string.Empty, stashed, tenant,
                    (request.Path.Value ?? string.Empty).TrimStart('/') + request.QueryString.Value);
            }

            string current;
            if (TryCircuitAddress(out _, out _))
            {
                var uri = new Uri(navigation.Uri);
                current = uri.AbsolutePath + uri.Query + uri.Fragment;
            }
            else
            {
                var request = httpContextAccessor.HttpContext?.Request;
                current = request == null ? "/" : request.PathBase.Add(request.Path).Value + request.QueryString.Value;
            }

            return SetQueryValue(current, param, tenant);
        }

        /// <inheritdoc/>
        public string BuildStartUrlFor(string tenant)
        {
            var opts = options.Value;
            string basePath;
            string? currentInBase;
            if (TryCircuitAddress(out var baseUri, out _))
            {
                basePath = new Uri(baseUri).AbsolutePath;
                currentInBase = CurrentTenant;
            }
            else
            {
                var context = httpContextAccessor.HttpContext;
                basePath = context?.Request.PathBase.Value ?? string.Empty;
                currentInBase = context?.Items[Global.TenantSegmentItemKey] as string;
            }

            return opts.TenantSource == TenantSource.PathSegment
                ? ReplaceTenantInBase(basePath, currentInBase, tenant, string.Empty)
                : SetQueryValue(basePath.TrimEnd('/') + "/", TenantParameter, tenant);
        }

        /// <inheritdoc/>
        public void SwitchTo(string tenant)
        {
            // forceLoad is not optional, same as for the culture: in path mode the base href changes and the
            // target lies outside the base-URI space this circuit was built for. In query mode the reload is
            // what gives the new tenant a fresh scope everywhere on the page at once.
            navigation.NavigateTo(BuildUrlFor(tenant), forceLoad: true);
        }

        /// <summary>
        /// Builds the path-mode address: the base path with its tenant replaced (or appended, when the base
        /// carries none), followed by the base-relative rest of the current address.
        /// </summary>
        /// <param name="basePath">the base path of the current page (base href or PathBase), with or without trailing slash</param>
        /// <param name="currentTenant">the tenant the base ends with, or null</param>
        /// <param name="newTenant">the tenant to switch to</param>
        /// <param name="relative">the rest of the address after the base, without a leading slash (may carry query and fragment)</param>
        /// <returns>the root-absolute address in the new tenant</returns>
        internal static string ReplaceTenantInBase(string basePath, string? currentTenant, string newTenant, string relative)
        {
            var trimmed = (basePath ?? string.Empty).TrimEnd('/');
            var escapedNew = Uri.EscapeDataString(newTenant);
            string newBase;
            var lastSlash = trimmed.LastIndexOf('/');
            var lastSegment = lastSlash >= 0 ? Uri.UnescapeDataString(trimmed.Substring(lastSlash + 1)) : string.Empty;
            if (!string.IsNullOrEmpty(currentTenant)
                && string.Equals(lastSegment, currentTenant, StringComparison.OrdinalIgnoreCase))
            {
                newBase = trimmed.Substring(0, lastSlash) + "/" + escapedNew;
            }
            else
            {
                // No tenant in the base (a page served without a prefix): the tenant goes at the end of the
                // base, which is where the middleware will look for it.
                newBase = trimmed + "/" + escapedNew;
            }

            return newBase + "/" + (relative ?? string.Empty).TrimStart('/');
        }

        /// <summary>
        /// Sets the tenant query value of a root-absolute address: replaced where it stands, otherwise put
        /// first. Path and fragment stay.
        /// </summary>
        internal static string SetQueryValue(string address, string param, string tenant)
        {
            var fragmentIndex = address.IndexOf('#');
            var fragment = fragmentIndex >= 0 ? address.Substring(fragmentIndex) : string.Empty;
            var withoutFragment = fragmentIndex >= 0 ? address.Substring(0, fragmentIndex) : address;
            var queryIndex = withoutFragment.IndexOf('?');
            var path = queryIndex >= 0 ? withoutFragment.Substring(0, queryIndex) : withoutFragment;
            var pairs = queryIndex >= 0
                ? withoutFragment.Substring(queryIndex + 1).Split('&', StringSplitOptions.RemoveEmptyEntries).ToList()
                : new List<string>();
            var entry = $"{Uri.EscapeDataString(param)}={Uri.EscapeDataString(tenant)}";
            var existing = pairs.FindIndex(p =>
            {
                var eq = p.IndexOf('=');
                var key = Uri.UnescapeDataString(eq >= 0 ? p.Substring(0, eq) : p);
                return string.Equals(key, param, StringComparison.OrdinalIgnoreCase);
            });
            if (existing >= 0)
            {
                pairs[existing] = entry;
            }
            else
            {
                pairs.Insert(0, entry);
            }

            return path + "?" + string.Join("&", pairs) + fragment;
        }

        private string TenantParameter
        {
            get
            {
                var param = options.Value.RouteOverrideParam;
                return string.IsNullOrEmpty(param) ? "tenant" : param!;
            }
        }

        /// <summary>
        /// The base URI and the base-relative rest of the current address in a live circuit. False outside
        /// one (static rendering, MVC), where the navigation manager is not initialized.
        /// </summary>
        private bool TryCircuitAddress(out string baseUri, out string relative)
        {
            try
            {
                baseUri = navigation.BaseUri;
                relative = navigation.ToBaseRelativePath(navigation.Uri);
                return true;
            }
            catch (InvalidOperationException ex)
            {
                // Expected for every request without a circuit - the request is asked instead.
                logger.LogDebug(ex, "TenantSwitcher: no initialized navigation manager; the address is taken from the request.");
                baseUri = string.Empty;
                relative = string.Empty;
                return false;
            }
        }

        private TenantSwitchNode Wrap(TenantTreeNode node, IdentityLabels identity, string? current)
        {
            var wrapped = new TenantSwitchNode(node.TenantName, node.DisplayName, node.HasAccessibleChildren,
                string.Equals(node.TenantName, current, StringComparison.OrdinalIgnoreCase));
            origins.AddOrUpdate(wrapped, new Origin(node, identity));
            return wrapped;
        }

        private static IEnumerable<IdentityLabels> Identities(ClaimsPrincipal user, IUserNameMapper mapper)
            => user.Identities
                .Where(i => i.IsAuthenticated)
                .GroupBy(i => i.AuthenticationType ?? string.Empty)
                .Select(g => new IdentityLabels(g.SelectMany(mapper.GetUserLabels).Distinct().ToArray(), g.Key));

        private sealed record IdentityLabels(string[] Labels, string AuthenticationType);

        private sealed record Origin(TenantTreeNode Node, IdentityLabels Identity);
    }
}
