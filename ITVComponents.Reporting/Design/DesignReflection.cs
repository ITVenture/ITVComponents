using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ITVComponents.Reporting.Model;

namespace ITVComponents.Reporting.Design
{
    /// <summary>
    /// What a list property of a report object holds
    /// </summary>
    public enum SlotKind
    {
        /// <summary>Flow elements (bands, loops, ...): edited in the outline</summary>
        Flow,

        /// <summary>Elements placed in a band: edited on the band canvas</summary>
        Positioned,

        /// <summary>Plain objects that contain flow elements themselves (the cases of a switch): edited in the outline</summary>
        Groups,

        /// <summary>Plain objects without elements (the layers of a report): edited in the property grid</summary>
        Items
    }

    /// <summary>
    /// A list property of a report object
    /// </summary>
    public sealed class DesignSlot
    {
        internal DesignSlot(object owner, PropertyInfo property, SlotKind kind, Type itemType)
        {
            Owner = owner;
            Property = property;
            Kind = kind;
            ItemType = itemType;
        }

        /// <summary>Gets the object the list belongs to</summary>
        public object Owner { get; }

        /// <summary>Gets the list property</summary>
        public PropertyInfo Property { get; }

        /// <summary>Gets the name of the list, for display</summary>
        public string Name => DesignReflection.DisplayName(Property.Name);

        /// <summary>Gets what the list holds</summary>
        public SlotKind Kind { get; }

        /// <summary>Gets the type of the items</summary>
        public Type ItemType { get; }

        /// <summary>
        /// Gets the list, creating it when it is null
        /// </summary>
        public IList Items
        {
            get
            {
                var retVal = (IList)Property.GetValue(Owner);
                if (retVal == null && Property.CanWrite)
                {
                    retVal = (IList)Activator.CreateInstance(Property.PropertyType);
                    Property.SetValue(Owner, retVal);
                }

                return retVal ?? Array.Empty<object>();
            }
        }
    }

    /// <summary>
    /// How a property is edited in the property grid
    /// </summary>
    public enum PropertyEditorKind
    {
        /// <summary>a text</summary>
        Text,

        /// <summary>a number (int, float, double, decimal, nullable or not)</summary>
        Number,

        /// <summary>a switch</summary>
        Boolean,

        /// <summary>one of the values of an enum</summary>
        Enum,

        /// <summary>binary data (an embedded image)</summary>
        Binary,

        /// <summary>a nested object, edited with its own properties</summary>
        Nested,

        /// <summary>a list of plain objects (<see cref="SlotKind.Items"/>)</summary>
        ItemList
    }

    /// <summary>
    /// A property shown in the property grid
    /// </summary>
    public sealed class DesignProperty
    {
        internal DesignProperty(PropertyInfo property, PropertyEditorKind editor)
        {
            Property = property;
            Editor = editor;
            ValueType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            IsNullable = !property.PropertyType.IsValueType || Nullable.GetUnderlyingType(property.PropertyType) != null;
        }

        /// <summary>Gets the property</summary>
        public PropertyInfo Property { get; }

        /// <summary>Gets the name, for display</summary>
        public string Name => DesignReflection.DisplayName(Property.Name);

        /// <summary>Gets how the property is edited</summary>
        public PropertyEditorKind Editor { get; }

        /// <summary>Gets the type of the value (without Nullable)</summary>
        public Type ValueType { get; }

        /// <summary>Gets whether the property can be empty</summary>
        public bool IsNullable { get; }

        /// <summary>Gets whether the property holds an expression or a text with placeholders</summary>
        public bool IsExpression => ExpressionKind != null;

        /// <summary>
        /// Gets how the text is read when it is an expression or a text with placeholders (<see cref="ReportExpressionAttribute"/>),
        /// otherwise null
        /// </summary>
        public ReportExpressionKind? ExpressionKind => Property.GetCustomAttribute<ReportExpressionAttribute>(true)?.Kind;

        /// <summary>
        /// Gets where the values of a text come from (<see cref="ReportChoicesAttribute"/>), otherwise null
        /// </summary>
        public ReportChoicesAttribute Choices => Property.GetCustomAttribute<ReportChoicesAttribute>(true);
    }

    /// <summary>
    /// Finds the lists and the editable properties of report objects, for any element type: extensions get a designer
    /// without writing one
    /// </summary>
    public static class DesignReflection
    {
        private static readonly ConcurrentDictionary<Type, (PropertyInfo Property, SlotKind Kind, Type ItemType)[]> Slots = new();
        private static readonly ConcurrentDictionary<Type, DesignProperty[]> Properties = new();

