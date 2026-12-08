using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Routing;
using ITVComponents.WebCoreToolkit.ServiceShared.FileHandling;
using ITVComponents.WebCoreToolkit.ServiceShared.Model;
using ITVComponents.WebCoreToolkit.ServiceShared.Options;
using ITVComponents.WebCoreToolkit.ServiceShared.Service;
using ITVComponents.WebCoreToolkit.Tokens;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudBlazor;

namespace ITVComponents.WebCoreToolkit.Blazor.SharedComponents
{
    /// <summary>
    /// Eine Bild-Ablage fuer den <see cref="MarkdownEditor"/> und die <see cref="MarkdownView"/>, die ueber einen
    /// FileHandler der Datei-Schnittstelle laeuft - je Feld mit eigenem Modul, Zweck und Bezug.
    /// </summary>
    /// <remarks>
    /// <para>**Wozu.** Bilder, die an einem Datensatz haengen (das Foto am Kunden, das Bild an der Dienstleistung),
    /// gehoeren dem Datensatz und seinem Mandanten, nicht der Hilfe-Bibliothek. Der FileHandler entscheidet, wer sie
    /// sieht (Rechte je Zweck, Freigaben ueber den AssetKey), wie gross sie sein duerfen (UploadOptions) und was mit
    /// ihnen geschieht, wenn der Datensatz geht. Diese Klasse verbindet nur Editor und Handler.</para>
    /// <para>**Was im Text steht.** <c>file:{Modul}/{Zweck}/{Identifier}</c> - lesbar und OHNE Token. Ein Token ist
    /// mit dem Server-Schluessel verschluesselt; im Text gespeichert, ginge jedes Bild bei einem Schluessel- oder
    /// Formatwechsel, einem Export oder einer Uebernahme in eine andere Installation verloren. Erst beim Anzeigen
    /// entsteht ein frisches Token (<see cref="ResolveUrlAsync"/>), unter einer Freigabe mit deren AssetKey.</para>
    /// <para>**Was der Handler liefern muss.** Beim Hochladen den Identifier ueber <c>FileOperationResult.Stored(id)</c>;
    /// ohne ihn kann kein Verweis entstehen. Beim Lesen sollte er pruefen, ob der Identifier zum Zweck passt
    /// (<c>FileAccessContext.Reason</c>, Leitfaden &#167;142).</para>
    /// <para>**Voraussetzung im Host.** Die Anzeige laedt das Bild ueber <c>/File/{token}</c> bzw.
    /// <c>/File?FileToken={token}</c> - also ueber das Net-WebPart mit <c>UseFileServices</c>, dessen
    /// <c>UseFileTokenFromQuery</c> (als <see cref="FileLinkOptions"/>) die Form bestimmt. Der Upload selbst laeuft im Circuit ueber <see cref="IFileServiceHandler"/>.</para>
    /// </remarks>
    public class FileHandlerMarkdownResourcePicker : IMarkdownResourcePicker
    {
        /// <summary>Das Schema der Verweise im Text.</summary>
        public const string Scheme = "file:";

        private static readonly IReadOnlyDictionary<string, string> NoPrefixes = new Dictionary<string, string>();

        private readonly IServiceProvider services;
        private readonly IFileServiceHandler fileService;
        private readonly AuthenticationStateProvider authState;
        private readonly IUrlFormat urlFormat;
        private readonly ILogger<FileHandlerMarkdownResourcePicker> logger;
        private readonly ConcurrentDictionary<string, string?> resolved = new(StringComparer.Ordinal);
        private bool? canUse;

        /// <summary>Legt eine Ablage fuer ein Feld an.</summary>
        /// <param name="services">die Dienste der Komponente (Circuit-Scope)</param>
        /// <param name="module">der Name des FileHandler-Plugins</param>
        /// <param name="reason">der Zweck - entscheidet ueber Rechte und, beim Lesen, ueber die passende Datei</param>
        /// <param name="uploadHint">der Bezug fuer den Handler, etwa <c>customer:42</c></param>
        public FileHandlerMarkdownResourcePicker(IServiceProvider services, string module, string reason, string? uploadHint = null)
        {
            if (string.IsNullOrWhiteSpace(module) || module.Contains('/'))
            {
                throw new ArgumentException("A module name without '/' is required.", nameof(module));
            }

            if (string.IsNullOrWhiteSpace(reason) || reason.Contains('/'))
            {
                throw new ArgumentException("A reason without '/' is required.", nameof(reason));
            }

            this.services = services ?? throw new ArgumentNullException(nameof(services));
            Module = module;
            Reason = reason;
            UploadHint = uploadHint;
            fileService = services.GetRequiredService<IFileServiceHandler>();
            authState = services.GetRequiredService<AuthenticationStateProvider>();
            urlFormat = services.GetRequiredService<IUrlFormat>();
            logger = services.GetRequiredService<ILogger<FileHandlerMarkdownResourcePicker>>();
        }

