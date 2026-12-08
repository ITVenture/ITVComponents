using System;
using System.Security.Claims;
using System.Security.Principal;
using System.Threading.Tasks;
using ITVComponents.Plugins;

namespace ITVComponents.WebCoreToolkit.ServiceShared.FileHandling
{
    /// <summary>
    /// Implements an up- and downloader component for the ItvFileUpload endPoint.
    /// Framework-neutral: validation feedback is returned as <see cref="FileOperationResult"/>;
    /// the host edge (MVC / Blazor) maps it onto its own validation system.
    /// </summary>
    public interface IAsyncFileHandler : IFileReasonPermissionProvider
    {
        /// <summary>
        /// Adds a file to this fileHandler instance
        /// </summary>
        /// <param name="name">the file-name</param>
        /// <param name="content">the file-content</param>
        /// <param name="uploadingIdentity">the identity that is uploading the given file</param>
        /// <param name="verifyNestedFile">callback that allows a File-Handler to process nested files</param>
        /// <returns>the result of the upload-operation</returns>
        Task<FileOperationResult> AddFile(string name, byte[] content, IIdentity uploadingIdentity, Func<string, byte[], bool> verifyNestedFile);

        /// <summary>
        /// Adds a file to this fileHandler instance
        /// </summary>
        /// <param name="name">the file-name</param>
        /// <param name="content">the file-content</param>
        /// <param name="uploadHint">a hint that helps the Uploader-module to decide what to do with the uploaded file</param>
        /// <param name="uploadingIdentity">the identity that is uploading the given file</param>
        /// <returns>the result of the upload-operation</returns>
        Task<FileOperationResult> AddFile(string name, byte[] content, string uploadHint, IIdentity uploadingIdentity);

        /// <summary>
        /// Adds a file to this fileHandler instance
        /// </summary>
        /// <param name="name">the file-name</param>
        /// <param name="content">the file-content</param>
        /// <param name="uploadHint">a hint that helps the Uploader-module to decide what to do with the uploaded file</param>
        /// <param name="assetKey">the asset-key of the resource that is being accessed by the calling client</param>
        /// <param name="uploadingPrincipal">the pricipalUser that is uploading the given file</param>
        /// <returns>the result of the upload-operation</returns>
        public Task<FileOperationResult> AddFile(string name, byte[] content, string uploadHint, string assetKey,
            ClaimsPrincipal uploadingPrincipal)
        {
            if (string.IsNullOrEmpty(assetKey))
                return AddFile(name, content, uploadHint, uploadingPrincipal.Identity);
            throw new InvalidOperationException("Asset-Access is not supported by this FileHandler-instance");
        }

        /// <summary>
        /// Adds a file to this fileHandler instance
        /// </summary>
        /// <param name="name">the file-name</param>
        /// <param name="content">the file-content</param>
        /// <param name="assetKey">the asset-key of the resource that is being accessed by the calling client</param>
        /// <param name="uploadingPrincipal">the pricipalUser that is uploading the given file</param>
        /// <param name="verifyNestedFile">callback that allows a File-Handler to process nested files</param>
        /// <returns>the result of the upload-operation</returns>
        public Task<FileOperationResult> AddFile(string name, byte[] content, string assetKey,
            ClaimsPrincipal uploadingPrincipal, Func<string, byte[], bool> verifyNestedFile)
        {
            if (string.IsNullOrEmpty(assetKey))
                return AddFile(name, content, uploadingPrincipal.Identity, verifyNestedFile);
            throw new InvalidOperationException("Asset-Access is not supported by this FileHandler-instance");
        }

        /// <summary>
        /// Reads a file with the given file-identifier. The method can alter the Download-Name and set the fileContent
        /// </summary>
        /// <param name="fileIdentifier">the identifier of the file</param>
        /// <param name="downloadingIdentity">the identity that is downloading the requested file</param>
        /// <returns>a value indicating whether the file was found</returns>
        Task<FileReadResult> ReadFile(string fileIdentifier, IIdentity downloadingIdentity);

