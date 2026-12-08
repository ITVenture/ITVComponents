using ITVComponents.Json;
using ITVComponents.WebCoreToolkit.BackgroundProcessing;
using ITVComponents.WebCoreToolkit.Configuration;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Security.AssetLevelImpersonation;
using ITVComponents.WebCoreToolkit.ServiceShared.Extensions;
using ITVComponents.WebCoreToolkit.ServiceShared.FileHandling;
using ITVComponents.WebCoreToolkit.ServiceShared.Model;
using ITVComponents.WebCoreToolkit.ServiceShared.Options;
using ITVComponents.WebCoreToolkit.WebPlugins;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

namespace ITVComponents.WebCoreToolkit.ServiceShared.Service.Impl
{
    internal class DefaultFileServiceHandler:IFileServiceHandler
    {
        private readonly IServiceProvider services;
        private readonly ILogger<DefaultFileServiceHandler> logger;

        public DefaultFileServiceHandler(IServiceProvider services, ILogger<DefaultFileServiceHandler> logger)
        {
            this.services = services;
            this.logger = logger;
        }

        public UploadOptions ResolveUploadOptions(string uploadModule, string reason)
        {
            var handlerOptionsName = $"{uploadModule}UploadSettings";
            var handlerReasonOptionsName = $"{reason}_{handlerOptionsName}";
            var scopeOptions = services.GetService<IScopedSettingsProvider>();
            var globalOptions = services.GetService<IGlobalSettingsProvider>();
            var handlerSettingsRaw = scopeOptions?.GetJsonSetting(handlerOptionsName) ??
                                     globalOptions?.GetJsonSetting(handlerOptionsName);
            var reasonSettingsRaw = scopeOptions?.GetJsonSetting(handlerReasonOptionsName) ??
                                    globalOptions?.GetJsonSetting(handlerReasonOptionsName);
            var finalSettingsRaw = reasonSettingsRaw ?? handlerSettingsRaw;
            var options = new UploadOptions();
            if (!string.IsNullOrEmpty(finalSettingsRaw))
            {
                options = JsonHelper.FromJsonString<UploadOptions>(finalSettingsRaw, SerializationTypingMode.StaticTyping);
            }

            return options;
        }