        /// <summary>Der Name des FileHandler-Plugins.</summary>
        public string Module { get; }

        /// <summary>Der Zweck der Ablage.</summary>
        public string Reason { get; }

        /// <summary>Der Bezug, der beim Hochladen als Upload-Hint mitgeht.</summary>
        public string? UploadHint { get; }

        /// <summary>
        /// Ob das Token in der Query steht (<c>/File?FileToken=</c>). Ohne Angabe gilt <see cref="FileLinkOptions"/>,
        /// die das Net-WebPart aus <c>NetPartOptions.UseFileTokenFromQuery</c> setzt - so passt der Link zur Route.
        /// </summary>
        public bool? TokenAsQuery { get; init; }

        /// <summary>Dateifilter der Auswahl beim Knopf in der Werkzeugleiste.</summary>
        public string Accept { get; init; } = "image/*";

        /// <summary>Obergrenze dieser Ablage je Datei; die Regel des Handlers (UploadOptions) gilt zusaetzlich.</summary>
        public long MaxUploadBytes { get; init; } = 32L * 1024 * 1024;

        /// <inheritdoc />
        public IReadOnlyDictionary<string, string> UrlPrefixes => NoPrefixes;

        /// <inheritdoc />
        public IReadOnlyCollection<string> ResolvedSchemes { get; } = new[] { Scheme };

        /// <summary>Der Verweis fuer eine Datei dieses Handlers.</summary>
        public static string FormatReference(string module, string reason, string fileIdentifier)
            => $"{Scheme}{module}/{reason}/{Uri.EscapeDataString(fileIdentifier)}";

        /// <summary>Zerlegt einen Verweis <c>file:{Modul}/{Zweck}/{Identifier}</c>.</summary>
        public static bool TryParseReference(string? reference, out string module, out string reason, out string fileIdentifier)
        {
            module = reason = fileIdentifier = string.Empty;
            if (string.IsNullOrEmpty(reference) || !reference.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var parts = reference.Substring(Scheme.Length).Split('/', 3);
            if (parts.Length != 3 || parts.Any(string.IsNullOrWhiteSpace))
            {
                return false;
            }

            module = parts[0];
            reason = parts[1];
            fileIdentifier = Uri.UnescapeDataString(parts[2]);
            return true;
        }

        /// <inheritdoc />
        public string ReferenceFor(string name) => FormatReference(Module, Reason, name);

        /// <inheritdoc />
        /// <remarks>Auswaehlen heisst hier: eine Datei vom Geraet hochladen. Eine Liste der Dateien kennt ein FileHandler nicht.</remarks>
        public Task<bool> CanPickAsync(CancellationToken ct = default) => CanUseAsync();

        /// <inheritdoc />
        public Task<bool> CanUploadAsync(CancellationToken ct = default) => CanUseAsync();

        private async Task<bool> CanUseAsync()
        {
            if (canUse is null)
            {
                var (hasAsset, assetKey) = SharedAssetCallContext.Resolve(services);
                canUse = await fileService.CanAccessAsync(Module, Reason, hasAsset, assetKey);
            }

            return canUse.Value;
        }

        /// <inheritdoc />
        public async Task<MarkdownResourceReference?> PickAsync(MarkdownResourceKind kind, CancellationToken ct = default)
        {
            var dialogs = services.GetRequiredService<IDialogService>();
            var parameters = new DialogParameters<MarkdownFilePickDialog>
            {
                { d => d.Accept, kind == MarkdownResourceKind.Video ? "video/*" : Accept },
                { d => d.MaxBytes, MaxUploadBytes }
            };
            var dialog = await dialogs.ShowAsync<MarkdownFilePickDialog>(
                kind == MarkdownResourceKind.Video ? "Insert video" : "Insert image", parameters,
                new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true });
            var result = await dialog.Result;
            if (result is not { Canceled: false, Data: MarkdownResourceUpload upload })
            {
                return null;
            }

            await using (upload.Content)
            {
                var identifier = await UploadAsync(upload, ct);
                if (identifier is null)
                {
                    return null;
                }

                return new MarkdownResourceReference
                {
                    Kind = kind,
                    Url = ReferenceFor(identifier),
                    Text = Path.GetFileNameWithoutExtension(upload.FileName ?? identifier)
                };
            }
        }

