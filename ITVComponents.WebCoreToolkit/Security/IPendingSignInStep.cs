#nullable enable
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

namespace ITVComponents.WebCoreToolkit.Security
{
    /// <summary>
    /// A step a signed-in user still has to take before the application is usable for them — e.g. a registration
    /// whose tenant is only created on a particular page. Asked by the middleware behind
    /// <c>app.UsePendingSignInSteps()</c> on page requests; the first step that names a destination wins and the
    /// request is redirected there.
    /// </summary>
    /// <remarks>
    /// Modules register their implementation themselves (several may coexist). Keep the answer cheap for the
    /// common case — it is asked on every page request of a signed-in user — and buffer a "nothing to do".
    /// </remarks>
    public interface IPendingSignInStep
    {
        /// <summary>
        /// Returns the app-relative path (starting with "/") the user has to go to, or null when this step has
        /// nothing pending for <paramref name="user"/>.
        /// </summary>
        Task<string?> GetDestinationAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default);
    }
}
