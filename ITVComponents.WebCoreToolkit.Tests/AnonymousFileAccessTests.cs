using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Claims;
using System.Security.Principal;
using System.Threading.Tasks;
using ITVComponents.Plugins;
using ITVComponents.WebCoreToolkit.ServiceShared.FileHandling;
using ITVComponents.WebCoreToolkit.ServiceShared.Model;
using ITVComponents.WebCoreToolkit.ServiceShared.Options;
using ITVComponents.WebCoreToolkit.ServiceShared.Service;
using ITVComponents.WebCoreToolkit.Tokens;
using ITVComponents.WebCoreToolkit.WebPlugins;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    /// <summary>
    /// Anonymous file access (<c>/AnonymousFile/</c>, Leitfaden &#167;142): only handlers marked [AllowAnonymous],
    /// only for their LegalAnonymousReasons, and only when the handler serves anonymous requests itself. Before,
    /// withAuthorization:false skipped every check, and the reason never reached the handler.
    /// </summary>
    [TestClass]
    public class AnonymousFileAccessTests
    {
        #region test handlers

        /// <summary>Keeps every standard implementation of the contract; records which old overload was used.</summary>
        public class DefaultsHandler : IFileHandler
        {
            public readonly List<string> Calls = new();

            public string UniqueName { get; set; } = "Files";

            public event EventHandler Disposed;

            public string[] LegalAnonymousReasons { get; set; } = Array.Empty<string>();

            public string[] PermissionsForReason(string reason) => new[] { "Files.Read" };

            public FileOperationResult AddFile(string name, byte[] content, IIdentity uploadingIdentity, Func<string, byte[], bool> verifyNestedFile)
            {
                Calls.Add("AddFile:identity");
                return FileOperationResult.Ok();
            }

            public FileOperationResult AddFile(string name, byte[] content, string uploadHint, IIdentity uploadingIdentity)
            {
                Calls.Add($"AddFile:hint:{uploadHint}");
                return FileOperationResult.Ok();
            }

            public FileOperationResult AddFile(string name, byte[] content, string uploadHint, string assetKey, ClaimsPrincipal uploadingPrincipal)
            {
                Calls.Add($"AddFile:hint+asset:{assetKey}");
                return FileOperationResult.Ok();
            }

            public FileOperationResult AddFile(string name, byte[] content, string assetKey, ClaimsPrincipal uploadingPrincipal, Func<string, byte[], bool> verifyNestedFile)
            {
                Calls.Add($"AddFile:asset:{assetKey}");
                return FileOperationResult.Ok();
            }

            public FileReadResult ReadFile(string fileIdentifier, IIdentity downloadingIdentity)
            {
                Calls.Add($"ReadFile:identity:{fileIdentifier}");
                return new FileReadResult { Success = true, FileContent = new MemoryStream(new byte[] { 1 }) };
            }

            public FileReadResult ReadFile(string fileIdentifier, ClaimsPrincipal downloadingIdentity, string assetKey)
            {
                Calls.Add($"ReadFile:asset:{assetKey}");
                return new FileReadResult { Success = true, FileContent = new MemoryStream(new byte[] { 1 }) };
            }

            public void Dispose() => Disposed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Marked and naming reasons, but still on the standard implementation - which refuses anonymous requests.</summary>
        [AllowAnonymous]
        public class MarkedDefaultsHandler : DefaultsHandler
        {
        }

        /// <summary>Built for anonymous access: takes the overload over and sees reason and anonymous flag.</summary>
        [AllowAnonymous]
        public class AnonymousServingHandler : DefaultsHandler, IFileHandler
        {
            public FileAccessContext SeenAccess;

            public FileReadResult ReadFile(string fileIdentifier, ClaimsPrincipal downloadingPrincipal, FileAccessContext access)
            {
                SeenAccess = access;
                return new FileReadResult { Success = true, FileContent = new MemoryStream(new byte[] { 7 }), ContentType = "image/png" };
            }

            public FileOperationResult AddFile(string name, byte[] content, string uploadHint, ClaimsPrincipal uploadingPrincipal,
                FileAccessContext access, Func<string, byte[], bool> verifyNestedFile)
            {
                SeenAccess = access;
                return FileOperationResult.Ok();
            }
        }

        public class AsyncDefaultsHandler : IAsyncFileHandler
        {
            public readonly List<string> Calls = new();

            public string UniqueName { get; set; } = "AsyncFiles";

            public event EventHandler Disposed;

            public string[] PermissionsForReason(string reason) => Array.Empty<string>();

            public Task<FileOperationResult> AddFile(string name, byte[] content, IIdentity uploadingIdentity, Func<string, byte[], bool> verifyNestedFile)
            {
                Calls.Add("AddFile:identity");
                return Task.FromResult(FileOperationResult.Ok());
            }

            public Task<FileOperationResult> AddFile(string name, byte[] content, string uploadHint, IIdentity uploadingIdentity)
            {
                Calls.Add($"AddFile:hint:{uploadHint}");
                return Task.FromResult(FileOperationResult.Ok());
            }

            public Task<FileReadResult> ReadFile(string fileIdentifier, IIdentity downloadingIdentity)
            {
                Calls.Add($"ReadFile:identity:{fileIdentifier}");
                return Task.FromResult(new FileReadResult { Success = true, FileContent = Stream.Null });
            }

            public void Dispose() => Disposed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Plugin helper whose operation scope hands out exactly one handler.</summary>
        public class PluginHelperProxy : DispatchProxy
        {
            public IPlugin Handler;

            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                if (targetMethod.Name == nameof(IWebPluginHelper.CreateOperationScope))
                {
                    var factory = Create<IPluginFactory, FactoryProxy>();
                    ((FactoryProxy)(object)factory).Handler = Handler;
                    return factory;
                }

                if (targetMethod.Name == nameof(IDisposable.Dispose))
                {
                    return null;
                }

                throw new NotSupportedException($"{targetMethod.Name} is not expected here.");
            }
        }

        public class FactoryProxy : DispatchProxy
        {
            public IPlugin Handler;

            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                if (targetMethod.Name == "get_Item")
                {
                    return Handler;
                }

                if (targetMethod.Name == nameof(IDisposable.Dispose))
                {
                    return null;
                }

                throw new NotSupportedException($"{targetMethod.Name} is not expected here.");
            }
        }

        #endregion

        private static readonly ClaimsPrincipal Nobody = new(new ClaimsIdentity());

        private static IFileServiceHandler Service(IPlugin handler)
        {
            var helper = DispatchProxy.Create<IWebPluginHelper, PluginHelperProxy>();
            ((PluginHelperProxy)(object)helper).Handler = handler;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(helper);
            var provider = services.BuildServiceProvider();
            var type = typeof(IFileServiceHandler).Assembly.GetType(
                "ITVComponents.WebCoreToolkit.ServiceShared.Service.Impl.DefaultFileServiceHandler", throwOnError: true);
            return (IFileServiceHandler)ActivatorUtilities.CreateInstance(provider, type!);
        }

        private static Task<FileOperationResult> AnonymousDownload(IPlugin handler, string reason = "OfferingImage")
            => Service(handler).ProcessFileDownload("Files", reason, "img-1", Nobody, withAuthorization: false);

        [TestMethod]
        public void TheGateWantsTheAttributeAndALegalReason()
        {
            Assert.IsFalse(AnonymousFileAccess.IsPermitted(new DefaultsHandler { LegalAnonymousReasons = new[] { "OfferingImage" } }, "OfferingImage", out var denial));
            StringAssert.Contains(denial, "[AllowAnonymous]");

            Assert.IsFalse(AnonymousFileAccess.IsPermitted(new MarkedDefaultsHandler(), "OfferingImage", out denial));
            StringAssert.Contains(denial, "no LegalAnonymousReasons");

            var marked = new MarkedDefaultsHandler { LegalAnonymousReasons = new[] { "OfferingImage" } };
            Assert.IsTrue(AnonymousFileAccess.IsPermitted(marked, "OfferingImage", out denial));
            Assert.IsNull(denial);
            Assert.IsFalse(AnonymousFileAccess.IsPermitted(marked, "CustomerImage", out _));
            Assert.IsFalse(AnonymousFileAccess.IsPermitted(marked, "offeringimage", out _), "compared ordinally");
            Assert.IsFalse(AnonymousFileAccess.IsPermitted(marked, null, out _));
        }

        [TestMethod]
        public void TheStandardContractForwardsSignedInRequestsToTheOlderOverloads()
        {
            var handler = new DefaultsHandler();
            IFileHandler contract = handler;
            var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(System.Security.Claims.ClaimTypes.Name, "a") }, "Test"));

            contract.ReadFile("f1", user, new FileAccessContext { Reason = "R" });
            contract.ReadFile("f2", user, new FileAccessContext { Reason = "R", AssetKey = "K" });
            contract.AddFile("n", new byte[1], null, user, new FileAccessContext { Reason = "R" }, (_, _) => true);
            contract.AddFile("n", new byte[1], null, user, new FileAccessContext { Reason = "R", AssetKey = "K" }, (_, _) => true);
            contract.AddFile("n", new byte[1], "H", user, new FileAccessContext { Reason = "R" }, (_, _) => true);
            contract.AddFile("n", new byte[1], "H", user, new FileAccessContext { Reason = "R", AssetKey = "K" }, (_, _) => true);

            CollectionAssert.AreEqual(new[]
            {
                "ReadFile:identity:f1", "ReadFile:asset:K",
                "AddFile:identity", "AddFile:asset:K", "AddFile:hint:H", "AddFile:hint+asset:K"
            }, handler.Calls);
        }

        [TestMethod]
        public async Task TheStandardContractRefusesAnonymousRequests()
        {
            IFileHandler sync = new DefaultsHandler();
            var anonymous = new FileAccessContext { Reason = "R", IsAnonymous = true };
            Assert.ThrowsExactly<NotSupportedException>(() => sync.ReadFile("f", Nobody, anonymous));
            Assert.ThrowsExactly<NotSupportedException>(() => sync.AddFile("n", new byte[1], null, Nobody, anonymous, (_, _) => true));

            var asyncHandler = new AsyncDefaultsHandler();
            IAsyncFileHandler contract = asyncHandler;
            Assert.ThrowsExactly<NotSupportedException>(() => contract.ReadFile("f", Nobody, anonymous));
            await contract.ReadFile("f", Nobody, new FileAccessContext { Reason = "R" });
            await contract.AddFile("n", new byte[1], "H", Nobody, new FileAccessContext { Reason = "R" }, (_, _) => true);
            CollectionAssert.AreEqual(new[] { "ReadFile:identity:f", "AddFile:hint:H" }, asyncHandler.Calls);
        }

        [TestMethod]
        public async Task AnAnonymousDownloadReachesOnlyAHandlerBuiltForIt()
        {
            var unmarked = new DefaultsHandler { LegalAnonymousReasons = new[] { "OfferingImage" } };
            Assert.AreEqual(FileOperationCode.NotFound, (await AnonymousDownload(unmarked)).Code);
            Assert.AreEqual(0, unmarked.Calls.Count, "refused before the handler is asked");

            var defaults = new MarkedDefaultsHandler { LegalAnonymousReasons = new[] { "OfferingImage" } };
            Assert.AreEqual(FileOperationCode.NotFound, (await AnonymousDownload(defaults)).Code,
                "marked, but the handler keeps the standard implementation");

            var serving = new AnonymousServingHandler { LegalAnonymousReasons = new[] { "OfferingImage" } };
            Assert.AreEqual(FileOperationCode.NotFound, (await AnonymousDownload(serving, "CustomerImage")).Code);
            Assert.IsNull(serving.SeenAccess, "a reason outside LegalAnonymousReasons never reaches the handler");

            var result = await AnonymousDownload(serving);
            Assert.AreEqual(FileOperationCode.OkWithContent, result.Code);
            Assert.IsTrue(serving.SeenAccess.IsAnonymous);
            Assert.AreEqual("OfferingImage", serving.SeenAccess.Reason);
            Assert.IsFalse(serving.SeenAccess.HasAsset);
        }

        [TestMethod]
        public async Task AnAnonymousUploadNeedsTheHandlerToTakeItOver()
        {
            var files = new[] { new ParsedMultipartFile { FileName = "a.png", Content = new byte[] { 1, 2 } } };

            var defaults = new MarkedDefaultsHandler { LegalAnonymousReasons = new[] { "Feedback" } };
            var refused = await Service(defaults).ProcessFileUpload("Files", "Feedback", null, Nobody, files, new UploadOptions(), withAuthorization: false);
            Assert.AreEqual(FileOperationCode.NotFound, refused.Code);
            Assert.AreEqual(0, defaults.Calls.Count);

            var serving = new AnonymousServingHandler { LegalAnonymousReasons = new[] { "Feedback" } };
            var accepted = await Service(serving).ProcessFileUpload("Files", "Feedback", null, Nobody, files, new UploadOptions(), withAuthorization: false);
            Assert.IsTrue(accepted.Success);
            Assert.IsTrue(serving.SeenAccess.IsAnonymous);
            Assert.AreEqual("Feedback", serving.SeenAccess.Reason);
        }

        [TestMethod]
        public async Task AMissingHandlerIsNotFound()
        {
            var result = await Service(null).ProcessFileUpload("Files", "Feedback", null, Nobody,
                new[] { new ParsedMultipartFile { FileName = "a.png", Content = new byte[] { 1 } } }, new UploadOptions(), withAuthorization: false);
            Assert.AreEqual(FileOperationCode.NotFound, result.Code, "used to end in a NullReferenceException");
        }

        [TestMethod]
        public void OnlyEncryptedTokensComeFromTheServer()
        {
            // The prefix CompressToken writes for an encrypted token (the encryption itself is covered by TokenHelperLegacyTests).
            Assert.IsTrue(TokenHelper.IsEncryptedToken("c.AAAA"));
            var payload = new Dictionary<string, string> { ["FileIdentifier"] = "img-1" };
            Assert.IsFalse(TokenHelper.IsEncryptedToken(payload.CompressToken(encrypt: false)));
            Assert.IsFalse(TokenHelper.IsEncryptedToken(null));
        }
    }
}