        /// <summary>
        /// Gets the lists of an object
        /// </summary>
        public static IEnumerable<DesignSlot> SlotsOf(object owner)
        {
            if (owner == null)
            {
                return Enumerable.Empty<DesignSlot>();
            }

            return Slots.GetOrAdd(owner.GetType(), FindSlots).Select(n => new DesignSlot(owner, n.Property, n.Kind, n.ItemType));
        }

        /// <summary>
        /// Gets the editable properties of an object, base class first
        /// </summary>
        public static IReadOnlyList<DesignProperty> PropertiesOf(Type type)
        {
            return Properties.GetOrAdd(type, FindProperties);
        }

        /// <summary>
        /// Gets whether objects of a type contain flow elements (directly or in groups)
        /// </summary>
        public static bool HasFlowSlots(Type type)
        {
            return Slots.GetOrAdd(type, FindSlots).Any(n => n.Kind is SlotKind.Flow or SlotKind.Groups);
        }

        /// <summary>
        /// Splits a property name into words: <c>VisibleWhen</c> becomes <c>Visible when</c>
        /// </summary>
        public static string DisplayName(string name)
        {
            var retVal = new System.Text.StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                if (i != 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
                {
                    retVal.Append(' ').Append(char.ToLowerInvariant(name[i]));
                }
                else
                {
                    retVal.Append(name[i]);
                }
            }

            return retVal.ToString();
        }

        private static IEnumerable<PropertyInfo> Editable(Type type)
        {
            int Depth(Type t)
            {
                int d = 0;
                for (var b = t; b != null; b = b.BaseType)
                {
                    d++;
                }

                return d;
            }

            return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(n => n.CanRead && n.GetIndexParameters().Length == 0 && n.GetMethod!.IsPublic)
                // [Browsable(false)] hides a property from the designer
                .Where(n => n.GetCustomAttribute<System.ComponentModel.BrowsableAttribute>()?.Browsable != false)
                .OrderBy(n => Depth(n.DeclaringType))
                .ThenBy(n => n.MetadataToken);
        }

        private static (PropertyInfo, SlotKind, Type)[] FindSlots(Type type)
        {
            var retVal = new List<(PropertyInfo, SlotKind, Type)>();
            foreach (var property in Editable(type))
            {
                var itemType = ListItemType(property.PropertyType);
                if (itemType == null)
                {
                    continue;
                }

                if (typeof(IFlowElement).IsAssignableFrom(itemType))
                {
                    retVal.Add((property, SlotKind.Flow, itemType));
                }
                else if (typeof(IPositionedElement).IsAssignableFrom(itemType))
                {
                    retVal.Add((property, SlotKind.Positioned, itemType));
                }
                else if (IsPlainObject(itemType))
                {
                    retVal.Add((property, HasFlowSlots(itemType) ? SlotKind.Groups : SlotKind.Items, itemType));
                }
            }

            return retVal.ToArray();
        }

        private static DesignProperty[] FindProperties(Type type)
        {
            var retVal = new List<DesignProperty>();
            foreach (var property in Editable(type))
            {
                var propertyType = property.PropertyType;
                var valueType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
                var itemType = ListItemType(propertyType);
                if (itemType != null)
                {
                    // element lists and groups are edited in the outline
                    if (IsPlainObject(itemType) && !typeof(IDocumentElement).IsAssignableFrom(itemType) && !HasFlowSlots(itemType) && property.CanWrite)
                    {
                        retVal.Add(new DesignProperty(property, PropertyEditorKind.ItemList));
                    }

                    continue;
                }

                if (!property.CanWrite || !property.SetMethod!.IsPublic)
                {
                    continue;
                }

                if (valueType == typeof(string))
                {
                    retVal.Add(new DesignProperty(property, PropertyEditorKind.Text));
                }
                else if (valueType == typeof(bool))
                {
                    retVal.Add(new DesignProperty(property, PropertyEditorKind.Boolean));
                }
                else if (valueType.IsEnum)
                {
                    retVal.Add(new DesignProperty(property, PropertyEditorKind.Enum));
                }
                else if (valueType == typeof(int) || valueType == typeof(long) || valueType == typeof(float) || valueType == typeof(double) || valueType == typeof(decimal))
                {
                    retVal.Add(new DesignProperty(property, PropertyEditorKind.Number));
                }
                else if (valueType == typeof(byte[]))
                {
                    retVal.Add(new DesignProperty(property, PropertyEditorKind.Binary));
                }
                else if (IsPlainObject(valueType) && !typeof(IDocumentElement).IsAssignableFrom(valueType))
                {
                    retVal.Add(new DesignProperty(property, PropertyEditorKind.Nested));
                }
            }

            return retVal.ToArray();
        }

        private static bool IsPlainObject(Type type)
        {
            return type.IsClass && type != typeof(string) && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null;
        }

        private static Type ListItemType(Type type)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                return type.GetGenericArguments()[0];
            }

            return null;
        }
    }
}
