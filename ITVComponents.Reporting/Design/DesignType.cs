using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ITVComponents.Reporting.Design
{
    /// <summary>
    /// What kind of value an expression gives, for formats and conditions
    /// </summary>
    public enum ValueCategory
    {
        /// <summary>Not known</summary>
        Unknown,

        /// <summary>A text</summary>
        Text,

        /// <summary>A number</summary>
        Number,

        /// <summary>A date and/or time</summary>
        Date,

        /// <summary>true or false</summary>
        Boolean,

        /// <summary>Several items (a loop can run over it)</summary>
        Sequence,

        /// <summary>An object with members</summary>
        Object
    }

    /// <summary>
    /// The type of a value as the designer knows it: from a .NET type (host parameters, data sources) or from the shape of the
    /// sample data (JSON). Members are found on demand, so types that refer to each other are no problem
    /// </summary>
    public abstract class DesignType
    {
        private static readonly ConcurrentDictionary<Type, ClrDesignType> ClrTypes = new();

        /// <summary>Gets a type nothing is known about</summary>
        public static DesignType Unknown { get; } = new UnknownDesignType();

        /// <summary>Gets the name shown in the completion</summary>
        public abstract string Name { get; }

        /// <summary>Gets what kind of value it is</summary>
        public abstract ValueCategory Category { get; }

        /// <summary>Gets the members (empty when none are known)</summary>
        public abstract IReadOnlyList<DesignMember> Members { get; }

        /// <summary>Gets whether <see cref="Members"/> is complete, so that another member name is an error</summary>
        public abstract bool HasKnownMembers { get; }

        /// <summary>Gets the type of the items of a sequence, otherwise null</summary>
        public abstract DesignType ItemType { get; }

        /// <summary>
        /// Gets a member by name (exact, as the expressions find it), or null
        /// </summary>
        public DesignMember Member(string name) => Members.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.Ordinal));

        /// <summary>
        /// Gets the design type of a .NET type
        /// </summary>
        public static DesignType FromClr(Type type)
        {
            return type == null || type == typeof(object) ? Unknown : ClrTypes.GetOrAdd(type, t => new ClrDesignType(t));
        }

        /// <summary>
        /// Gets the design type of a sample value
        /// </summary>
        public static DesignType FromJson(JsonElement sample) => JsonDesignType.Of(new[] { sample });
    }

    /// <summary>
    /// A member of a <see cref="DesignType"/>
    /// </summary>
    /// <param name="Name">the name used in expressions</param>
    /// <param name="Type">its type</param>
    public sealed record DesignMember(string Name, DesignType Type);

    internal sealed class UnknownDesignType : DesignType
    {
        public override string Name => "unknown";

        public override ValueCategory Category => ValueCategory.Unknown;

        public override IReadOnlyList<DesignMember> Members => Array.Empty<DesignMember>();

        public override bool HasKnownMembers => false;

        public override DesignType ItemType => null;
    }

    internal sealed class ClrDesignType : DesignType
    {
        private readonly Type type;
        private IReadOnlyList<DesignMember> members;

        public ClrDesignType(Type type)
        {
            this.type = Nullable.GetUnderlyingType(type) ?? type;
        }

        public override string Name => FriendlyName(type);

        public override ValueCategory Category
        {
            get
            {
                if (type == typeof(string) || type == typeof(char) || type == typeof(Guid))
                {
                    return ValueCategory.Text;
                }

                if (type == typeof(bool))
                {
                    return ValueCategory.Boolean;
                }

                if (type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly) || type == typeof(TimeOnly) || type == typeof(TimeSpan))
                {
                    return ValueCategory.Date;
                }

                if (type.IsPrimitive || type == typeof(decimal) || type.IsEnum)
                {
                    return type.IsEnum ? ValueCategory.Text : ValueCategory.Number;
                }

                if (typeof(IDictionary).IsAssignableFrom(type) || type.GetInterfaces().Any(IsDictionary))
                {
                    return ValueCategory.Object;
                }

                return typeof(IEnumerable).IsAssignableFrom(type) ? ValueCategory.Sequence : ValueCategory.Object;
            }
        }

        public override IReadOnlyList<DesignMember> Members => members ??= FindMembers();

        // a dictionary is read by key: its members are not known from the type
        public override bool HasKnownMembers => !IsDictionaryType;

        public override DesignType ItemType
        {
            get
            {
                if (Category != ValueCategory.Sequence)
                {
                    return null;
                }

                if (type.IsArray)
                {
                    return FromClr(type.GetElementType());
                }

                var enumerable = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                    ? type
                    : type.GetInterfaces().FirstOrDefault(n => n.IsGenericType && n.GetGenericTypeDefinition() == typeof(IEnumerable<>));
                return FromClr(enumerable?.GetGenericArguments()[0]);
            }
        }

        private bool IsDictionaryType => typeof(IDictionary).IsAssignableFrom(type) || type.GetInterfaces().Any(IsDictionary) || IsDictionary(type);

        private static bool IsDictionary(Type candidate)
        {
            return candidate.IsGenericType && (candidate.GetGenericTypeDefinition() == typeof(IDictionary<,>) || candidate.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>));
        }

        private IReadOnlyList<DesignMember> FindMembers()
        {
            if (IsDictionaryType)
            {
                return Array.Empty<DesignMember>();
            }

            var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(n => n.GetIndexParameters().Length == 0 && n.GetMethod != null)
                .Select(n => new DesignMember(n.Name, FromClr(n.PropertyType)));
            var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Select(n => new DesignMember(n.Name, FromClr(n.FieldType)));
            return properties.Concat(fields).GroupBy(n => n.Name).Select(n => n.First()).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static string FriendlyName(Type type)
        {
            if (!type.IsGenericType)
            {
                return type.Name;
            }

            var name = type.Name;
            int tick = name.IndexOf('`');
            return $"{(tick < 0 ? name : name.Substring(0, tick))}<{string.Join(", ", type.GetGenericArguments().Select(FriendlyName))}>";
        }
    }

    internal sealed class JsonDesignType : DesignType
    {
        private static readonly Regex IsoDate = new(@"^\d{4}-\d{2}-\d{2}([T ]\d{2}:\d{2}.*)?$", RegexOptions.Compiled);
        private readonly JsonElement[] samples;
        private readonly ValueCategory category;
        private IReadOnlyList<DesignMember> members;
        private DesignType itemType;

        private JsonDesignType(JsonElement[] samples, ValueCategory category)
        {
            this.samples = samples;
            this.category = category;
        }

        /// <summary>
        /// Gets the type of the given samples (e.g. all items of an array): their members are united
        /// </summary>
        public static DesignType Of(IEnumerable<JsonElement> values)
        {
            var known = values.Where(n => n.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)).ToArray();
            if (known.Length == 0)
            {
                return Unknown;
            }

            var category = known[0].ValueKind switch
            {
                JsonValueKind.Object => ValueCategory.Object,
                JsonValueKind.Array => ValueCategory.Sequence,
                JsonValueKind.Number => ValueCategory.Number,
                JsonValueKind.True or JsonValueKind.False => ValueCategory.Boolean,
                JsonValueKind.String => known.All(n => n.ValueKind == JsonValueKind.String && IsoDate.IsMatch(n.GetString())) ? ValueCategory.Date : ValueCategory.Text,
                _ => ValueCategory.Unknown
            };
            return new JsonDesignType(known, category);
        }

        public override string Name => category switch
        {
            ValueCategory.Object => "object",
            ValueCategory.Sequence => $"list of {ItemType?.Name ?? "unknown"}",
            ValueCategory.Number => "number",
            ValueCategory.Boolean => "boolean",
            ValueCategory.Date => "date",
            ValueCategory.Text => "text",
            _ => "unknown"
        };

        public override ValueCategory Category => category;

        public override IReadOnlyList<DesignMember> Members => members ??= FindMembers();

        public override bool HasKnownMembers => category == ValueCategory.Object;

        public override DesignType ItemType => category == ValueCategory.Sequence
            ? itemType ??= Of(samples.Where(n => n.ValueKind == JsonValueKind.Array).SelectMany(n => n.EnumerateArray()))
            : null;

        private IReadOnlyList<DesignMember> FindMembers()
        {
            if (category != ValueCategory.Object)
            {
                return Array.Empty<DesignMember>();
            }

            return samples.Where(n => n.ValueKind == JsonValueKind.Object)
                .SelectMany(n => n.EnumerateObject())
                .GroupBy(n => n.Name, StringComparer.Ordinal)
                .Select(n => new DesignMember(n.Key, Of(n.Select(p => p.Value))))
                .ToList();
        }
    }
}
