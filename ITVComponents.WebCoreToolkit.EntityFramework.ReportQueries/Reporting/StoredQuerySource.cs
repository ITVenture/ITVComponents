using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Layout;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using ITVComponents.Reporting.Serialization;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Reporting
{
    /// <summary>
    /// A data source that runs a stored report query (<see cref="IReportQueryCatalog"/>) and puts its rows into a variable.
    /// The arguments are expressions, evaluated where the element stands
    /// </summary>
    public sealed class StoredQuerySource : DataSourceElement
    {
        /// <summary>The kind the element is written with</summary>
        public const string Kind = "storedQuery";

        /// <summary>Gets or sets the name of the report query; the designer offers the available ones (<see cref="StoredQueryChoices"/>)</summary>
        [ReportChoices(typeof(StoredQueryChoices))]
        public string? QueryName { get; set; }

        /// <summary>Gets or sets the arguments of the query</summary>
        public List<StoredQueryArgument> Arguments { get; set; } = new();

        /// <inheritdoc />
        protected override async Task<object> LoadAsync(FlowContext context)
        {
            if (string.IsNullOrWhiteSpace(QueryName))
            {
                throw new ReportExecutionException($"{Describe()} has no query.");
            }

            var catalog = context.Execution.GetService<IReportQueryCatalog>()
                          ?? throw new ReportExecutionException($"{Describe()} needs the report queries of the host (AddReportQueries).");
            var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var argument in Arguments)
            {
                if (string.IsNullOrWhiteSpace(argument.Name))
                {
                    continue;
                }

                arguments[argument.Name.Trim()] = string.IsNullOrWhiteSpace(argument.Value)
                    ? null
                    : context.Execution.Evaluate(argument.Value, context.Scope);
            }

            try
            {
                return await catalog.ExecuteAsync(QueryName.Trim(), arguments, context.Execution.Cancellation).ConfigureAwait(false);
            }
            catch (ReportQueryException ex)
            {
                throw new ReportExecutionException($"{Describe()}: {ex.Message}", ex);
            }
        }
    }

    /// <summary>
    /// An argument of a <see cref="StoredQuerySource"/>
    /// </summary>
    public sealed class StoredQueryArgument
    {
        /// <summary>Gets or sets the name of the parameter</summary>
        public string? Name { get; set; }

        /// <summary>Gets or sets the expression that gives the value; empty leaves the argument out</summary>
        [ReportExpression]
        public string? Value { get; set; }
    }

    /// <summary>
    /// Registers the elements of the report queries
    /// </summary>
    public static class ReportQueryElements
    {
        /// <summary>
        /// Registers <see cref="StoredQuerySource"/> in a registry
        /// </summary>
        public static ReportElementRegistry UseReportQueries(this ReportElementRegistry registry)
        {
            return registry.Register<StoredQuerySource>(StoredQuerySource.Kind);
        }
    }
}
