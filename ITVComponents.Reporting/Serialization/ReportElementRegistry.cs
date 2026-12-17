using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;

namespace ITVComponents.Reporting.Serialization
{
    /// <summary>
    /// The element kinds a markup may contain, and the JSON options that read and write them
    /// </summary>
    /// <remarks>
    /// <para>An element is written with <c>"kind": "&lt;name&gt;"</c>. Reading accepts only registered kinds: a markup cannot
    /// make the reader create any other type. Extensions register their elements (and so are switched on) per registry;
    /// a host that does not register an extension cannot read reports using it.</para>
    /// <para>The options are built on first use. Registering later builds them anew, so a kind registered after a markup
    /// was read is still known (System.Text.Json caches its type information per options instance).</para>
    /// </remarks>
    public sealed class ReportElementRegistry
    {
        private static readonly Type[] ElementInterfaces = { typeof(IDocumentElement), typeof(IFlowElement), typeof(IPositionedElement) };

        private readonly object sync = new();
        private readonly Dictionary<string, Type> kinds = new(StringComparer.Ordinal);
        private readonly Dictionary<Type, string> names = new();
        private JsonSerializerOptions options;

        /// <summary>
        /// Initializes a registry with the elements of this library
        /// </summary>
        public ReportElementRegistry() : this(true)
        {
        }

        /// <summary>
        /// Initializes a registry
        /// </summary>
        /// <param name="includeBuiltIn">whether to register the elements of this library</param>
        public ReportElementRegistry(bool includeBuiltIn)
        {
            if (includeBuiltIn)
            {
                Register<BandElement>("band");
                Register<LoopElement>("loop");
                Register<SwitchElement>("switch");
                Register<SectionElement>("section");
                Register<PageBreakElement>("pageBreak");
                Register<TextElement>("text");
                Register<ImageElement>("image");
                Register<LineElement>("line");
                Register<FrameElement>("frame");
                Register<AreaElement>("area");
            }
        }

        /// <summary>
        /// Gets the registered kinds and their types
        /// </summary>
        public IReadOnlyDictionary<string, Type> Kinds
        {
            get
            {
                lock (sync)
                {
                    return new Dictionary<string, Type>(kinds, StringComparer.Ordinal);
                }
            }
        }

        /// <summary>
        /// Registers an element type
        /// </summary>
        /// <typeparam name="T">the element type: a class with a public parameterless constructor</typeparam>
        /// <param name="kind">the name written as <c>kind</c>; stays fixed once reports use it</param>
        /// <returns>the registry, for chaining</returns>
        public ReportElementRegistry Register<T>(string kind) where T : class, IDocumentElement, new()
        {
            return Register(typeof(T), kind);
        }

        /// <summary>
        /// Registers an element type
        /// </summary>
        /// <param name="type">the element type: a class with a public parameterless constructor</param>
        /// <param name="kind">the name written as <c>kind</c>; stays fixed once reports use it</param>
        /// <returns>the registry, for chaining</returns>
        public ReportElementRegistry Register(Type type, string kind)
        {
            if (type == null)
            {
                throw new ArgumentNullException(nameof(type));
            }

            if (string.IsNullOrWhiteSpace(kind))
            {
                throw new ArgumentException("A kind needs a name.", nameof(kind));
            }

            if (!typeof(IDocumentElement).IsAssignableFrom(type) || type.IsAbstract || type.IsInterface || type.GetConstructor(Type.EmptyTypes) == null)
            {
                throw new ArgumentException($"{type.FullName} is no concrete report element with a public parameterless constructor.", nameof(type));
            }

            lock (sync)
            {
                if (kinds.TryGetValue(kind, out var existing))
                {
                    if (existing == type)
                    {
                        return this;
                    }

                    throw new InvalidOperationException($"The kind '{kind}' is already registered for {existing.FullName}.");
                }

                if (names.TryGetValue(type, out var existingName))
                {
                    throw new InvalidOperationException($"{type.FullName} is already registered as '{existingName}'.");
                }

                kinds.Add(kind, type);
                names.Add(type, kind);
                options = null;
            }

            return this;
        }

        /// <summary>
        /// Gets the kind an element type is registered with, or null
        /// </summary>
        public string KindOf(Type type)
        {
            lock (sync)
            {
                return names.TryGetValue(type, out var retVal) ? retVal : null;
            }
        }

        /// <summary>
        /// Gets the JSON options for markups of this registry
        /// </summary>
        public JsonSerializerOptions Options
        {
            get
            {
                lock (sync)
                {
                    return options ??= BuildOptions();
                }
            }
        }

        private JsonSerializerOptions BuildOptions()
        {
            var snapshot = kinds.ToArray();
            var resolver = new DefaultJsonTypeInfoResolver();
            resolver.Modifiers.Add(info => AddDerivedTypes(info, snapshot));
            var retVal = new JsonSerializerOptions
            {
                TypeInfoResolver = resolver,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                WriteIndented = true,
                AllowTrailingCommas = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                // hand-written markup need not start an element with its kind
                AllowOutOfOrderMetadataProperties = true
            };
            retVal.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
            retVal.MakeReadOnly();
            return retVal;
        }

        private static void AddDerivedTypes(JsonTypeInfo info, KeyValuePair<string, Type>[] registered)
        {
            if (info.Kind != JsonTypeInfoKind.Object)
            {
                return;
            }

            // the declared type of a property: one of the element interfaces or an (abstract) element base class
            bool isElementBase = Array.IndexOf(ElementInterfaces, info.Type) >= 0
                                 || typeof(IDocumentElement).IsAssignableFrom(info.Type) && info.Type.IsAbstract;
            if (!isElementBase)
            {
                return;
            }

            var polymorphism = new JsonPolymorphismOptions
            {
                TypeDiscriminatorPropertyName = "kind",
                UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization,
                IgnoreUnrecognizedTypeDiscriminators = false
            };
            foreach (var entry in registered)
            {
                if (info.Type.IsAssignableFrom(entry.Value))
                {
                    polymorphism.DerivedTypes.Add(new JsonDerivedType(entry.Value, entry.Key));
                }
            }

            if (polymorphism.DerivedTypes.Count != 0)
            {
                info.PolymorphismOptions = polymorphism;
            }
        }
    }
}