        /// <inheritdoc />
        /// <returns>der Identifier, unter dem der Handler die Datei abgelegt hat</returns>
        public async Task<string?> UploadAsync(MarkdownResourceUpload upload, CancellationToken ct = default)
        {
            var snackbar = services.GetService<ISnackbar>();
            var options = fileService.ResolveUploadOptions(Module, Reason);
            var limit = Math.Min(MaxUploadBytes, options.MaxUploadSize > 0 ? options.MaxUploadSize : MaxUploadBytes);
            byte[] bytes;
            using (var buffer = new MemoryStream())
            {
                await upload.Content.CopyToAsync(buffer, ct);
                bytes = buffer.ToArray();
            }

            if (bytes.LongLength > limit)
            {
                logger.LogWarning("Image for {Module}/{Reason} rejected: {Size} bytes exceed the limit of {Limit} bytes.",
                    Module, Reason, bytes.LongLength, limit);
                snackbar?.Add($"The file is too large (limit {limit / 1024 / 1024} MB).", Severity.Warning);
                return null;
            }

            var user = (await authState.GetAuthenticationStateAsync()).User;
            var (hasAsset, assetKey) = SharedAssetCallContext.Resolve(services);
            var file = new ParsedMultipartFile
            {
                FileName = string.IsNullOrWhiteSpace(upload.FileName) ? GeneratedName(upload.ContentType) : upload.FileName,
                ContentType = upload.ContentType,
                Content = bytes,
                IsFormData = false
            };
            var result = await fileService.ProcessFileUpload(Module, Reason, UploadHint, user, new[] { file }, options,
                hasAsset: hasAsset, assetKey: assetKey);
            if (!result.Success)
            {
                var message = result.Errors is { Count: > 0 }
                    ? string.Join(" ", result.Errors.Select(e => e.Message))
                    : result.Code.ToString();
                logger.LogWarning("Image upload to {Module}/{Reason} failed: {Code} {Message}.", Module, Reason, result.Code, message);
                snackbar?.Add($"The image could not be stored: {message}", Severity.Error);
                return null;
            }

            var identifier = result.StoredFileIdentifiers.FirstOrDefault();
            if (string.IsNullOrEmpty(identifier))
            {
                // Gespeichert, aber ohne Rueckmeldung, unter welchem Namen: dann gibt es nichts, worauf der Text
                // verweisen koennte. Das ist ein Fehler im Handler, nicht beim Benutzer.
                logger.LogError("File-handler {Module} stored an upload for {Reason} but reported no identifier; return FileOperationResult.Stored(id) from AddFile.",
                    Module, Reason);
                snackbar?.Add("The image was stored, but cannot be referenced.", Severity.Error);
                return null;
            }

            return identifier;
        }

        /// <inheritdoc />
        public Task<string?> ResolveUrlAsync(string reference, CancellationToken ct = default)
            => Task.FromResult(resolved.GetOrAdd(reference, BuildUrl));

        private string? BuildUrl(string reference)
        {
            if (!TryParseReference(reference, out var module, out var reason, out var identifier))
            {
                logger.LogWarning("Markdown reference {Reference} is not of the form file:{{module}}/{{reason}}/{{identifier}}; it stays text.", reference);
                return null;
            }

            var (_, assetKey) = SharedAssetCallContext.Resolve(services);
            var token = new FileDownloadToken
            {
                HandlerModuleName = module,
                DownloadReason = reason,
                FileIdentifier = identifier,
                FileDownload = false,
                AssetKey = string.IsNullOrEmpty(assetKey) ? null : assetKey
            }.CompressToken();
            var asQuery = TokenAsQuery ?? services.GetService<IOptions<FileLinkOptions>>()?.Value.FileTokenAsQuery ?? false;
            return urlFormat.FormatUrl(asQuery
                ? $"[SlashPermissionScope]/File?FileToken={token}"
                : $"[SlashPermissionScope]/File/{token}");
        }

        private static string GeneratedName(string? contentType)
        {
            var extension = contentType?.ToLowerInvariant() switch
            {
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                "image/gif" => ".gif",
                "image/webp" => ".webp",
                _ => ".bin"
            };
            return $"pasted-{DateTime.UtcNow:yyyyMMdd-HHmmss}{extension}";
        }
    }
}
