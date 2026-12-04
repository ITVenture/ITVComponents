using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using ITVComponents.WebCoreToolkit.Blazor.TenantSettings;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test.TenantSettings
{
    /// <summary>Reiter A: zeigt, welchen Kontext er bekommen hat.</summary>
    public sealed class SectionA : ComponentBase
    {
        [CascadingParameter] public TenantSettingsContext? SettingsContext { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
            => builder.AddMarkupContent(0, $"<p class=\"section-a\">A:{SettingsContext?.SectionKey}</p>");
    }

    /// <summary>Reiter B.</summary>
    public sealed class SectionB : ComponentBase
    {
        [CascadingParameter] public TenantSettingsContext? SettingsContext { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
            => builder.AddMarkupContent(0, $"<p class=\"section-b\">B:{SettingsContext?.SectionKey}</p>");
    }

    /// <summary>Ein Reiter, der beim Aufbau scheitert.</summary>
    public sealed class BrokenSection : ComponentBase
    {
        protected override void OnInitialized() => throw new InvalidOperationException("broken on purpose");
    }

    /// <summary>Sichtbarkeit ohne Sicherheits-Repository: alles sichtbar ausser den genannten Keys.</summary>
    internal sealed class FakeSettingsAccess : ISettingsModuleAccess
    {
        public HashSet<string> Hidden { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool CanSee(SettingsModuleDescriptor module) => !Hidden.Contains(module.Key);
    }

    /// <summary>Sammelt die Log-Eintraege, damit ein Test sie pruefen kann.</summary>
    internal sealed class TestLogs : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new ListLogger(Entries);

        public void Dispose()
        {
        }

        private sealed class ListLogger(ConcurrentQueue<(LogLevel Level, string Message)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
                => entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }
}
