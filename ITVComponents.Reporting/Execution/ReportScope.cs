using System;
using System.Collections.Generic;
using System.Linq;

namespace ITVComponents.Reporting.Execution
{
    /// <summary>
    /// The variables visible at one point of the report: the parameters of the report, the current item of every enclosing
    /// loop, the data of data sources. A child scope sees the variables of its parents and may hide them
    /// </summary>
    public sealed class ReportScope
    {
        private readonly ReportScope parent;
        private readonly Dictionary<string, object> values = new(StringComparer.Ordinal);

        /// <summary>
        /// Initializes a new root scope
        /// </summary>
        /// <param name="initialValues">the initial variables, e.g. the report parameters. May be null</param>
        public ReportScope(IEnumerable<KeyValuePair<string, object>> initialValues = null) : this(null, initialValues)
        {
        }

        private ReportScope(ReportScope parent, IEnumerable<KeyValuePair<string, object>> initialValues)
        {
            this.parent = parent;
            if (initialValues != null)
            {
                foreach (var value in initialValues)
                {
                    values[value.Key] = value.Value;
                }
            }
        }

        /// <summary>
        /// Gets the names of all variables visible in this scope
        /// </summary>
        public IEnumerable<string> Names => (parent?.Names ?? Enumerable.Empty<string>()).Concat(values.Keys).Distinct(StringComparer.Ordinal);

        /// <summary>
        /// Creates a scope that sees this one
        /// </summary>
        public ReportScope CreateChild()
        {
            return new ReportScope(this, null);
        }

        /// <summary>
        /// Sets a variable of this scope (hiding one of the same name in a parent)
        /// </summary>
        public void Set(string name, object value)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("A variable needs a name.", nameof(name));
            }

            values[name] = value;
        }

        /// <summary>
        /// Gets a variable of this scope or of a parent
        /// </summary>
        /// <returns>whether the variable exists (its value may be null)</returns>
        public bool TryGet(string name, out object value)
        {
            for (var scope = this; scope != null; scope = scope.parent)
            {
                if (scope.values.TryGetValue(name, out value))
                {
                    return true;
                }
            }

            value = null;
            return false;
        }
    }

    /// <summary>
    /// Where a loop is: available as variable <c>Loop</c> (the innermost loop) and <c>&lt;ItemName&gt;Loop</c> (a loop by name)
    /// </summary>
    public sealed class LoopInfo
    {
        internal LoopInfo(IReadOnlyList<object> items, int index)
        {
            Items = items;
            Index = index;
        }

        /// <summary>Gets all items of the loop, e.g. for sums in its footer</summary>
        public IReadOnlyList<object> Items { get; }

        /// <summary>Gets the number of items</summary>
        public int Count => Items.Count;

        /// <summary>Gets the 0-based index of the current item; -1 in the header and footer</summary>
        public int Index { get; }

        /// <summary>Gets the 1-based number of the current item (n of m); 0 in the header and footer</summary>
        public int Number => Index + 1;

        /// <summary>Gets whether the current item is the first one</summary>
        public bool IsFirst => Index == 0;

        /// <summary>Gets whether the current item is the last one</summary>
        public bool IsLast => Index >= 0 && Index == Count - 1;

        /// <summary>Gets whether the current item has an even number (2, 4, ...)</summary>
        public bool IsEven => Index >= 0 && Number % 2 == 0;

        /// <summary>Gets whether the current item has an odd number (1, 3, ...)</summary>
        public bool IsOdd => Index >= 0 && Number % 2 == 1;
    }
}
