using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace ITVComponents.Reporting.Execution
{
    /// <summary>
    /// A minimal evaluator without code: a variable followed by members (<c>Order.Customer.Name</c>, <c>Loop.Number</c>),
    /// a literal (<c>true</c>, <c>false</c>, <c>null</c>, a number, <c>"text"</c>) or the negation of one of them
    /// (<c>!Loop.IsLast</c>)
    /// </summary>
    /// <remarks>
    /// Members are public properties and fields, or the keys of a dictionary. Nothing is called, so a report using only
    /// this evaluator cannot do anything but read.
    /// </remarks>
    public sealed class PathExpressionEvaluator : IExpressionEvaluator
    {
        /// <inheritdoc />
        public object Evaluate(string expression, ReportScope scope, ReportExecutionContext context)
        {
            var text = expression?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            if (text[0] == '!')
            {
                return !ReportExecutionContext.IsTrue(Evaluate(text.Substring(1), scope, context));
            }

            if (TryLiteral(text, out var literal))
            {
                return literal;
            }

            var parts = text.Split('.');
            if (!scope.TryGet(parts[0].Trim(), out var current))
            {
                throw new ReportExecutionException($"The variable '{parts[0].Trim()}' of the expression '{expression}' does not exist.");
            }

            for (int i = 1; i < parts.Length && current != null; i++)
            {
                current = Member(current, parts[i].Trim(), expression);
            }

            return current;
        }

        private static bool TryLiteral(string text, out object value)
        {
            switch (text)
            {
                case "null":
                    value = null;
                    return true;
                case "true":
                    value = true;
                    return true;
                case "false":
                    value = false;
                    return true;
            }

            if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
            {
                value = text.Substring(1, text.Length - 2).Replace("\\\"", "\"");
                return true;
            }

            if ((char.IsDigit(text[0]) || text[0] == '-') && decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
            {
                value = number;
                return true;
            }

            value = null;
            return false;
        }

        private static object Member(object target, string name, string expression)
        {
            if (target is IDictionary<string, object> dictionary)
            {
                return dictionary.TryGetValue(name, out var value)
                    ? value
                    : throw new ReportExecutionException($"'{name}' of the expression '{expression}' does not exist.");
            }

            if (target is IDictionary plain && plain.Contains(name))
            {
                return plain[name];
            }

            var type = target.GetType();
            var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property != null && property.GetIndexParameters().Length == 0)
            {
                return property.GetValue(target);
            }

            var field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field != null)
            {
                return field.GetValue(target);
            }

            throw new ReportExecutionException($"{type.Name} has no member '{name}' (expression '{expression}').");
        }
    }

    /// <summary>
    /// A report could not be executed: an expression failed, a data source did not deliver
    /// </summary>
    public class ReportExecutionException : Exception
    {
        /// <summary>
        /// Initializes a new instance
        /// </summary>
        public ReportExecutionException(string message) : base(message)
        {
        }

        /// <summary>
        /// Initializes a new instance
        /// </summary>
        public ReportExecutionException(string message, Exception inner) : base(message, inner)
        {
        }
    }
}
