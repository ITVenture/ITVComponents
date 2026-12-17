using System;
using System.Collections.Generic;
using System.Linq;
using ITVComponents.Reporting.Model;
using ITVComponents.SimpleReporting.Helpers;

namespace ITVComponents.Reporting.Layout
{
    /// <summary>
    /// A text measurement that can also tell where it breaks the lines (for outputs that draw line by line, e.g. the preview)
    /// </summary>
    public interface ITextLineBreaker
    {
        /// <summary>
        /// Breaks a text into the lines it is drawn in
        /// </summary>
        /// <param name="text">the text</param>
        /// <param name="font">the font</param>
        /// <param name="maxWidth">the width of the box in mm, 0 for no wrapping (explicit line breaks only)</param>
        /// <returns>the lines</returns>
        IList<string> WrapLines(string text, FontSpec font, float maxWidth);
    }

    /// <summary>
    /// Measures text without a font engine, from average character widths of a sans-serif font. For a preview where the
    /// output is not at hand: line breaks may differ slightly from the printed output
    /// </summary>
    public sealed class ApproximateTextMeasurer : ITextMeasurer, ITextLineBreaker
    {
        /// <summary>One typographic point in mm</summary>
        public const float PointToMm = 25.4F / 72F;

        /// <summary>
        /// Gets or sets the line height as a multiple of the font size
        /// </summary>
        public float LineSpacing { get; set; } = 1.15F;

        /// <inheritdoc />
        public (float Width, float Height) Measure(string text, FontSpec font, float maxWidth, float lineHeight)
        {
            if (string.IsNullOrEmpty(text))
            {
                return (0, 0);
            }

            var lines = WrapLines(text, font, maxWidth);
            float width = lines.Count == 0 ? 0 : lines.Max(n => LineWidth(n, font));
            float line = lineHeight > 0 ? lineHeight : font.Size * PointToMm * LineSpacing;
            return (width, lines.Count * line);
        }

        /// <inheritdoc />
        public IList<string> WrapLines(string text, FontSpec font, float maxWidth)
        {
            return TextLayout.WrapLines(text ?? string.Empty, maxWidth > 0 ? maxWidth : 0, n => LineWidth(n, font));
        }

        /// <summary>
        /// Gets the width of a single line in mm
        /// </summary>
        public static float LineWidth(string text, FontSpec font)
        {
            float em = 0;
            foreach (var c in text ?? string.Empty)
            {
                em += CharWidth(c);
            }

            return em * font.Size * PointToMm * (font.Bold ? 1.05F : 1F);
        }

        private static float CharWidth(char c)
        {
            // em fractions close to Helvetica/Arial
            if (c == ' ')
            {
                return 0.278F;
            }

            if ("il.,:;'|!".IndexOf(c) >= 0)
            {
                return 0.25F;
            }

            if ("fjtrI()[]-/".IndexOf(c) >= 0)
            {
                return 0.333F;
            }

            if ("mwMW@%".IndexOf(c) >= 0)
            {
                return 0.86F;
            }

            if (char.IsDigit(c))
            {
                return 0.556F;
            }

            return char.IsUpper(c) ? 0.68F : 0.53F;
        }
    }
}
