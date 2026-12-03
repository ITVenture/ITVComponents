using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Bunit;
using ITVComponents.WebCoreToolkit.Blazor.SharedComponents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MudBlazor.Services;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test
{
    /// <summary>
    /// Breite, Pruefregeln, neue Feldarten und Mehrfachauswahl von <see cref="DeclaredFieldsForm"/>.
    /// </summary>
    /// <remarks>
    /// Die Werte kommen ueber die Vorbelegung herein: Die Pruefung soll genau das fangen, was nicht ueber
    /// die Eingabe kam (zu lange gespeicherte Texte, alte Werte), und so bleibt der Test frei vom
    /// Bedienen der MudBlazor-Felder.
    /// </remarks>
    [TestClass]
    public class DeclaredFieldsFormRulesTest : BunitContext
    {
        private const string InvalidRule = "RULE-BROKEN";
        private const string InvalidFormat = "FORMAT";
        private const string TooLong = "TOO-LONG {0}";
        private const string BelowMin = "BELOW {0}";
        private const string AboveMax = "ABOVE {0}";

        private readonly ListLoggerProvider logs = new();

        [TestInitialize]
        public void Arrange()
        {
            JSInterop.Mode = JSRuntimeMode.Loose;
            Services.AddMudServices();
            Services.AddLogging(b => b.AddProvider(logs));
        }

        private IRenderedComponent<DeclaredFieldsForm> RenderForm(IReadOnlyDictionary<string, object?> prefill, params DeclaredField[] fields)
            => Render<DeclaredFieldsForm>(p => p
                .Add(x => x.Fields, fields)
                .Add(x => x.Prefill, prefill)
                .Add(x => x.PrefillIsInvariant, true)
                .Add(x => x.InvalidRuleMessage, InvalidRule)
                .Add(x => x.InvalidFormatMessage, InvalidFormat)
                .Add(x => x.TooLongMessage, TooLong)
                .Add(x => x.BelowMinimumMessage, BelowMin)
                .Add(x => x.AboveMaximumMessage, AboveMax));

        private static Dictionary<string, object?> Values(params (string Name, object? Value)[] values)
            => values.ToDictionary(v => v.Name, v => v.Value);

        private static bool TryInvariant(IRenderedComponent<DeclaredFieldsForm> cut, out Dictionary<string, string?> result)
        {
            Dictionary<string, string?>? captured = null;
            bool ok = cut.InvokeAsync(() =>
            {
                bool retVal = cut.Instance.TryGetInvariantResult(out var r);
                captured = r;
                return retVal;
            }).GetAwaiter().GetResult();
            cut.Render();
            result = captured!;
            return ok;
        }

        [TestMethod]
        public void InvalidRegex_MarksTheFieldAndIsLoggedOnce()
        {
            var field = new DeclaredField { Name = "code", Pattern = "(", PatternSyntax = DeclaredFieldPatternSyntax.Regex };
            var cut = RenderForm(Values(("code", "x")), field);

            StringAssert.Contains(cut.Markup, InvalidRule, "The broken rule is visible before anything is submitted.");
            Assert.IsFalse(TryInvariant(cut, out _));
            cut.Render();

            var errors = logs.Entries.Where(e => e.Level == LogLevel.Error && e.Message.Contains("validation pattern")).ToList();
            Assert.AreEqual(1, errors.Count, "Logged once, not on every render.");
            StringAssert.Contains(errors[0].Message, "code");
        }

        [TestMethod]
        public void InvalidRegex_DoesNotBlockAnEmptyOptionalField()
        {
            var field = new DeclaredField { Name = "code", Pattern = "(", PatternSyntax = DeclaredFieldPatternSyntax.Regex };
            var cut = RenderForm(Values(), field);

            Assert.IsTrue(TryInvariant(cut, out _), "Nothing there could break the rule.");
        }

        [TestMethod]
        public void PatternMismatch_ShowsTheFieldsOwnMessage()
        {
            var field = new DeclaredField { Name = "zip", Pattern = "CH-####", PatternMessage = "CH-1234 please" };
            var cut = RenderForm(Values(("zip", "8000")), field);

            Assert.IsFalse(TryInvariant(cut, out _));
            StringAssert.Contains(cut.Markup, "CH-1234 please");
        }

        [TestMethod]
        public void PatternMatch_Passes()
        {
            var field = new DeclaredField { Name = "zip", Pattern = "CH-####" };
            var cut = RenderForm(Values(("zip", "CH-8000")), field);

            Assert.IsTrue(TryInvariant(cut, out var result));
            Assert.AreEqual("CH-8000", result["zip"]);
        }

        [TestMethod]
        public void Pattern_IsCheckedAgainstTheInvariantValue()
        {
            var field = new DeclaredField { Name = "factor", Kind = DeclaredFieldKind.Number, Pattern = @"#\.#" };
            var cut = RenderForm(Values(("factor", 1.5m)), field);

            Assert.IsTrue(TryInvariant(cut, out _), "1.5 is written with a point in every culture.");
        }

        [TestMethod]
        public void TooLongText_IsRejectedWithTheLimit()
        {
            var field = new DeclaredField { Name = "name", MaxLength = 3 };
            var cut = RenderForm(Values(("name", "abcd")), field);

            Assert.IsFalse(TryInvariant(cut, out _));
            StringAssert.Contains(cut.Markup, "TOO-LONG 3");
        }

        [TestMethod]
        public void NumberOutsideItsRange_IsRejected()
        {
            var field = new DeclaredField { Name = "n", Kind = DeclaredFieldKind.Number, Min = 1, Max = 10 };

            Assert.IsFalse(TryInvariant(RenderForm(Values(("n", 0m)), field), out _));
            Assert.IsFalse(TryInvariant(RenderForm(Values(("n", 11m)), field), out _));
            Assert.IsTrue(TryInvariant(RenderForm(Values(("n", 10m)), field), out _), "The bounds themselves are allowed.");
        }

        [TestMethod]
        public void DateBound_ComparesOnlyTheDay()
        {
            var field = new DeclaredField
            {
                Name = "d", Kind = DeclaredFieldKind.Date, MinDate = new DateTime(2026, 12, 3, 14, 0, 0)
            };

            Assert.IsTrue(TryInvariant(RenderForm(Values(("d", new DateTime(2026, 12, 3))), field), out _),
                "The day of the bound is allowed, whatever its time.");
            Assert.IsFalse(TryInvariant(RenderForm(Values(("d", new DateTime(2026, 12, 2))), field), out _));
        }

        [TestMethod]
        public void UnreadableNumberWithoutRules_KeepsTheOldBehaviour()
        {
            var field = new DeclaredField { Name = "n", Kind = DeclaredFieldKind.Number };
            Assert.IsTrue(TryInvariant(RenderForm(Values(("n", "abc")), field), out _));
        }

        [TestMethod]
        [DataRow(DeclaredFieldKind.Email, "anna@example.ch", true)]
        [DataRow(DeclaredFieldKind.Email, "Anna <anna@example.ch>", false)]
        [DataRow(DeclaredFieldKind.Email, "anna", false)]
        [DataRow(DeclaredFieldKind.Phone, "+41 (0)44 123 45 67", true)]
        [DataRow(DeclaredFieldKind.Phone, "044/123.45-67", true)]
        [DataRow(DeclaredFieldKind.Phone, "12", false)]
        [DataRow(DeclaredFieldKind.Phone, "044 123 abc", false)]
        [DataRow(DeclaredFieldKind.Url, "https://example.ch/x", true)]
        [DataRow(DeclaredFieldKind.Url, "ftp://example.ch", false)]
        [DataRow(DeclaredFieldKind.Url, "example.ch", false)]
        public void FormatKinds_AreChecked(DeclaredFieldKind kind, string value, bool valid)
        {
            var field = new DeclaredField { Name = "f", Kind = kind };
            Assert.AreEqual(valid, TryInvariant(RenderForm(Values(("f", value)), field), out _), value);
        }

        [TestMethod]
        public void MultiChoice_TravelsAsAJsonListWithRawUmlauts()
        {
            var field = new DeclaredField
            {
                Name = "tags", Kind = DeclaredFieldKind.MultiChoice,
                Choices = [new DeclaredChoice { Value = "a" }, new DeclaredChoice { Value = "ä" }]
            };
            var cut = RenderForm(Values(("tags", "[\"a\",\"ä\"]")), field);

            Assert.IsTrue(TryInvariant(cut, out var invariant));
            Assert.AreEqual("[\"a\",\"ä\"]", invariant["tags"]);

            Dictionary<string, object?>? typed = null;
            cut.InvokeAsync(() => cut.Instance.TryGetResult(out typed)).GetAwaiter().GetResult();
            CollectionAssert.AreEqual(new[] { "a", "ä" }, ((IReadOnlyList<string>)typed!["tags"]!).ToArray());
        }

        [TestMethod]
        public void MultiChoice_TakesAFormerSingleValue()
        {
            var field = new DeclaredField { Name = "tags", Kind = DeclaredFieldKind.MultiChoice };
            var cut = RenderForm(Values(("tags", "a")), field);

            Assert.IsTrue(TryInvariant(cut, out var invariant));
            Assert.AreEqual("[\"a\"]", invariant["tags"]);
        }

        [TestMethod]
        public void RequiredMultiChoice_WithAnEmptyList_IsMissing()
        {
            var field = new DeclaredField { Name = "tags", Kind = DeclaredFieldKind.MultiChoice, Required = true };
            Assert.IsFalse(TryInvariant(RenderForm(Values(("tags", "[]")), field), out _));
        }

        [TestMethod]
        public void ColumnSpan_SetsTheWidthFromSm()
        {
            var cut = RenderForm(Values(),
                new DeclaredField { Name = "zip", ColumnSpan = 4 },
                new DeclaredField { Name = "plain" },
                new DeclaredField { Name = "wide", ColumnSpan = 99 });

            var items = cut.FindAll(".mud-grid-item");
            Assert.AreEqual(3, items.Count);
            StringAssert.Contains(items[0].ClassName, "mud-grid-item-sm-4");
            StringAssert.Contains(items[1].ClassName, "mud-grid-item-sm-6", "Without a span the old rule applies.");
            StringAssert.Contains(items[2].ClassName, "mud-grid-item-sm-12", "Out of range is set to the edge.");
        }

        /// <summary>Sammelt die Log-Eintraege, damit ein Test sie zaehlen kann.</summary>
        private sealed class ListLoggerProvider : ILoggerProvider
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
}
