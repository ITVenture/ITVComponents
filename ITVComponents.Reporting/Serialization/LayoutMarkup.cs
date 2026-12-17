using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ITVComponents.Reporting.Layout;
using ITVComponents.Reporting.Model;
using Color = System.Drawing.Color;

namespace ITVComponents.Reporting.Serialization
{
    /// <summary>
    /// Writes and reads laid out documents (<see cref="LayoutDocument"/>) as JSON: the finished document with every position,
    /// line and image, to be stored, sent elsewhere and drawn later (<see cref="Output.SimpleReportingOutput.Render"/>)
    /// without executing the report again
    /// </summary>
    /// <remarks>
    /// <para>Every primitive is written with <c>"kind"</c>. Built in: <c>text</c>, <c>image</c>, <c>line</c>, <c>frame</c>.
    /// An extension registers its own primitives with <see cref="Register{T}"/>; reading accepts only registered kinds.</para>
    /// <para>Colors are written as <c>#RRGGBB</c> or <c>#AARRGGBB</c>. A document of a newer
    /// <see cref="LayoutDocument.FormatVersion"/> is rejected.</para>
    /// </remarks>
    public sealed class LayoutMarkup
    {
        private readonly object sync = new();
        private readonly Dictionary<string, Type> kinds = new(StringComparer.Ordinal);
        private readonly Dictionary<Type, string> names = new();
        private JsonSerializerOptions options;

        /// <summary>
        /// Initializes a new instance with the built-in primitives
        /// </summary>
        public LayoutMarkup()
        {
            Register<TextPrimitive>("text");
            Register<ImagePrimitive>("image");
            Register<LinePrimitive>("line");
            Register<FramePrimitive>("frame");
        }

        /// <summary>
        /// Registers a primitive type
        /// </summary>
        /// <typeparam name="T">the type</typeparam>
        /// <param name="kind">the name written as <c>kind</c>; stays fixed once documents are stored</param>
        /// <returns>this instance</returns>
        /// <exception cref="InvalidOperationException">the kind or the type is already registered otherwise</exception>
        public LayoutMarkup Register<T>(string kind) where T : LayoutPrimitive, new()
        {
            if (string.IsNullOrWhiteSpace(kind))
            {
                throw new ArgumentException("A kind needs a name.", nameof(kind));
            }

            lock (sync)
            {
                if (kinds.TryGetValue(kind, out var existing))
                {
                    if (existing == typeof(T))
                    {
                        return this;
                    }

                    throw new InvalidOperationException($"The kind '{kind}' is already registered for {existing.FullName}.");
                }

                if (names.TryGetValue(typeof(T), out var name))
                {
                    throw new InvalidOperationException($"{typeof(T).FullName} is already registered as '{name}'.");
                }

                kinds.Add(kind, typeof(T));
                names.Add(typeof(T), kind);
                options = null;
            }

            return this;
        }

        /// <summary>
        /// Gets the JSON options of this instance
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

        /// <summary>
        /// Writes a laid out document
        /// </summary>
        /// <exception cref="ReportMarkupException">it contains a primitive whose kind is not registered</exception>
        public string Write(LayoutDocument document)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            try
            {
                return JsonSerializer.Serialize(document, Options);
            }
            catch (NotSupportedException ex)
            {
                throw new ReportMarkupException($"The document contains a primitive whose kind is not registered: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Reads a laid out document
        /// </summary>
        /// <exception cref="ReportMarkupException">the text is no document of a format this version reads</exception>
        public LayoutDocument Read(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ReportMarkupException("The document is empty.");
            }

            LayoutDocument retVal;
            try
            {
                retVal = JsonSerializer.Deserialize<LayoutDocument>(json, Options);
            }
            catch (JsonException ex)
            {
                throw new ReportMarkupException($"The document could not be read: {ex.Message}", ex);
            }
            catch (NotSupportedException ex)
            {
                throw new ReportMarkupException($"The document could not be read: {ex.Message}", ex);
            }

            if (retVal == null)
            {
                throw new ReportMarkupException("The text contains no document.");
            }

            if (retVal.FormatVersion > LayoutDocument.CurrentFormatVersion)
            {
                throw new ReportMarkupException($"The document has format version {retVal.FormatVersion}; this version reads up to {LayoutDocument.CurrentFormatVersion}.");
            }

            // lists left out in a hand-written document are empty, not null
            retVal.Pages ??= new List<LayoutPage>();
            retVal.Layers ??= new List<LayerDefinition>();
            retVal.Warnings ??= new List<string>();
            retVal.Areas ??= new List<LayoutArea>();
            foreach (var page in retVal.Pages)
            {
                page.Primitives = page.Primitives?.Where(n => n != null).ToList() ?? new List<LayoutPrimitive>();
            }

            return retVal;
        }

        private JsonSerializerOptions BuildOptions()
        {
            var snapshot = kinds.ToArray();
            var resolver = new DefaultJsonTypeInfoResolver();
            resolver.Modifiers.Add(info =>
            {
                if (info.Type != typeof(LayoutPrimitive))
                {
                    return;
                }

                var polymorphism = new JsonPolymorphismOptions
                {
                    TypeDiscriminatorPropertyName = "kind",
                    UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization,
                    IgnoreUnrecognizedTypeDiscriminators = false
                };
                foreach (var entry in snapshot)
                {
                    polymorphism.DerivedTypes.Add(new JsonDerivedType(entry.Value, entry.Key));
                }

                info.PolymorphismOptions = polymorphism;
            });
            var retVal = new JsonSerializerOptions
            {
                TypeInfoResolver = resolver,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                AllowTrailingCommas = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowOutOfOrderMetadataProperties = true
            };
            retVal.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
            retVal.Converters.Add(new ColorJsonConverter());
            retVal.MakeReadOnly();
            return retVal;
        }
    }

    /// <summary>
    /// Writes a color as <c>#RRGGBB</c> (opaque) or <c>#AARRGGBB</c>, reads also names and <c>#RGB</c>
    /// </summary>
    public sealed class ColorJsonConverter : JsonConverter<Color>
    {
        /// <inheritdoc />
        public override Color Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.TokenType == JsonTokenType.String
                ? reader.GetString()
                : throw new JsonException($"A color is written as text, not as {reader.TokenType}.");
            return ColorText.TryParse(text, out var retVal)
                ? retVal
                : throw new JsonException($"'{text}' is no color (expected #RGB, #RRGGBB, #AARRGGBB or a color name).");
        }

        /// <inheritdoc />
        public override void Write(Utf8JsonWriter writer, Color value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.A == 255
                ? $"#{value.R:X2}{value.G:X2}{value.B:X2}"
                : $"#{value.A:X2}{value.R:X2}{value.G:X2}{value.B:X2}");
        }
    }
}
