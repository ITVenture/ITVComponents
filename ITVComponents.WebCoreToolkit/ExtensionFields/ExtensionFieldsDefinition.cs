using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ITVComponents.WebCoreToolkit.ExtensionFields
{
    /// <summary>
    /// The extension fields of one entity in one tenant: tabs, in them groups, in them fields. Stored as JSON in the
    /// tenant settings under the key of the entity's registration (<see cref="ExtensionFieldEntity.SettingsKey"/>),
    /// inheritable.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The JSON is part of the format: field names are the keys of the values in the entity's JSON column, enums are
    /// written by name. A field is never removed, only retired (<see cref="ExtensionField.Retired"/>), and name and kind
    /// of a stored field never change (<see cref="ExtensionFieldsValidator"/>).
    /// </para>
    /// <para>
    /// The shape equals MiniStore's former <c>CustomerFieldsDefinition</c>, so existing definitions are read unchanged.
    /// </para>
    /// </remarks>
    public sealed class ExtensionFieldsDefinition
    {
        private static readonly JsonSerializerOptions Json = new();

        /// <summary>The tabs of the editor.</summary>
        public List<ExtensionFieldTab> Tabs { get; set; } = new();

        /// <summary>All fields, retired ones included.</summary>
        [JsonIgnore]
        public IEnumerable<ExtensionField> AllFields => (Tabs ?? new()).Where(t => t != null)
            .SelectMany(t => t.Groups ?? new()).Where(g => g != null)
            .SelectMany(g => g.Fields ?? new()).Where(f => f != null);

        /// <summary>The field with the given name (case-insensitive), or null.</summary>
        public ExtensionField Find(string name)
            => AllFields.FirstOrDefault(f => string.Equals(f.Name, name, System.StringComparison.OrdinalIgnoreCase));

        /// <summary>A deep copy (through JSON), to edit without touching the original.</summary>
        public ExtensionFieldsDefinition Clone() => FromJson(ToJson()) ?? new ExtensionFieldsDefinition();

        /// <summary>The stored form.</summary>
        public string ToJson() => JsonSerializer.Serialize(this, Json);

        /// <summary>Reads the stored form; JSON <c>null</c> gives null.</summary>
        /// <exception cref="JsonException">the text is no such definition</exception>
        public static ExtensionFieldsDefinition FromJson(string json) => JsonSerializer.Deserialize<ExtensionFieldsDefinition>(json, Json);
    }

    /// <summary>A tab of the editor.</summary>
    public sealed class ExtensionFieldTab
    {
        /// <summary>Plain text or culture JSON (<c>{"de":"Vorlieben","Default":"Preferences"}</c>).</summary>
        public string Label { get; set; }

        /// <summary>The groups on this tab.</summary>
        public List<ExtensionFieldGroup> Groups { get; set; } = new();
    }

    /// <summary>A frame on a tab. Without label it has no title.</summary>
    public sealed class ExtensionFieldGroup
    {
        /// <summary>Plain text or culture JSON.</summary>
        public string Label { get; set; }

        /// <summary>The fields of this group.</summary>
        public List<ExtensionField> Fields { get; set; } = new();
    }

    /// <summary>A field.</summary>
    public sealed class ExtensionField
    {
        /// <summary>The key of the value. Fixed once the field is stored.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Plain text or culture JSON; empty = <see cref="Name"/>.</summary>
        public string Label { get; set; }

        /// <summary>Fixed once the field is stored: a value "blue" never becomes a number.</summary>
        [JsonConverter(typeof(JsonStringEnumConverter<ExtensionFieldKind>))]
        public ExtensionFieldKind Kind { get; set; } = ExtensionFieldKind.Text;

        /// <summary>A value is required in the form.</summary>
        public bool Required { get; set; }

        /// <summary>Retired: no longer in the form, stored values stay (and stay queryable).</summary>
        public bool Retired { get; set; }

        /// <summary>Plain text or culture JSON.</summary>
        public string HelpText { get; set; }

        /// <summary>The choices of <see cref="ExtensionFieldKind.Choice"/> and <see cref="ExtensionFieldKind.MultiChoice"/>.</summary>
        public List<ExtensionFieldChoice> Choices { get; set; }

        /// <summary>Columns of the form grid (of 12).</summary>
        public int? ColumnSpan { get; set; }

        /// <summary>Maximum length of a text-like field.</summary>
        public int? MaxLength { get; set; }

        /// <summary>Lower bound of a number.</summary>
        public decimal? Min { get; set; }

        /// <summary>Upper bound of a number.</summary>
        public decimal? Max { get; set; }

        /// <summary>The pattern the value must match, read according to <see cref="PatternSyntax"/>.</summary>
        public string Pattern { get; set; }

        /// <summary>How <see cref="Pattern"/> is read.</summary>
        [JsonConverter(typeof(JsonStringEnumConverter<ExtensionFieldPatternSyntax>))]
        public ExtensionFieldPatternSyntax PatternSyntax { get; set; } = ExtensionFieldPatternSyntax.Wildcard;

        /// <summary>Plain text or culture JSON, shown when the pattern does not match.</summary>
        public string PatternMessage { get; set; }

        /// <summary>Does the kind have a list of choices?</summary>
        public static bool HasChoices(ExtensionFieldKind kind) => kind is ExtensionFieldKind.Choice or ExtensionFieldKind.MultiChoice;

        /// <summary>Is the kind a text field (length and pattern make sense)?</summary>
        public static bool IsTextLike(ExtensionFieldKind kind) => kind is ExtensionFieldKind.Text or ExtensionFieldKind.MultilineText
            or ExtensionFieldKind.Email or ExtensionFieldKind.Phone or ExtensionFieldKind.Url;
    }

    /// <summary>A choice. <see cref="Value"/> is what is stored.</summary>
    public sealed class ExtensionFieldChoice
    {
        /// <summary>The stored value.</summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>Plain text or culture JSON; empty = <see cref="Value"/>.</summary>
        public string Label { get; set; }
    }

    /// <summary>A definition and the tenant it is stored at.</summary>
    /// <param name="Definition">the definition</param>
    /// <param name="TenantId">the id of the tenant that holds it</param>
    /// <param name="TenantName">its name (may be null when the tenant tree does not know it)</param>
    public sealed record ExtensionFieldsSource(ExtensionFieldsDefinition Definition, int TenantId, string TenantName);

    /// <summary>What an editor needs: the own definition or, without one, the inherited one.</summary>
    /// <param name="TenantId">the current tenant</param>
    /// <param name="Own">the definition stored at that tenant, or null</param>
    /// <param name="Inherited">without own: the one of an ancestor that applies, or null</param>
    public sealed record ExtensionFieldsEditState(int TenantId, ExtensionFieldsDefinition Own, ExtensionFieldsSource Inherited);
}
