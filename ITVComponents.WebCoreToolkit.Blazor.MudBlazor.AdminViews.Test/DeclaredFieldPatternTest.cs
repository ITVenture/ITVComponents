using System.Text.RegularExpressions;
using ITVComponents.WebCoreToolkit.Blazor.SharedComponents;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test
{
    /// <summary>
    /// Die Platzhalter-Schreibweise der Feldmuster und der Rahmen um regulaere Ausdruecke.
    /// </summary>
    [TestClass]
    public class DeclaredFieldPatternTest
    {
        private static bool Wildcard(string pattern, string value)
            => DeclaredFieldPattern.IsMatch(DeclaredFieldPattern.Create(pattern, DeclaredFieldPatternSyntax.Wildcard), value);

        private static bool RegexMatch(string pattern, string value)
            => DeclaredFieldPattern.IsMatch(DeclaredFieldPattern.Create(pattern, DeclaredFieldPatternSyntax.Regex), value);

        [TestMethod]
        public void Hash_IsExactlyOneDigit_AndConsecutiveHashesCount()
        {
            Assert.IsTrue(Wildcard("CH-####", "CH-8000"));
            Assert.IsFalse(Wildcard("CH-####", "CH-800"), "Four placeholders mean four digits, not two literal ones.");
            Assert.IsFalse(Wildcard("CH-####", "CH-80000"), "The whole value must match.");
            Assert.IsFalse(Wildcard("CH-####", "CH-80a0"));
        }

        [TestMethod]
        public void Literals_IgnoreCase()
            => Assert.IsTrue(Wildcard("CH-####", "ch-8000"));

        [TestMethod]
        public void At_IsALetterOrDigit_IncludingUmlauts()
        {
            Assert.IsTrue(Wildcard("@@@@@@", "Zürich"));
            Assert.IsTrue(Wildcard("@@@@@@", "Zürich"), "A decomposed umlaut is one character after normalization.");
            Assert.IsTrue(Wildcard("@@", "a1"));
            Assert.IsFalse(Wildcard("@@", "a-"));
        }

        [TestMethod]
        public void QuestionMark_IsExactlyOneCharacter_StarIsAnyNumber()
        {
            Assert.IsTrue(Wildcard("a?c", "abc"));
            Assert.IsFalse(Wildcard("a?c", "ac"));
            Assert.IsTrue(Wildcard("a*c", "ac"));
            Assert.IsTrue(Wildcard("a*c", "ab\nbc"), "Multiline text must be matchable by a star.");
        }

        [TestMethod]
        public void Backslash_MakesTheNextCharacterLiteral()
        {
            Assert.IsTrue(Wildcard(@"\#", "#"));
            Assert.IsFalse(Wildcard(@"\#", "1"));
            Assert.IsTrue(Wildcard(@"\*", "*"));
            Assert.IsFalse(Wildcard(@"\*", "x"));
            Assert.IsTrue(Wildcard(@"a\\b", @"a\b"));
            Assert.IsTrue(Wildcard(@"a\", @"a\"), "A trailing backslash stands for itself.");
        }

        [TestMethod]
        public void RegexCharacters_AreLiteralInAWildcard()
        {
            Assert.IsTrue(Wildcard("a.b", "a.b"));
            Assert.IsFalse(Wildcard("a.b", "axb"));
            Assert.IsTrue(Wildcard("(#)", "(1)"));
        }

        [TestMethod]
        public void ConsecutiveStars_ActLikeOne()
            => Assert.AreEqual(DeclaredFieldPattern.WildcardToRegex("a*b"), DeclaredFieldPattern.WildcardToRegex("a***b"));

        [TestMethod]
        public void Regex_MustMatchTheWholeValue()
        {
            Assert.IsTrue(RegexMatch(@"\d+", "123"));
            Assert.IsFalse(RegexMatch(@"\d+", "a123"));
            Assert.IsTrue(RegexMatch(@"^\d+$", "123"), "Anchors of the author do no harm.");
            Assert.IsTrue(RegexMatch("a|b", "b"), "An alternation applies to the whole value.");
            Assert.IsFalse(RegexMatch("a|b", "ab"));
        }

        [TestMethod]
        public void InvalidRegex_IsReportedWithAReason()
        {
            Assert.IsFalse(DeclaredFieldPattern.TryCreate("(", DeclaredFieldPatternSyntax.Regex, out Regex? regex, out string? error));
            Assert.IsNull(regex);
            Assert.IsFalse(string.IsNullOrEmpty(error));
        }

        [TestMethod]
        public void UnbalancedRegex_IsNotRepairedByTheAnchors()
            => Assert.IsFalse(DeclaredFieldPattern.TryCreate("a)(b", DeclaredFieldPatternSyntax.Regex, out _, out _),
                "Wrapped in (?:...) the pattern would become valid and mean something else.");

        [TestMethod]
        public void AWildcard_IsNeverInvalid()
            => Assert.IsTrue(DeclaredFieldPattern.TryCreate("([{*?#@\\", DeclaredFieldPatternSyntax.Wildcard, out _, out _));
    }
}
