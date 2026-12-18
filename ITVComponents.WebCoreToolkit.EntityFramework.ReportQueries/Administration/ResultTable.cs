using System.Collections;
using System.Reflection;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Administration
{
    /// <summary>
    /// Flattens query rows to a table for display: dictionaries (SQL rows, ExpandoObject) by their keys, objects by their public
    /// properties, scalar rows into one column "Value". Scalar values stay as they are; lists and objects become a short text,
    /// and a getter that fails (a lazy navigation after its context is gone) shows "(not loaded)"
    /// </summary>
    internal static class ResultTable
    {
        /// <summary>The column of rows that are scalar values</summary>
        internal const string ValueColumn = "Value";

        public static (List<string> Columns, List<IReadOnlyDictionary<string, object?>> Rows) From(IEnumerable<object> rows, ILogger logger)
        {
            var columns = new List<string>();
            var known = new HashSet<string>(StringComparer.Ordinal);
            var failedColumns = new HashSet<string>(StringComparer.Ordinal);
            var retVal = new List<IReadOnlyDictionary<string, object?>>();
            foreach (var row in rows)
            {
                var flat = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var (name, value) in Cells(row, failedColumns, logger))
                {
                    if (known.Add(name))
                    {
                        columns.Add(name);
                    }

                    flat[name] = value;
                }

                retVal.Add(flat);
            }

            return (columns, retVal);
        }

        private static IEnumerable<(string Name, object? Value)> Cells(object? row, HashSet<string> failedColumns, ILogger logger)
        {
            switch (row)
            {
                case null:
                    yield return (ValueColumn, null);
                    yield break;
                case IDictionary dictionary:
                    foreach (DictionaryEntry entry in dictionary)
                    {
                        yield return (Convert.ToString(entry.Key, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty, Display(entry.Value));
                    }

                    yield break;
                case IEnumerable<KeyValuePair<string, object?>> pairs:
                    foreach (var pair in pairs)
                    {
                        yield return (pair.Key, Display(pair.Value));
                    }

                    yield break;
            }

            if (IsScalar(row))
            {
                yield return (ValueColumn, row);
                yield break;
            }

            foreach (var property in row.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!property.CanRead || property.GetIndexParameters().Length != 0)
                {
                    continue;
                }

                object? value;
                try
                {
                    value = Display(property.GetValue(row));
                }
                catch (TargetInvocationException ex)
                {
                    // once per column, not once per row
                    if (failedColumns.Add(property.Name))
                    {
                        logger.LogDebug(ex.InnerException ?? ex, "Ad hoc result: the column {Column} could not be read.", property.Name);
                    }

                    value = "(not loaded)";
                }

                yield return (property.Name, value);
            }
        }

        private static object? Display(object? value)
        {
            if (value == null || IsScalar(value))
            {
                return value;
            }

            switch (value)
            {
                case byte[] bytes:
                    return $"({bytes.Length} bytes)";
                case ICollection collection:
                    return $"[{collection.Count}]";
                case IEnumerable:
                    return "[...]";
            }

            var type = value.GetType();
            var toString = type.GetMethod(nameof(ToString), Type.EmptyTypes);
            return toString != null && toString.DeclaringType != typeof(object) ? value.ToString() : $"{{{type.Name}}}";
        }

        private static bool IsScalar(object value)
        {
            return value is string or bool or char or Enum or DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan or Guid or decimal
                   || value.GetType().IsPrimitive;
        }
    }
}
