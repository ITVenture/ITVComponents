using System.Collections.Generic;

namespace ITVComponents.WebCoreToolkit.Options
{
    /// <summary>Options of the middleware behind <c>app.UsePendingSignInSteps()</c>.</summary>
    public class PendingSignInStepOptions
    {
        /// <summary>
        /// Path prefixes that are never redirected (compared case-insensitively against the request path). The
        /// account pages stay reachable — the destination itself lies there, and so do login, logout and the
        /// confirmation pages — as do the Blazor and static-content endpoints.
        /// </summary>
        public List<string> ExcludedPathPrefixes { get; set; } = new()
        {
            "/Account",
            "/Identity",
            "/_blazor",
            "/_framework",
            "/_content",
            "/api"
        };
    }
}
