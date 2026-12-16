using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using ITVComponents.Plugins;
using ITVComponents.Reporting.Layout;
using ITVComponents.Reporting.Model;

namespace ITVComponents.Reporting.Execution
{
    /// <summary>
    /// What a report runs with: the services and the plugin factory of the host (every element that executes gets them, e.g.
    /// a data source of an extension that reads its query from the database), the expression evaluator, the text measurement
    /// of the output, the culture and the parameters
    /// </summary>
    public sealed class ReportExecutionContext
    {
        /// <summary>
        /// Initializes a new execution context
        /// </summary>
        /// <param name="services">the service provider of the host (a scope, not the root provider), or null</param>
        /// <param name="pluginFactory">the plugin factory of the host, or null</param>
        public ReportExecutionContext(IServiceProvider services = null, IPluginFactory pluginFactory = null)
        {
            Services = services;
            PluginFactory = pluginFactory;
        }

        /// <summary>Gets the service provider of the host, or null</summary>
        public IServiceProvider Services { get; }

        /// <summary>Gets the plugin factory of the host, or null</summary>
        public IPluginFactory PluginFactory { get; }

        /// <summary>Gets or sets the evaluator of expressions</summary>
        public IExpressionEvaluator Expressions { get; set; } = new PathExpressionEvaluator();

        /// <summary>
        /// Gets or sets the text measurement. It must measure like the output draws, so the rendering sets it from the target
        /// document when it is not set
        /// </summary>
        public ITextMeasurer TextMeasurer { get; set; }

        /// <summary>Gets or sets the culture numbers and dates are formatted with</summary>
        public CultureInfo Culture { get; set; } = CultureInfo.CurrentCulture;

        /// <summary>Gets the parameters of the report: the variables of the root scope</summary>
        public IDictionary<string, object> Parameters { get; } = new Dictionary<string, object>(StringComparer.Ordinal);

        /// <summary>Gets or sets the token that cancels the execution</summary>
        public CancellationToken Cancellation { get; set; }

        /// <summary>
        /// Gets a service of the host, or null when there is none (or no service provider)
        /// </summary>
        public T GetService<T>() where T : class
        {
            return Services?.GetService(typeof(T)) as T;
        }

        /// <summary>
        /// Evaluates an expression in a scope
        /// </summary>
        public object Evaluate(string expression, ReportScope scope)
        {
            try
            {
                return Expressions.Evaluate(expression, scope, this);
            }
            catch (ReportExecutionException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new ReportExecutionException($"The expression '{expression}' failed: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Gets whether an element is shown in a scope (its <see cref="IDocumentElement.VisibleWhen"/> is empty or true)
        /// </summary>
        public bool IsVisible(IDocumentElement element, ReportScope scope)
        {
            return string.IsNullOrWhiteSpace(element.VisibleWhen) || IsTrue(Evaluate(element.VisibleWhen, scope));
        }

        /// <summary>
        /// Interprets a value as condition: null, false, 0 and the empty string are false, everything else is true
        /// </summary>
        public static bool IsTrue(object value)
        {
            return value switch
            {
                null => false,
                bool b => b,
                string s => s.Length != 0,
                char ch => ch != '\0',
                IConvertible c when value.GetType().IsPrimitive || value is decimal => c.ToDouble(CultureInfo.InvariantCulture) != 0,
                _ => true
            };
        }
    }
}
