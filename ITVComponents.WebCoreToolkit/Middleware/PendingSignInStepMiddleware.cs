#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Options;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITVComponents.WebCoreToolkit.Middleware
{
    /// <summary>
    /// Sends a signed-in user to the page of a pending <see cref="IPendingSignInStep"/> (e.g. the completion of a
    /// registration) on any page request — whatever the way in: another browser, a login without return url, a
    /// "remember me" session, a bookmark.
    /// </summary>
    internal class PendingSignInStepMiddleware
    {
        private readonly RequestDelegate next;
        private readonly ILogger<PendingSignInStepMiddleware> logger;

        public PendingSignInStepMiddleware(RequestDelegate next, ILogger<PendingSignInStepMiddleware> logger)
        {
            this.next = next;
            this.logger = logger;
        }

        public async Task InvokeAsync(HttpContext context, IOptions<PendingSignInStepOptions> options)
        {
            if (IsPageRequestOfSignedInUser(context, options.Value))
            {
                foreach (var step in context.RequestServices.GetServices<IPendingSignInStep>())
                {
                    string? destination;
                    try
                    {
                        destination = await step.GetDestinationAsync(context.User, context.RequestAborted);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // A failing check must not take the application down for this user; the page is served.
                        logger.LogError(ex, "Pending sign-in step {Step} failed for {User}; the request continues without redirect.",
                            step.GetType().FullName, context.User.Identity?.Name);
                        continue;
                    }

                    if (string.IsNullOrEmpty(destination))
                    {
                        continue;
                    }

                    if (!destination.StartsWith('/') || destination.StartsWith("//", StringComparison.Ordinal) || destination.StartsWith("/\\", StringComparison.Ordinal))
                    {
                        logger.LogError("Pending sign-in step {Step} named the non-local destination '{Destination}'; it was ignored.",
                            step.GetType().FullName, destination);
                        continue;
                    }

                    if (context.Request.Path.StartsWithSegments(destination, StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    logger.LogInformation("Redirecting {User} from {Path} to the pending sign-in step {Destination}.",
                        context.User.Identity?.Name, context.Request.Path.Value, destination);
                    context.Response.Redirect(context.Request.PathBase.Add(destination));
                    return;
                }
            }

            await next(context);
        }

        /// <summary>
        /// Only full page navigations of signed-in users: GET, asking for HTML, outside the excluded prefixes and
        /// without a file extension. Everything else (static files, the Blazor circuit, API calls) passes untouched.
        /// </summary>
        private static bool IsPageRequestOfSignedInUser(HttpContext context, PendingSignInStepOptions options)
        {
            if (context.User.Identity?.IsAuthenticated != true || !HttpMethods.IsGet(context.Request.Method))
            {
                return false;
            }

            var path = context.Request.Path;
            if (options.ExcludedPathPrefixes.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase))
                || System.IO.Path.HasExtension(path.Value))
            {
                return false;
            }

            var accept = context.Request.Headers.Accept.ToString();
            return accept.Contains("text/html", StringComparison.OrdinalIgnoreCase);
        }
    }
}