        public async Task<FileOperationResult> ProcessFileUpload(string uploadModule, string reason, string uploadHint,
            ClaimsPrincipal principal,
            ParsedMultipartFile[] files, UploadOptions options, bool withAuthorization = true, bool hasAsset = false, string assetKey = null)
        {
            IImpersonationControl assetImpersonator = null;
            IDisposable assetAccess = null;
            if (!string.IsNullOrEmpty(assetKey))
            {
                assetImpersonator = services.GetRequiredService<IImpersonationControl>();
                assetAccess = assetImpersonator.AsAssetAccessor(assetKey);
            }

            try
            {
                // Load the handler from a per-operation plugin-scope: a handler that takes the system-context as a
                // scope-owned dependency (MLM §8) then receives a fresh, per-operation context that is disposed when
                // this upload completes. Without §8 opt-in the scope is empty → behavior unchanged.
                using var opScope = services.GetService<IWebPluginHelper>().CreateOperationScope();
                var fileHandler = services.GetFileHandler(opScope, uploadModule);
                var syncHandler = fileHandler as IFileHandler;
                var asyncHandler = fileHandler as IAsyncFileHandler;
                if (syncHandler == null && asyncHandler == null)
                {
                    LogHandlerMissing("upload", uploadModule, reason, withAuthorization);
                    return FileOperationResult.NotFound(new FileError("Handler", $"No file-handler '{uploadModule}' found."));
                }

                var anonymous = !withAuthorization;
                var access = new FileAccessContext
                {
                    Reason = reason,
                    IsAnonymous = anonymous,
                    AssetKey = hasAsset ? assetKey : null
                };
                if (anonymous && !AnonymousFileAccess.IsPermitted(fileHandler, reason, out var anonymousDenial))
                {
                    logger.LogWarning("Anonymous file upload {Module}/{Reason} refused: {Denial}.", uploadModule, reason, anonymousDenial);
                    return FileOperationResult.NotFound();
                }

                var requiredPermissions = anonymous ? null : fileHandler.PermissionsForReason(reason);
                if (anonymous || (requiredPermissions != null && requiredPermissions.Length != 0 &&
                                  services.VerifyUserPermissions(requiredPermissions)))
                {
                    try
                    {
                        var storedIdentifiers = new List<string>();
                        foreach (var section in files)
                        {

                            if (!section.IsFormData)
                            {
                                if (VerifyFile(section.FileName, section.Content, options, out var deniedReason))
                                {
                                    // One call for every combination: the contract's standard implementation
                                    // picks the older overload (hint / asset) and refuses anonymous requests,
                                    // unless the handler took the overload over.
                                    Func<string, byte[], bool> verifyNested = (n, c) => VerifyFile(n, c, options, out _);
                                    var uploadResult = asyncHandler != null
                                        ? await asyncHandler.AddFile(section.FileName, section.Content, uploadHint, principal, access, verifyNested)
                                        : syncHandler.AddFile(section.FileName, section.Content, uploadHint, principal, access, verifyNested);

                                    if (uploadResult is { Success: false })
                                    {
                                        return FileOperationResult.BadRequest(uploadResult.Errors == null || uploadResult.Errors.Count == 0
                                            ? "Upload failed."
                                            : string.Join(Environment.NewLine, uploadResult.Errors.Select(e => e.Message)));
                                    }

                                    if (uploadResult?.StoredFileIdentifiers is { Count: > 0 } stored)
                                    {
                                        storedIdentifiers.AddRange(stored);
                                    }
                                }
                                else
                                {
                                    return FileOperationResult.BadRequest(deniedReason);
                                }
                            }
                            else if (section.IsFormData)
                            {
                                using var body = new MemoryStream(section.Content);
                                string formContent = null;
                                if (asyncHandler != null && asyncHandler is IAsyncFormProcessor asyncFormer)
                                {
                                    formContent = await asyncFormer.ProcessForm(section.Headers, body);
                                }
                                else if (syncHandler != null && syncHandler is IFormProcessor syncFormer)
                                {
                                    formContent = syncFormer.ProcessForm(section.Headers, body);
                                }

                                formContent ??= Encoding.Default.GetString(section.Content);
                                logger.LogDebug(new EventId(0, "Found Form-Disposition"),
                                    $"Form Content: {formContent})");
                            }
                        }

                        var rfh = syncHandler as IRespondingFileHandler;
                        var arh = asyncHandler as IAsyncRespondingFileHandler;
                        if (rfh == null && arh == null)
                        {
                            return WithStored(FileOperationResult.Ok(), storedIdentifiers);
                        }

                        var uploadResponse = arh != null ? await arh.GetUploadResult() : rfh.GetUploadResult();
                        if (uploadResponse == null)
                        {
                            return WithStored(FileOperationResult.Ok(), storedIdentifiers);
                        }

                        return WithStored(FileOperationResult.OkWithContent(uploadResponse), storedIdentifiers);
                    }
                    catch (NotSupportedException ex) when (anonymous)
                    {
                        // The handler is marked and names the reason, but keeps the standard implementation of the
                        // contract - which refuses anonymous uploads. Same answer as any other refusal.
                        logger.LogWarning(ex, "Anonymous file upload {Module}/{Reason} refused by the handler itself.", uploadModule, reason);
                        return FileOperationResult.NotFound();
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, $"An error occurred while processing the file upload upload-Module: {uploadModule}");
                        return FileOperationResult.BadRequest(ex.Message);
                    }
                }
                else
                {
                    var authenticated = services.VerifyCurrentUser();
                    LogDeniedTransfer("upload", uploadModule, reason, uploadHint, requiredPermissions,
                        authenticated, assetKey);
                    if (authenticated)
                    {
                        return FileOperationResult.Forbid();
                    }
                }
            }
            finally
            {
                assetAccess?.Dispose();
            }

            return FileOperationResult.UnAuthorized();
        }

        /// <summary>
        /// Reports a refused file-transfer. Until now the refusal left no trace at all — the caller only saw
        /// "permission denied", which points at the permissions even when they were never the question.
        /// </summary>
        /// <remarks>
        /// The constellation worth naming separately is the anonymous caller without an asset-key: a page
        /// running under a shared asset authorizes through the <b>ticket</b>, so when the key never reaches
        /// this call, the permission check runs against a user that does not exist and the message sends the
        /// search in the wrong direction.
        /// </remarks>
        private static FileOperationResult WithStored(FileOperationResult result, List<string> storedIdentifiers)
        {
            result.StoredFileIdentifiers = storedIdentifiers.ToArray();
            return result;
        }

