using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.Routing
{
    public class CheckPermissionScopeExists : IRouteConstraint
    {
        /// <summary>
        /// 
        /// </summary>
        /// <param name="secrepo"></param>
        public CheckPermissionScopeExists()
        {
        }

        /// <summary>
        /// Determines whether the URL parameter contains a valid value for this constraint.
        /// </summary>
        /// <param name="httpContext">An object that encapsulates information about the HTTP request.</param>
        /// <param name="route">The router that this constraint belongs to.</param>
        /// <param name="routeKey">The name of the parameter that is being checked.</param>
        /// <param name="values">A dictionary that contains the parameters for the URL.</param>
        /// <param name="routeDirection">
        /// An object that indicates whether the constraint check is being performed
        /// when an incoming request is being handled or when a URL is being generated.
        /// </param>
        /// <returns><c>true</c> if the URL parameter contains a valid value; otherwise, <c>false</c>.</returns>
        public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values,
            RouteDirection routeDirection)
        {
            if (httpContext != null)
            {
                // Under UseTenantPathPrefix() the tenant of this request has already been validated and moved
                // out of the path. Whatever segment still stands where a tenant route expects its tenant is
                // therefore NOT this request's tenant: a page path, or - with UnknownSegmentHandling =
                // PassThrough - a tenant the user is not eligible for. Matching it here by mere existence would
                // route a foreign tenant as a tenant (and answer differently for existing and non-existing
                // ones). Only for incoming requests: link generation keeps its previous behaviour.
                if (routeDirection == RouteDirection.IncomingRequest
                    && httpContext.Items.ContainsKey(Global.TenantPathParameterItemKey))
                {
                    return false;
                }

                if (values.TryGetValue(routeKey, out object value))
                {
                    var parameterValueString = Convert.ToString(value,
                        CultureInfo.InvariantCulture);
                    if (parameterValueString == null)
                    {
                        return false;
                    }

                    var secrepo = httpContext.RequestServices.GetService<ISecurityRepository>();
                    var scopeProvider = httpContext.RequestServices.GetService<IPermissionScope>();
                    var retVal = secrepo.PermissionScopeExists(parameterValueString);
                    return retVal;
                }
            }

            return false;
        }
    }
}
