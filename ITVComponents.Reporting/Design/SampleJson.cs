using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using ITVComponents.Logging;

namespace ITVComponents.Reporting.Design
{
    /// <summary>
    /// Writes loaded data as sample data: lists are cut to a few items, nested objects to a few levels, and properties whose
    /// getter fails (e.g. a lazy navigation after its context is gone) are left out. Dates become ISO texts, which the preview
    /// reads back as dates (<see cref="ReportPreview.FromJson"/>)
    /// </summary>
    public static class SampleJson
    {
        /// <summary>
        /// Converts data to JSON for the sample data
        /// </summary>
        /// <param name="value">the data</param>
        /// <param name="maxItems">the most items kept of a list</param>
        /// <param name="maxDepth">the most levels of nested objects and lists</param>
        public static JsonElement From(object value, int maxItems = 20, int maxDepth = 4)
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                Write(writer, value, maxItems, maxDepth, new HashSet<object>(ReferenceEqualityComparer.Instance));
            }

            using var document = JsonDocument.Parse(buffer.ToArray());
            return document.RootElement.Clone();
        }

        private static void Write(Utf8JsonWriter writer, object value, int maxItems, int depth, HashSet<object> path)
        {
            if (TryWriteScalar(writer, value))
            {
                return;
            }

            if (depth <= 0 || !path.Add(value))
            {
                // too deep, or an object that contains itself
                writer.WriteNullValue();
                return;
            }

            try
            {
                switch (value)
                {
                    case IDictionary dictionary:
                        writer.WriteStartObject();
                        foreach (DictionaryEntry entry in dictionary)
                        {
                            writer.WritePropertyName(Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty);
                            Write(writer, entry.Value, maxItems, depth - 1, path);
                        }

                        writer.WriteEndObject();
                        break;
                    case IEnumerable<KeyValuePair<string, object>> pairs:
                        // ExpandoObject and other generic dictionaries
                        writer.WriteStartObject();
                        foreach (var pair in pairs)
                        {
                            writer.WritePropertyName(pair.Key ?? string.Empty);
                            Write(writer, pair.Value, maxItems, depth - 1, path);
                        }

                        writer.WriteEndObject();
                        break;
                    case IEnumerable items:
                        writer.WriteStartArray();
                        foreach (var item in items.Cast<object>().Take(maxItems))
                        {
                            Write(writer, item, maxItems, depth - 1, path);
                        }

                        writer.WriteEndArray();
                        break;
                    default:
                        WriteObject(writer, value, maxItems, depth, path);
                        break;
                }
            }
            finally
            {
                path.Remove(value);
            }
        }

        private static void WriteObject(Utf8JsonWriter writer, object value, int maxItems, int depth, HashSet<object> path)
        {
            writer.WriteStartObject();
            foreach (var property in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!property.CanRead || property.GetIndexParameters().Length != 0)
                {
                    continue;
                }

                object propertyValue;
                try
                {
                    propertyValue = property.GetValue(value);
                }
                catch (TargetInvocationException ex)
                {
                    LogEnvironment.LogDebugEvent($"Sample data: {value.GetType().Name}.{property.Name} left out, its getter failed: {ex.InnerException?.Message ?? ex.Message}", LogSeverity.Report);
                    continue;
                }

                // nested objects and lists only while there are levels left: a scalar is always written
                if (depth <= 1 && !IsScalar(propertyValue))
                {
                    continue;
                }

                writer.WritePropertyName(property.Name);
                Write(writer, propertyValue, maxItems, depth - 1, path);
            }

            writer.WriteEndObject();
        }

        private static bool IsScalar(object value)
        {
            return value is null or string or bool or char or Enum or DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan or Guid
                   || value.GetType().IsPrimitive || value is decimal || value is byte[];
        }

        private static bool TryWriteScalar(Utf8JsonWriter writer, object value)
        {
            switch (value)
            {
                case null:
                case byte[]:
                    // binary data is no use in sample data
                    writer.WriteNullValue();
                    return true;
                case string text:
                    writer.WriteStringValue(text);
                    return true;
                case char character:
                    writer.WriteStringValue(character.ToString());
                    return true;
                case bool flag:
                    writer.WriteBooleanValue(flag);
                    return true;
                case Enum:
                    writer.WriteStringValue(value.ToString());
                    return true;
                case DateTime date:
                    writer.WriteStringValue(date.ToString("O", CultureInfo.InvariantCulture));
                    return true;
                case DateTimeOffset dateOffset:
                    writer.WriteStringValue(dateOffset.ToString("O", CultureInfo.InvariantCulture));
                    return true;
                case DateOnly day:
                    writer.WriteStringValue(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    return true;
                case TimeOnly time:
                    writer.WriteStringValue(time.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
                    return true;
                case TimeSpan span:
                    writer.WriteStringValue(span.ToString("c", CultureInfo.InvariantCulture));
                    return true;
                case Guid id:
                    writer.WriteStringValue(id);
                    return true;
                case decimal number:
                    writer.WriteNumberValue(number);
                    return true;
                case double number:
                    if (double.IsFinite(number))
                    {
                        writer.WriteNumberValue(number);
                    }
                    else
                    {
                        writer.WriteNullValue();
                    }

                    return true;
                case float number:
                    if (float.IsFinite(number))
                    {
                        writer.WriteNumberValue(number);
                    }
                    else
                    {
                        writer.WriteNullValue();
                    }

                    return true;
                case long or int or short or sbyte or byte or ushort or uint:
                    writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
                    return true;
                case ulong number:
                    writer.WriteNumberValue(number);
                    return true;
                default:
                    return false;
            }
        }
    }
}