        public Task<bool> CanAccessAsync(string module, string reason, bool hasAsset = false, string assetKey = null)
        {
            IDisposable assetAccess = null;
            if (hasAsset && !string.IsNullOrEmpty(assetKey))
            {
                assetAccess = services.GetRequiredService<IImpersonationControl>().AsAssetAccessor(assetKey);
            }

            try
            {
                using var opScope = services.GetService<IWebPluginHelper>().CreateOperationScope();
                var fileHandler = services.GetFileHandler(opScope, module);
                if (fileHandler == null)
                {
                    LogHandlerMissing("access check", module, reason, true);
                    return Task.FromResult(false);
                }

                var requiredPermissions = fileHandler.PermissionsForReason(reason);
                var permitted = requiredPermissions is { Length: > 0 } && services.VerifyUserPermissions(requiredPermissions);
                if (!permitted)
                {
                    logger.LogDebug("File access {Module}/{Reason} is not permitted for the current caller (asset: {HasAsset}).",
                        module, reason, hasAsset);
                }

                return Task.FromResult(permitted);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not determine the access to file-handler {Module}/{Reason}; treated as not permitted.", module, reason);
                return Task.FromResult(false);
            }
            finally
            {
                assetAccess?.Dispose();
            }
        }

        /// <summary>
        /// Reports a handler that could not be resolved. On the anonymous route the usual cause is the plugin load
        /// itself: without a signed-in user a plugin loads only when it is marked <c>AllowAnonymous</c> in its
        /// configuration, and tenant plugins never do.
        /// </summary>
        private void LogHandlerMissing(string operation, string module, string reason, bool withAuthorization)
        {
            if (!withAuthorization)
            {
                logger.LogWarning(
                    "Anonymous file {Operation} {Module}/{Reason}: no file-handler could be loaded. Without a signed-in user a " +
                    "plugin loads only when its configuration is marked AllowAnonymous, and tenant plugins never are.",
                    operation, module, reason);
                return;
            }

            logger.LogWarning("File {Operation} {Module}/{Reason}: no file-handler with this name could be loaded.",
                operation, module, reason);
        }

        private void LogDeniedTransfer(string operation, string module, string reason, string identifier,
            string[] requiredPermissions, bool authenticated, string assetKey)
        {
            var permissions = requiredPermissions is { Length: > 0 }
                ? string.Join(", ", requiredPermissions)
                : "<none configured>";
            if (!authenticated && string.IsNullOrEmpty(assetKey))
            {
                logger.LogWarning(
                    "File {Operation} {Module}/{Reason}/{Identifier} denied: the caller is not authenticated and no " +
                    "asset-key was supplied. Required permissions: {Permissions}. If this call originates from a page " +
                    "running under a shared asset, the caller has to pass hasAsset/assetKey (see ISharedAssetContext) — " +
                    "the permissions themselves were never checked against the share.",
                    operation, module, reason, identifier, permissions);
                return;
            }

            logger.LogWarning(
                "File {Operation} {Module}/{Reason}/{Identifier} denied. Required permissions: {Permissions}, " +
                "authenticated={Authenticated}, assetKey={AssetKey}.",
                operation, module, reason, identifier, permissions, authenticated,
                string.IsNullOrEmpty(assetKey) ? "<none>" : assetKey);
        }

