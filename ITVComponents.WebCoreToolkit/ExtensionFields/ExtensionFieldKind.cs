namespace ITVComponents.WebCoreToolkit.ExtensionFields
{
    /// <summary>
    /// The kind of an extension field. Names and numeric values equal those of <c>DeclaredFieldKind</c>
    /// (Blazor.MudBlazor), the input form casts one into the other. New kinds are appended there and here alike.
    /// </summary>
    /// <remarks>
    /// Stored by NAME in the definition JSON, the value of a field is stored as invariant text
    /// (see <see cref="ExtensionFieldValues"/>).
    /// </remarks>
    public enum ExtensionFieldKind
    {
        /// <summary>Single line text (default).</summary>
        Text,

        /// <summary>Multi line text.</summary>
        MultilineText,

        /// <summary>A number, stored invariant (<c>1234.5</c>).</summary>
        Number,

        /// <summary>Yes/no, stored as <c>true</c> / <c>false</c>.</summary>
        Boolean,

        /// <summary>A date, stored as <c>yyyy-MM-dd</c>.</summary>
        Date,

        /// <summary>One of the choices, stored as the choice's value.</summary>
        Choice,

        /// <summary>Date and time (wall clock), stored as <c>yyyy-MM-ddTHH:mm:ss</c>.</summary>
        DateTime,

        /// <summary>An e-mail address.</summary>
        Email,

        /// <summary>A phone number.</summary>
        Phone,

        /// <summary>An absolute http(s) address.</summary>
        Url,

        /// <summary>Several of the choices, stored as a JSON list in text (<c>["a","b"]</c>).</summary>
        MultiChoice
    }

    /// <summary>
    /// How <see cref="ExtensionField.Pattern"/> is read. Names and values equal <c>DeclaredFieldPatternSyntax</c>.
    /// </summary>
    public enum ExtensionFieldPatternSyntax
    {
        /// <summary>Wildcards for end users: <c>*</c>, <c>?</c>, <c>#</c> a digit, <c>@</c> a letter or digit, <c>\</c> escapes.</summary>
        Wildcard,

        /// <summary>A .NET regular expression.</summary>
        Regex
    }
}
