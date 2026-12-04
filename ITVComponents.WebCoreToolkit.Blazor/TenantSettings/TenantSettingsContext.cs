namespace ITVComponents.WebCoreToolkit.Blazor.TenantSettings
{
    /// <summary>
    /// Cascaded by the tenant settings page to the component of the open section
    /// (<c>[CascadingParameter] public TenantSettingsContext? SettingsContext { get; set; }</c>). Null when the
    /// component is shown on its own route instead of inside the page.
    /// </summary>
    /// <param name="SectionKey">key of the open section</param>
    /// <param name="IsNarrow">true on an extra-small screen; a section can lay itself out more compactly</param>
    /// <param name="TenantName">the tenant the page works on (the permission prefix of the current scope), when known</param>
    public sealed record TenantSettingsContext(string SectionKey, bool IsNarrow, string? TenantName);
}
