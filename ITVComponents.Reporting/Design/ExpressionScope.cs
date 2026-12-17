using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;

namespace ITVComponents.Reporting.Design
{
    /// <summary>
    /// A variable an expression can start with
    /// </summary>
    /// <param name="Name">the name</param>
    /// <param name="Type">its type</param>
    /// <param name="Origin">where it comes from (parameter, sample data, loop, data source)</param>
    public sealed record ScopeVariable(string Name, DesignType Type, string Origin);

    /// <summary>
    /// Finds the variables visible at an element of a report, the way the execution sets them: the parameters (types of the
    /// host and the sample data), the loops around the element (item, <c>Loop</c>, <c>&lt;Item&gt;Loop</c>; the item only in the
    /// body) and the data sources executed before it in the same or an outer flow. Page header and footer run after the body and
    /// see its data sources
    /// </summary>
    public static class ExpressionScope
    {
        /// <summary>
        /// Gets the variables visible at an element
        /// </summary>
        /// <param name="report">the report</param>
        /// <param name="target">the element (or a part like a switch case) whose expressions are edited</param>
        /// <param name="parameterTypes">the parameters the host passes, with their types; null for none</param>
        /// <returns>the variables, an inner one hiding an outer one of the same name; only the parameters when the target is
        /// not part of the report</returns>
        public static IReadOnlyList<ScopeVariable> At(ReportDefinition report, object target, IReadOnlyDictionary<string, Type> parameterTypes = null)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            var root = new Frame(null);
            var sample = report.SampleData is { ValueKind: JsonValueKind.Object } data ? data : (JsonElement?)null;
            if (sample is { } sampleObject)
            {
                foreach (var property in sampleObject.EnumerateObject())
                {
                    root.Set(new ScopeVariable(property.Name, DesignType.FromJson(property.Value), "sample data"));
                }
            }

            foreach (var parameter in parameterTypes ?? new Dictionary<string, Type>())
            {
                root.Set(new ScopeVariable(parameter.Key, DesignType.FromClr(parameter.Value), "parameter"));
            }

            var walker = new Walker(target, sample);
            if (walker.Walk(report.Body, root) || walker.Walk(report.PageHeader, root) || walker.Walk(report.PageFooter, root))
            {
                return walker.Result;
            }

            return root.All();
        }

        /// <summary>
        /// Gets the type an expression gives in a scope (paths through members; literals; <c>!</c> gives a boolean)
        /// </summary>
        /// <returns>the type; <see cref="DesignType.Unknown"/> when it cannot be told</returns>
        public static DesignType TypeOf(string expression, IReadOnlyList<ScopeVariable> scope)
        {
            var text = expression?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return DesignType.Unknown;
            }

            if (text[0] == '!')
            {
                return DesignType.FromClr(typeof(bool));
            }

            if (text is "true" or "false")
            {
                return DesignType.FromClr(typeof(bool));
            }

            if (text[0] == '"')
            {
                return DesignType.FromClr(typeof(string));
            }

            if (char.IsDigit(text[0]) || text[0] == '-')
            {
                return DesignType.FromClr(typeof(decimal));
            }

            var parts = text.Split('.');
            var variable = scope?.FirstOrDefault(n => n.Name == parts[0].Trim());
            if (variable == null)
            {
                return DesignType.Unknown;
            }

            var current = variable.Type;
            for (int i = 1; i < parts.Length && current != null; i++)
            {
                current = current.Member(parts[i].Trim())?.Type;
            }

            return current ?? DesignType.Unknown;
        }

        private sealed class Frame
        {
            private readonly Frame parent;
            private readonly Dictionary<string, ScopeVariable> variables = new(StringComparer.Ordinal);

            public Frame(Frame parent)
            {
                this.parent = parent;
            }

            public Frame Child() => new(this);

            public void Set(ScopeVariable variable) => variables[variable.Name] = variable;

            public IReadOnlyList<ScopeVariable> All()
            {
                var retVal = new Dictionary<string, ScopeVariable>(StringComparer.Ordinal);
                for (var frame = this; frame != null; frame = frame.parent)
                {
                    foreach (var variable in frame.variables.Values)
                    {
                        retVal.TryAdd(variable.Name, variable);
                    }
                }

                return retVal.Values.OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        private sealed class Walker
        {
            private readonly object target;
            private readonly JsonElement? sample;

            public Walker(object target, JsonElement? sample)
            {
                this.target = target;
                this.sample = sample;
            }

            public IReadOnlyList<ScopeVariable> Result { get; private set; }

            public bool Walk(IEnumerable flow, Frame frame)
            {
                foreach (var item in flow ?? Array.Empty<object>())
                {
                    if (item == null)
                    {
                        continue;
                    }

                    if (ReferenceEquals(item, target))
                    {
                        Result = frame.All();
                        return true;
                    }

                    if (item is LoopElement loop)
                    {
                        if (WalkLoop(loop, frame))
                        {
                            return true;
                        }
                    }
                    else if (WalkParts(item, frame))
                    {
                        return true;
                    }

                    if (item is DataSourceElement source && !string.IsNullOrWhiteSpace(source.VariableName))
                    {
                        // set in the scope of the flow: the following elements see it
                        var name = source.VariableName.Trim();
                        frame.Set(new ScopeVariable(name, TypeOfSource(source, name), "data source"));
                    }
                }

                return false;
            }

            private bool WalkLoop(LoopElement loop, Frame frame)
            {
                var itemName = string.IsNullOrWhiteSpace(loop.ItemName) ? "Item" : loop.ItemName.Trim();
                var sourceType = TypeOf(loop.Source, frame.All());
                var itemType = sourceType.ItemType ?? (sourceType.Category == ValueCategory.Unknown ? DesignType.Unknown : sourceType);
                var loopInfo = DesignType.FromClr(typeof(LoopInfo));
                var outer = frame.Child();
                outer.Set(new ScopeVariable("Loop", loopInfo, "loop"));
                outer.Set(new ScopeVariable($"{itemName}Loop", loopInfo, "loop"));
                if (Walk(loop.Header, outer) || Walk(loop.Footer, outer) || Walk(loop.Empty, outer))
                {
                    return true;
                }

                var body = outer.Child();
                body.Set(new ScopeVariable(itemName, itemType, "loop item"));
                return Walk(loop.Body, body);
            }

            /// <summary>
            /// Elements that do not change the scope: their lists of elements and parts are walked in the same frame
            /// </summary>
            private bool WalkParts(object owner, Frame frame)
            {
                foreach (var slot in DesignReflection.SlotsOf(owner))
                {
                    // read without creating missing lists (the designer's Items would)
                    var items = slot.Property.GetValue(owner) as IEnumerable;
                    switch (slot.Kind)
                    {
                        case SlotKind.Flow:
                        case SlotKind.Positioned:
                        case SlotKind.Groups:
                            if (Walk(items, frame))
                            {
                                return true;
                            }

                            break;
                        case SlotKind.Items:
                            foreach (var part in items ?? Array.Empty<object>())
                            {
                                if (ReferenceEquals(part, target))
                                {
                                    Result = frame.All();
                                    return true;
                                }
                            }

                            break;
                    }
                }

                return false;
            }

            private DesignType TypeOfSource(DataSourceElement source, string name)
            {
                var type = source.GetDesignType();
                if (type != null)
                {
                    return DesignType.FromClr(type);
                }

                return sample is { } data && data.TryGetProperty(name, out var value) ? DesignType.FromJson(value) : DesignType.Unknown;
            }
        }
    }
}
