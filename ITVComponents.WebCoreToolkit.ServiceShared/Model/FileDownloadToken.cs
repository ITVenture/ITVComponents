namespace ITVComponents.WebCoreToolkit.ServiceShared.Model
{
    /// <summary>
    /// The content of a download token for <c>/File/{token}</c> (and <c>/AnonymousFile/{token}</c>): which handler,
    /// which reason, which file. Written with <c>CompressToken()</c> - encrypted, the endpoint refuses clear-text
    /// tokens (Leitfaden &#167;142).
    /// </summary>
    /// <remarks>
    /// Lives here and not only in the MVC project, so that Blazor code can build a link to the endpoint as well
    /// (e.g. an image in Markdown). <c>ITVComponents.WebCoreToolkit.Net.ViewModel.DownloadToken</c> derives from it
    /// unchanged; both serialize identically.
    /// </remarks>
    public class FileDownloadToken
    {
        public string DownloadReason { get; set; }

        public string HandlerModuleName { get; set; }

        public string FileIdentifier { get; set; }

        public string DownloadName { get; set; }

        public string ContentType { get; set; }

        public string AssetKey { get; set; }

        public bool FileDownload { get; set; }
    }
}
