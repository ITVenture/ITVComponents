using System;
using System.Globalization;
using Color = System.Drawing.Color;
using FontStyle = ITVComponents.SimpleReporting.FontStyle;

namespace ITVComponents.Reporting.Model
{
    /// <summary>
    /// A font
    /// </summary>
    public sealed class FontSpec
    {
        /// <summary>Gets or sets the font family</summary>
        public string Family { get; set; } = "Arial";

        /// <summary>Gets or sets the size in points</summary>
        public float Size { get; set; } = 10;

        /// <summary>Gets or sets whether the font is bold</summary>
        public bool Bold { get; set; }

        /// <summary>Gets or sets whether the font is italic</summary>
        public bool Italic { get; set; }

        /// <summary>Gets or sets whether the text is underlined</summary>
        public bool Underline { get; set; }

        /// <summary>Gets or sets whether the text is struck out</summary>
        public bool Strikeout { get; set; }

        /// <summary>
        /// Gets the font style for SimpleReporting
        /// </summary>
        public FontStyle ToFontStyle()
        {
            return (Bold ? FontStyle.Bold : FontStyle.Regular)
                   | (Italic ? FontStyle.Italic : FontStyle.Regular)
                   | (Underline ? FontStyle.Underline : FontStyle.Regular)
                   | (Strikeout ? FontStyle.Strikeout : FontStyle.Regular);
        }

        /// <summary>
        /// Creates a copy
        /// </summary>
        public FontSpec Clone()
        {
            return (FontSpec)MemberwiseClone();
        }
    }

    /// <summary>Horizontal alignment of a text in its box</summary>
    public enum HorizontalTextAlignment
    {
        /// <summary>at the left edge</summary>
        Left,

        /// <summary>centered</summary>
        Center,

        /// <summary>at the right edge</summary>
        Right
    }

    /// <summary>Vertical alignment of a text in its box</summary>
    public enum VerticalTextAlignment
    {
        /// <summary>at the top</summary>
        Top,

        /// <summary>centered</summary>
        Middle,

        /// <summary>at the bottom</summary>
        Bottom
    }

    /// <summary>
    /// Reads the colors of the markup: <c>#RGB</c>, <c>#RRGGBB</c>, <c>#AARRGGBB</c> or a known name (<c>Red</c>)
    /// </summary>
    public static class ColorText
    {
        /// <summary>
        /// Parses a color; null or empty gives null
        /// </summary>
        /// <exception cref="FormatException">the text is no color</exception>
        public static Color? Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            return TryParse(text, out var retVal)
                ? retVal
                : throw new FormatException($"'{text.Trim()}' is no color (expected #RGB, #RRGGBB, #AARRGGBB or a color name).");
        }

        /// <summary>
        /// Parses a color without throwing
        /// </summary>
        /// <returns>whether the text is a color (null or empty is none)</returns>
        public static bool TryParse(string text, out Color color)
        {
            color = default;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            text = text.Trim();
            if (text[0] == '#')
            {
                var hex = text.Substring(1);
                if (hex.Length == 3)
                {
                    hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
                }

                if ((hex.Length == 6 || hex.Length == 8) && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
                {
                    color = hex.Length == 6 ? Color.FromArgb(unchecked((int)(0xFF000000 | value))) : Color.FromArgb(unchecked((int)value));
                    return true;
                }
            }
            else
            {
                var named = Color.FromName(text);
                if (named.IsKnownColor)
                {
                    color = named;
                    return true;
                }
            }

            return false;
        }
    }
}
