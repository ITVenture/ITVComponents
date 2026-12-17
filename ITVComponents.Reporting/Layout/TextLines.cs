using System.Collections.Generic;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Model;
using ITVComponents.SimpleReporting.Helpers;

namespace ITVComponents.Reporting.Layout
{
    /// <summary>
    /// Line breaking of the layout, on top of a <see cref="ITextMeasurer"/>
    /// </summary>
    public static class TextMeasurement
    {
        /// <summary>One typographic point in mm</summary>
        public const float PointToMm = 25.4F / 72F;

        /// <summary>
        /// Breaks a text into the lines that fit into a width: explicit line breaks are kept, lines break between words, a word
        /// wider than a line between its characters. The same breaking as SimpleReporting (<see cref="TextLayout"/>)
        /// </summary>
        /// <param name="measurer">the measurement</param>
        /// <param name="text">the text; page marks are measured as three digits</param>
        /// <param name="font">the font</param>
        /// <param name="maxWidth">the width in mm, 0 for no wrapping</param>
        /// <returns>the lines</returns>
        public static IList<string> WrapLines(this ITextMeasurer measurer, string text, FontSpec font, float maxWidth)
        {
            // page number and count are only known after the layout: they are measured as three digits
            return TextLayout.WrapLines(text ?? string.Empty, maxWidth > 0 ? maxWidth : 0,
                n => measurer.MeasureWidth(TextTemplate.FillPageNumbers(n, 999, 999), font));
        }

        /// <summary>
        /// Gets the distance of the lines: the given line height, else the font size times the line spacing, else the line
        /// height of the font
        /// </summary>
        /// <param name="measurer">the measurement</param>
        /// <param name="font">the font</param>
        /// <param name="lineHeight">a fixed distance in mm, 0 for none</param>
        /// <param name="lineSpacing">a multiple of the font size, null (or not above 0) for none</param>
        public static float LineStep(this ITextMeasurer measurer, FontSpec font, float lineHeight, float? lineSpacing = null)
        {
            if (lineHeight > 0)
            {
                return lineHeight;
            }

            return lineSpacing is > 0
                ? font.Size * PointToMm * lineSpacing.Value
                : measurer.LineHeight(font);
        }
    }

    /// <summary>
    /// Measures text without a font engine, from average character widths of a sans-serif font. For a preview where the
    /// output is not at hand: line breaks may differ slightly from those with the measurement of the output
    /// </summary>
    public sealed class ApproximateTextMeasurer : ITextMeasurer
    {
        /// <summary>
        /// Gets or sets the line height as a multiple of the font size
        /// </summary>
        public float LineSpacing { get; set; } = 1.15F;

        /// <inheritdoc />
        public float MeasureWidth(string line, FontSpec font) => LineWidth(line, font);

        /// <inheritdoc />
        public float LineHeight(FontSpec font) => font.Size * TextMeasurement.PointToMm * LineSpacing;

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

            return em * font.Size * TextMeasurement.PointToMm * (font.Bold ? 1.05F : 1F);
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
