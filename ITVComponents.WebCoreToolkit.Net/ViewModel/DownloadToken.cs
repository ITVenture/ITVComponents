using ITVComponents.WebCoreToolkit.ServiceShared.Model;

namespace ITVComponents.WebCoreToolkit.Net.ViewModel
{
    /// <summary>
    /// The download token of the MVC file endpoint. The members moved to <see cref="FileDownloadToken"/> (ServiceShared),
    /// so Blazor code can build the same links; this type stays for existing callers.
    /// </summary>
    public class DownloadToken : FileDownloadToken
    {
    }
}
