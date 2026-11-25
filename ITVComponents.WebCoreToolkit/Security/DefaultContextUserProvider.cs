using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using ITVComponents.WebCoreToolkit.Security.AssetLevelImpersonation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ITVComponents.WebCoreToolkit.Security
{
    public class DefaultContextUserProvider:IHttpContextUserProvider
    {
        private readonly IHttpContextAccessor httpContext;

        private ClaimsPrincipal user;
        private IDictionary<string, object> customRouteData;
        private string requestPath;

        public DefaultContextUserProvider(IHttpContextAccessor httpContext ,IServiceProvider services)
        {
            Services = services;
            this.httpContext = httpContext;
        }

        public ClaimsPrincipal User
        {
            get
            {
                ClaimsPrincipal retVal = null;
                try
                {
                    retVal = user ?? httpContext?.HttpContext?.User;
                }
                catch (Exception ex)
                {
                    LogEnvironment.LogDebugEvent("Failed to get current user from current http-context. returning null",
                        LogSeverity.Warning);
                    LogEnvironment.LogDebugEvent($"Error-detail: {ex.OutlineException()}", LogSeverity.Warning);
                }

                return retVal;
            }
        }

        public HttpContext HttpContext => httpContext?.HttpContext;

        /// <summary>
        /// The route values of the current request.
        /// <para>
        /// Under <c>UseTenantPathPrefix()</c> the tenant never reaches the route values: the middleware moves
        /// it from <c>Request.Path</c> to <c>PathBase</c> before routing and stashes the validated segment in
        /// <see cref="HttpContext.Items"/> (<see cref="Global.TenantSegmentItemKey"/>, under the route-value
        /// name in <see cref="Global.TenantPathParameterItemKey"/>). That segment is laid over the route
        /// values here, the same way <c>BlazorContextUserProvider</c> does outside a circuit - otherwise
        /// everything reading the tenant through <see cref="IHttpContextUserProvider"/> sees none and falls
        /// back to the user's default tenant under a URL that says otherwise. The validated segment wins over
        /// a route value of the same name: in path mode that one can only be a later path segment.
        /// </para>
        /// <para>
        /// Overlaid on a copy: writing the tenant into the request's own route values would make reading
        /// this property a side effect. Without a stashed segment the route values are returned as before.
        /// </para>
        /// </summary>
        public IDictionary<string, object> RouteData
        {
            get
            {
                if (customRouteData != null)
                {
                    return customRouteData;
                }

                var context = httpContext?.HttpContext;
                var routeValues = context?.GetRouteData()?.Values;
                if (context == null
                    || !context.Items.TryGetValue(Global.TenantPathParameterItemKey, out var rawParam)
                    || rawParam is not string param
                    || string.IsNullOrEmpty(param)
                    || !context.Items.TryGetValue(Global.TenantSegmentItemKey, out var rawSegment)
                    || rawSegment is not string segment
                    || string.IsNullOrEmpty(segment))
                {
                    return routeValues;
                }

                var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                if (routeValues != null)
                {
                    foreach (var pair in routeValues)
                    {
                        result[pair.Key] = pair.Value;
                    }
                }

                result[param] = segment;
                return result;
            }
        }

        public string RequestPath => requestPath ?? httpContext?.HttpContext?.Request.Path;

        public IServiceProvider Services { get; }

        internal void SetDefaults(ClaimsPrincipal user = null, IDictionary<string, object> customRouteData = null, string requestPath = null)
        {
            this.user = user;
            this.customRouteData = customRouteData;
            this.requestPath = requestPath;
        }
    }
}
