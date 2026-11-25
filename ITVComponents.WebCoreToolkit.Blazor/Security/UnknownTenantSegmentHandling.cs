namespace ITVComponents.WebCoreToolkit.Blazor.Security
{
    /// <summary>
    /// What <see cref="TenantPathPrefixMiddleware"/> does with a first path segment that is not one of the
    /// signed-in user's eligible scopes.
    /// </summary>
    public enum UnknownTenantSegmentHandling
    {
        /// <summary>
        /// Answer 404. The response is the same for a tenant that does not exist and for one the user is not
        /// eligible for. Right for a host whose pages all live under a tenant prefix.
        /// </summary>
        Reject,

        /// <summary>
        /// Leave the path unchanged and let the host answer. For a host that also serves pages without a tenant
        /// prefix (MVC next to Blazor). A <c>{tenant:permissionScope}</c> route does not match on such a request,
        /// so a foreign tenant segment still ends in a 404 - the host's own one.
        /// </summary>
        PassThrough
    }
}