        public async Task<FileOperationResult> ProcessFileDownload(string downloadModule, string reason, string fileIdentifier,
            ClaimsPrincipal principal, string defaultDownloadName = null, string defaultContentType = null,
            bool defaultFileDownload = true, bool withAuthorization = true, bool hasAsset = false, string assetKey = null)
        {
            IImpersonationControl assetImpersonator = null;
            IDisposable assetAccess = null;
            if (!string.IsNullOrEmpty(assetKey))
            {
                assetImpersonator = services.GetRequiredService<IImpersonationControl>();
                assetAccess = assetImpersonator.AsAssetAccessor(assetKey);
            }

            try
            {
                // Load the handler from a per-operation plugin-scope (see ProcessFileUpload). For a successful,
                // content-bearing download the scope-owned context may still back a lazily-read stream, so the
                // scope's disposal is handed to FileReadResult.DeferredDisposals (both edges dispose those only
                // after the stream has been served) instead of being released synchronously here.
                var opScope = services.GetService<IWebPluginHelper>().CreateOperationScope();
                var disposeScope = true;
                try
                {
                    var fileHandler = services.GetFileHandler(opScope, downloadModule);
                    var syncHandler = fileHandler as IFileHandler;
                    var asyncHandler = fileHandler as IAsyncFileHandler;
                    if (syncHandler == null && asyncHandler == null)
                    {
                        LogHandlerMissing("download", downloadModule, reason, withAuthorization);
                        return FileOperationResult.NotFound(new FileError("Handler", $"No file-handler '{downloadModule}' found."));
                    }

                    var anonymous = !withAuthorization;
                    var access = new FileAccessContext
                    {
                        Reason = reason,
                        IsAnonymous = anonymous,
                        AssetKey = hasAsset ? assetKey : null
                    };
                    if (anonymous && !AnonymousFileAccess.IsPermitted(fileHandler, reason, out var anonymousDenial))
                    {
                        logger.LogWarning("Anonymous file download {Module}/{Reason}/{Identifier} refused: {Denial}.",
                            downloadModule, reason, fileIdentifier, anonymousDenial);
                        return FileOperationResult.NotFound();
                    }

                    var requiredPermissions = anonymous ? null : fileHandler.PermissionsForReason(reason);
                    if (anonymous || (requiredPermissions != null && requiredPermissions.Length != 0 &&
                                      services.VerifyUserPermissions(requiredPermissions)))
                    {
                        FileReadResult readResult;
                        try
                        {
                            readResult = asyncHandler != null
                                ? await asyncHandler.ReadFile(fileIdentifier, principal, access)
                                : syncHandler.ReadFile(fileIdentifier, principal, access);
                        }
                        catch (NotSupportedException ex) when (anonymous)
                        {
                            // Marked and reason named, but the handler kept the standard implementation of the
                            // contract, which refuses anonymous downloads.
                            logger.LogWarning(ex, "Anonymous file download {Module}/{Reason}/{Identifier} refused by the handler itself.",
                                downloadModule, reason, fileIdentifier);
                            return FileOperationResult.NotFound();
                        }

                        if (readResult is { Success: true, FileContent: not null })
                        {
                            // Apply the host-supplied defaults for anything the handler left open.
                            readResult.DownloadName ??= defaultDownloadName;
                            readResult.ContentType ??= defaultContentType;
                            readResult.FileDownload ??= defaultFileDownload;
                            readResult.DeferredDisposals.Add(opScope);
                            disposeScope = false;
                            return FileOperationResult.OkWithContent(readResult);
                        }

                        return FileOperationResult.NotFound();
                    }

                    var authenticated = services.VerifyCurrentUser();
                    LogDeniedTransfer("download", downloadModule, reason, fileIdentifier, requiredPermissions,
                        authenticated, assetKey);

                    return authenticated ? FileOperationResult.Forbid() : FileOperationResult.UnAuthorized();
                }
                finally
                {
                    if (disposeScope)
                    {
                        opScope.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, $"An error occurred while processing the file download download-Module: {downloadModule}");
                return FileOperationResult.BadRequest(ex.Message);
            }
            finally
            {
                // Released after ReadFile returned: the content-stream may be backed by a lazily-read DB
                // resource that is kept alive through FileReadResult.DeferredDisposals (disposed by the host
                // once the stream has been served), but the asset-access scope is no longer needed.
                assetAccess?.Dispose();
            }
        }

        /// <summary>
        /// Verifies the name and content of an uploaded file
        /// </summary>
        /// <param name="name">the name of the file</param>
        /// <param name="content">the content of the file</param>
        /// <param name="options">the configured options for the upload</param>
        /// <param name="deniedReason">the reason why the file should not be accepted</param>
        /// <returns>a value indicating whether the file can be accepted by the uploader</returns>
        private static bool VerifyFile(string name, byte[] content, UploadOptions options, out string deniedReason)
        {
            if (options.UncheckedFileExtensions != null && options.UncheckedFileExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
            {
                deniedReason = "";
                return true;
            }

            if (!(options.FileExtensions == null || options.FileExtensions.Count == 0 || options.FileExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase)))
            {
                deniedReason = "File-Extension not allowed";
                return false;
            }

            if (!(options.MagicNumbers == null || options.MagicNumbers.Count == 0 || options.MagicNumbers.Any(n => n.SequenceEqual(content.Take(n.Length)))))
            {
                deniedReason = "File-Format not supported";
                return false;
            }

            deniedReason = "";
            return true;
        }
    }
}
