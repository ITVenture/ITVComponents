using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSettingsViews.Components
{
    /// <summary>
    /// Keeps a failing section from taking the whole settings page (and the circuit) down: the error is logged with
    /// the section key and <see cref="ErrorBoundaryBase.ErrorContent"/> is shown in place of the section. Switching tabs builds a new
    /// boundary, so the section gets a fresh try.
    /// </summary>
    public sealed class SettingsSectionBoundary : ErrorBoundaryBase
    {
        [Inject] private ILogger<SettingsSectionBoundary> Logger { get; set; } = default!;

        /// <summary>Key of the section inside, for the log.</summary>
        [Parameter] public string SectionKey { get; set; } = string.Empty;

        /// <inheritdoc />
        protected override Task OnErrorAsync(Exception exception)
        {
            Logger.LogError(exception, "Settings module '{Key}' failed to render; the section shows an error notice instead.", SectionKey);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (CurrentException == null)
            {
                builder.AddContent(0, ChildContent);
            }
            else
            {
                builder.AddContent(1, ErrorContent?.Invoke(CurrentException));
            }
        }
    }
}
