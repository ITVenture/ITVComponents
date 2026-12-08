namespace ITVComponents.WebCoreToolkit.ServiceShared.Options
{
    /// <summary>
    /// How links to the file interface are built: <c>/File/{token}</c> or <c>/File?FileToken={token}</c>. The Net
    /// WebPart sets this from <c>NetPartOptions.UseFileTokenFromQuery</c> together with the routes it maps, so every
    /// component that builds a file link (also outside the Net project, e.g. Blazor) follows the same choice.
    /// </summary>
    public class FileLinkOptions
    {
        /// <summary>The download route expects the token in the query (<c>?FileToken=</c>) instead of the path.</summary>
        public bool FileTokenAsQuery { get; set; } = false;
    }
}