        /// <summary>
        /// Reads a file with the given file-identifier. The method can alter the Download-Name and set the fileContent
        /// </summary>
        /// <param name="fileIdentifier">the identifier of the file</param>
        /// <param name="downloadingIdentity">the identity that is downloading the requested file</param>
        /// <param name="assetKey">the asset-key of the resource that is being accessed by the calling client</param>
        /// <returns>a value indicating whether the file was found</returns>
        public Task<FileReadResult> ReadFile(string fileIdentifier, ClaimsPrincipal downloadingIdentity, string assetKey)
        {
            if (string.IsNullOrEmpty(assetKey))
                return ReadFile(fileIdentifier, downloadingIdentity.Identity);
            throw new InvalidOperationException("Asset-Access is not supported by this FileHandler-instance");
        }

        /// <summary>
        /// Reads a file, knowing the reason and how the request arrived. This is the overload the file-service
        /// calls; the standard implementation forwards signed-in requests to the older overloads and refuses
        /// anonymous ones.
        /// </summary>
        /// <param name="fileIdentifier">the identifier of the file</param>
        /// <param name="downloadingPrincipal">the principal that is downloading the requested file</param>
        /// <param name="access">reason, anonymous flag and asset-key of the request</param>
        /// <returns>a <see cref="FileReadResult"/> describing the requested file</returns>
        /// <exception cref="NotSupportedException">for an anonymous request, unless the handler overrides this
        /// overload — the file-service answers it with 404</exception>
        /// <remarks>
        /// Override it to check that <paramref name="fileIdentifier"/> belongs to <see cref="FileAccessContext.Reason"/>
        /// and to serve anonymous requests (together with <c>[AllowAnonymous]</c> and
        /// <see cref="IFileReasonPermissionProvider.LegalAnonymousReasons"/>).
        /// </remarks>
        public Task<FileReadResult> ReadFile(string fileIdentifier, ClaimsPrincipal downloadingPrincipal, FileAccessContext access)
        {
            ArgumentNullException.ThrowIfNull(access);
            if (access.IsAnonymous)
            {
                throw new NotSupportedException($"{GetType().FullName} does not serve anonymous downloads.");
            }

            return access.HasAsset
                ? ReadFile(fileIdentifier, downloadingPrincipal, access.AssetKey)
                : ReadFile(fileIdentifier, downloadingPrincipal?.Identity);
        }

        /// <summary>
        /// Adds a file, knowing the reason and how the request arrived. This is the overload the file-service
        /// calls; the standard implementation forwards signed-in requests to the older overloads (with or without
        /// upload-hint, with or without asset) and refuses anonymous ones.
        /// </summary>
        /// <param name="name">the file-name</param>
        /// <param name="content">the file-content</param>
        /// <param name="uploadHint">a hint that helps the Uploader-module to decide what to do with the uploaded file; may be empty</param>
        /// <param name="uploadingPrincipal">the principal that is uploading the given file</param>
        /// <param name="access">reason, anonymous flag and asset-key of the request</param>
        /// <param name="verifyNestedFile">callback that allows a File-Handler to process nested files</param>
        /// <returns>the result of the upload-operation</returns>
        /// <exception cref="NotSupportedException">for an anonymous request, unless the handler overrides this
        /// overload — the file-service answers it with 404</exception>
        public Task<FileOperationResult> AddFile(string name, byte[] content, string uploadHint, ClaimsPrincipal uploadingPrincipal,
            FileAccessContext access, Func<string, byte[], bool> verifyNestedFile)
        {
            ArgumentNullException.ThrowIfNull(access);
            if (access.IsAnonymous)
            {
                throw new NotSupportedException($"{GetType().FullName} does not accept anonymous uploads.");
            }

            if (string.IsNullOrEmpty(uploadHint))
            {
                return access.HasAsset
                    ? AddFile(name, content, access.AssetKey, uploadingPrincipal, verifyNestedFile)
                    : AddFile(name, content, uploadingPrincipal?.Identity, verifyNestedFile);
            }

            return access.HasAsset
                ? AddFile(name, content, uploadHint, access.AssetKey, uploadingPrincipal)
                : AddFile(name, content, uploadHint, uploadingPrincipal?.Identity);
        }
    }
}
