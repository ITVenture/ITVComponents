namespace ITVComponents.WebCoreToolkit
{
    public static class Global
    {
        public const string AuthenticatorName = "authenticator";

        public const string RoleVerifyerName = "roleVerifyer";

        public const string ServerScriptExecutorName = "serverScriptRunner";

        public const string SessionProfilerPluginName = "sessionProfiler";

        public const string ServiceProviderName = "serviceProvider";

        public const string PlugInSelectorName = "plugInProvider";

        public const string SecurityAccessProvider = "securityAccessProvider";

        public const string TenantObjectCacheName = "residentObjectCache";

        public const string FixedAssetRequestQueryParameter = "SharedAssetKey";

        /// <summary>
        /// Query-parameter carrying the anonymous access-token in the deprecated query form. Kept readable
        /// so links that were already sent out keep working; new links use the path form.
        /// </summary>
        public const string FixedAssetTokenQueryParameter = "__AccessToken";

        /// <summary>
        /// Marks the first path segment as a shared-asset segment (<c>/~{key}[.{token}]/…</c>). A segment
        /// starting with this is an asset segment and nothing else, which is what makes it distinguishable
        /// from any page path.
        /// </summary>
        public const string SharedAssetPathMarker = "~";

        /// <summary>
        /// Key under which the tenant path middleware (<c>UseTenantPathPrefix()</c>) stores the validated
        /// tenant segment in <c>HttpContext.Items</c>. The segment has been moved from <c>Request.Path</c> to
        /// <c>PathBase</c> before routing, so it never reaches the route values - this entry is where it is.
        /// </summary>
        public const string TenantSegmentItemKey = "ITVComponents.WebCoreToolkit.Blazor.TenantSegment";

        /// <summary>
        /// Key under which the tenant path middleware stores the route-value name of the tenant
        /// (<c>RouteOverrideParam</c>) in <c>HttpContext.Items</c>. Present exactly when the middleware has
        /// validated the first path segment of this request against the user's eligible scopes - whether it
        /// stripped it (<see cref="TenantSegmentItemKey"/> is set) or let a non-tenant path through. Either
        /// way the tenant of this request is NOT in the path any more, so a <c>{tenant:permissionScope}</c>
        /// route must not match, and code reading route values finds the tenant under this name in
        /// <see cref="TenantSegmentItemKey"/>.
        /// </summary>
        public const string TenantPathParameterItemKey = "ITVComponents.WebCoreToolkit.TenantPathParameter";

        /// <summary>
        /// Key under which the raw asset segment (with marker) is stored in <c>HttpContext.Items</c>.
        /// </summary>
        public const string SharedAssetSegmentItemKey = "ITVComponents.WebCoreToolkit.SharedAssetSegment";

        /// <summary>
        /// Key under which the decoded asset key is stored in <c>HttpContext.Items</c>.
        /// </summary>
        public const string SharedAssetKeyItemKey = "ITVComponents.WebCoreToolkit.SharedAssetKey";

        /// <summary>
        /// Key under which the anonymous access-token of the current request is stored in
        /// <c>HttpContext.Items</c>.
        /// </summary>
        public const string SharedAssetTokenItemKey = "ITVComponents.WebCoreToolkit.SharedAssetToken";

        /// <summary>
        /// Key under which the tenant of an ad-hoc ticket is stored in <c>HttpContext.Items</c>.
        /// </summary>
        public const string SharedAssetTicketTenantItemKey = "ITVComponents.WebCoreToolkit.SharedAssetTicketTenant";

        /// <summary>
        /// Key under which the encrypted payload of an ad-hoc ticket is stored in <c>HttpContext.Items</c>.
        /// </summary>
        public const string SharedAssetTicketPayloadItemKey = "ITVComponents.WebCoreToolkit.SharedAssetTicketPayload";

        /// <summary>
        /// Der Name, unter dem ein <b>wirklich</b> anonymer Besucher einer Freigabe auftritt.
        /// <para>
        /// Steht hier und nicht im Anonymous-WebPart, weil beide Seiten ihn brauchen: das WebPart stellt
        /// die Identitaet aus, der Kern beantwortet damit die Frage "Benutzer oder anonym". Zwei Kopien
        /// waeren zwei Wahrheiten.
        /// </para>
        /// <para>
        /// <b>Nicht zu verwechseln mit dem Filter-Platzhalter</b> <c>##ANONYMOUS</c> am Asset, der sagt,
        /// dass anonym zugegriffen werden DARF. Zwei verschiedene Zeichenketten, zwei verschiedene
        /// Aufgaben; sie werden nirgends miteinander verglichen.
        /// </para>
        /// </summary>
        public const string AnonymousAssetUserName = "#ANONYMOUS#";


        /// <summary>
        /// Key under which the culture read from the URL prefix (<c>/c/{culture}/…</c>) is stored in
        /// <c>HttpContext.Items</c>: in the spelling the localization is configured with, or - for a culture
        /// that is covered only through a parent (<c>fr-CH</c> with <c>fr</c> supported) - the requested
        /// culture in its canonical spelling, whose parent fallback <c>RequestLocalizationMiddleware</c> does.
        /// <c>CulturePathRequestCultureProvider</c> is what turns it into the request's culture.
        /// </summary>
        public const string CulturePathCultureItemKey = "ITVComponents.WebCoreToolkit.CulturePathCulture";

        /// <summary>
        /// Key under which the raw culture prefix (e.g. <c>/c/de-CH</c>, exactly as written in the URL) is
        /// stored in <c>HttpContext.Items</c>. It is what a Blazor base href has to lead with, so that
        /// relative links keep the language.
        /// </summary>
        public const string CulturePathPrefixItemKey = "ITVComponents.WebCoreToolkit.CulturePathPrefix";

        /// <summary>
        /// Key under which the <c>PathBase</c> as it was BEFORE the culture prefix was added (an IIS virtual
        /// directory, or empty) is stored in <c>HttpContext.Items</c>. Cookies take their path from it: they
        /// belong to the application, not to the language it is currently read in.
        /// </summary>
        public const string CulturePathOuterPathBaseItemKey = "ITVComponents.WebCoreToolkit.CulturePathOuterPathBase";

        public const string AppUserKeyIndicatorFormat = "##APPUSER##{0}#";

        public const string AppUserKeyPattern = "^##APPUSER##(?<appUserKey>[^#]+)#$";

        public const string PartTypeLoadBehaviorOption = "PartTypeLoadBehavior";
    }
}
