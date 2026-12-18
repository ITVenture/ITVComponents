using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ITVComponents.WebCoreToolkit.ExtensionFields
{
    /// <summary>What is wrong with a definition. <see cref="None"/> = valid.</summary>
    /// <remarks>Numeric values are stable (MiniStore's former <c>CustomerFieldsProblem</c>); new ones are appended.</remarks>
    public enum ExtensionFieldsProblem
    {
        /// <summary>Valid.</summary>
        None,

        /// <summary>A field has no name.</summary>
        NameMissing,

        /// <summary>A name is not a letter followed by up to 39 letters, digits or <c>_</c>.</summary>
        NameInvalid,

        /// <summary>Two fields share a name (case-insensitive).</summary>
        NameDuplicate,

        /// <summary>A field of the definition in force is missing (fields are retired, never removed).</summary>
        FieldRemoved,

        /// <summary>A field of the definition in force changed its kind.</summary>
        KindChanged,

        /// <summary>A choice field without choices.</summary>
        ChoicesMissing,

        /// <summary>Two choices of a field share a value.</summary>
        ChoiceDuplicate,

        /// <summary>Min above Max, or a maximum length below 1.</summary>
        RangeInvalid,

        /// <summary>The pattern is no valid regular expression.</summary>
        PatternInvalid
    }

    /// <summary>The result of a check: the problem and the field it is about.</summary>
    /// <param name="Problem">the problem</param>
    /// <param name="FieldName">the field, when the problem is about one</param>
    public sealed record ExtensionFieldsCheck(ExtensionFieldsProblem Problem, string FieldName = null)
    {
        /// <summary>Valid.</summary>
        public static ExtensionFieldsCheck Ok { get; } = new(ExtensionFieldsProblem.None);

        /// <summary>Is the definition valid?</summary>
        public bool IsOk => Problem == ExtensionFieldsProblem.None;
    }

    /// <summary>Checks and normalizes definitions of extension fields.</summary>
    public static class ExtensionFieldsValidator
    {
        private static readonly Regex NamePattern = new("^[A-Za-z][A-Za-z0-9_]{0,39}$", RegexOptions.CultureInvariant);

        /// <summary>
        /// Is the name usable as a field name? It is a key in the JSON column and appears in generated SQL paths, so
        /// only a letter followed by up to 39 letters, digits or <c>_</c>.
        /// </summary>
        public static bool IsValidName(string name) => name != null && NamePattern.IsMatch(name);

        /// <summary>
        /// Checks a whole definition. <paramref name="previous"/> is the one in force so far: its fields must all still
        /// be there, with the same kind.
        /// </summary>
        public static ExtensionFieldsCheck Validate(ExtensionFieldsDefinition definition, ExtensionFieldsDefinition previous)
        {
            ArgumentNullException.ThrowIfNull(definition);

            var fields = definition.AllFields.ToList();
            foreach (var field in fields)
            {
                var others = fields.Where(f => !ReferenceEquals(f, field)).Select(f => f.Name);
                var check = ValidateField(field, others);
                if (!check.IsOk)
                {
                    return check;
                }
            }

            foreach (var old in previous?.AllFields ?? Enumerable.Empty<ExtensionField>())
            {
                var now = fields.FirstOrDefault(f => string.Equals(f.Name?.Trim(), old.Name, StringComparison.OrdinalIgnoreCase));
                if (now == null)
                {
                    return new ExtensionFieldsCheck(ExtensionFieldsProblem.FieldRemoved, old.Name);
                }

                if (now.Kind != old.Kind)
                {
                    return new ExtensionFieldsCheck(ExtensionFieldsProblem.KindChanged, old.Name);
                }
            }

            return ExtensionFieldsCheck.Ok;
        }

        /// <summary>Checks one field on its own and against the names of the others.</summary>
        public static ExtensionFieldsCheck ValidateField(ExtensionField field, IEnumerable<string> otherNames)
        {
            ArgumentNullException.ThrowIfNull(field);
            ArgumentNullException.ThrowIfNull(otherNames);

            var name = field.Name?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                return new ExtensionFieldsCheck(ExtensionFieldsProblem.NameMissing);
            }

            if (!IsValidName(name))
            {
                return new ExtensionFieldsCheck(ExtensionFieldsProblem.NameInvalid, name);
            }

            if (otherNames.Any(n => string.Equals(n?.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            {
                return new ExtensionFieldsCheck(ExtensionFieldsProblem.NameDuplicate, name);
            }

            if (ExtensionField.HasChoices(field.Kind))
            {
                var values = (field.Choices ?? new()).Select(c => c?.Value?.Trim()).Where(v => !string.IsNullOrEmpty(v)).ToList();
                if (values.Count == 0)
                {
                    return new ExtensionFieldsCheck(ExtensionFieldsProblem.ChoicesMissing, name);
                }

                if (values.Distinct(StringComparer.Ordinal).Count() != values.Count)
                {
                    return new ExtensionFieldsCheck(ExtensionFieldsProblem.ChoiceDuplicate, name);
                }
            }

            if (field.Kind == ExtensionFieldKind.Number && field.Min is { } min && field.Max is { } max && min > max)
            {
                return new ExtensionFieldsCheck(ExtensionFieldsProblem.RangeInvalid, name);
            }

            if (ExtensionField.IsTextLike(field.Kind) && field.MaxLength is <= 0)
            {
                return new ExtensionFieldsCheck(ExtensionFieldsProblem.RangeInvalid, name);
            }

            if (!string.IsNullOrWhiteSpace(field.Pattern)
                && !ExtensionFieldPattern.TryCreate(field.Pattern, field.PatternSyntax, out _, out _))
            {
                return new ExtensionFieldsCheck(ExtensionFieldsProblem.PatternInvalid, name);
            }

            return ExtensionFieldsCheck.Ok;
        }

        /// <summary>Trims names and texts, removes empty choices and choices of kinds without choices, drops null entries.</summary>
        public static void Normalize(ExtensionFieldsDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(definition);
            definition.Tabs = (definition.Tabs ?? new()).Where(t => t != null).ToList();
            foreach (var tab in definition.Tabs)
            {
                tab.Label = Clean(tab.Label);
                tab.Groups = (tab.Groups ?? new()).Where(g => g != null).ToList();
                foreach (var group in tab.Groups)
                {
                    group.Label = Clean(group.Label);
                    group.Fields = (group.Fields ?? new()).Where(f => f != null).ToList();
                }
            }

            foreach (var field in definition.AllFields)
            {
                field.Name = field.Name?.Trim() ?? string.Empty;
                field.Label = Clean(field.Label);
                field.HelpText = Clean(field.HelpText);
                field.Pattern = Clean(field.Pattern);
                field.PatternMessage = Clean(field.PatternMessage);
                field.Choices = ExtensionField.HasChoices(field.Kind)
                    ? (field.Choices ?? new())
                        .Where(c => !string.IsNullOrWhiteSpace(c?.Value))
                        .Select(c => new ExtensionFieldChoice { Value = c.Value.Trim(), Label = Clean(c.Label) })
                        .ToList()
                    : null;
            }
        }

        private static string Clean(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
