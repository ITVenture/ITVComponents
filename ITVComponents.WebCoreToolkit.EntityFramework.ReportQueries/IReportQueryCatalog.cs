using ITVComponents.WebCoreToolkit.EntityFramework.Models;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries
{
    /// <summary>
    /// The report queries the caller may use, and their execution. A query is available when it is assigned to the current
    /// tenant (or inheritably to one of its ancestors), the current tenant has its feature and the user its permission
    /// </summary>
    public interface IReportQueryCatalog
    {
        /// <summary>
        /// Gets the queries available to the caller, ordered by name
        /// </summary>
        Task<IReadOnlyList<ReportQueryInfo>> GetAvailableAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets a query when it is available to the caller, otherwise null
        /// </summary>
        Task<ReportQueryInfo?> GetAsync(string name, CancellationToken cancellationToken = default);

        /// <summary>
        /// Runs a query and returns its rows
        /// </summary>
        /// <param name="name">the name of the query</param>
        /// <param name="arguments">the arguments by parameter name; values are converted to the type of the parameter, missing optional ones take their default</param>
        /// <param name="cancellationToken">cancels the execution</param>
        /// <exception cref="ReportQueryException">the query is not available to the caller, its data source is unknown or the arguments are invalid</exception>
        Task<IReadOnlyList<object>> ExecuteAsync(string name, IDictionary<string, object?> arguments, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// A report query as the designer sees it
    /// </summary>
    /// <param name="Name">the name reports refer to it with</param>
    /// <param name="Description">the description</param>
    /// <param name="Parameters">the parameters, in their order</param>
    /// <param name="SampleResult">a sample of the result as JSON, or null</param>
    public sealed record ReportQueryInfo(string Name, string? Description, IReadOnlyList<ReportQueryParameterInfo> Parameters, string? SampleResult);

    /// <summary>
    /// A parameter of a report query
    /// </summary>
    /// <param name="Name">the name</param>
    /// <param name="Type">the type of the value</param>
    /// <param name="Optional">whether the argument may be left out</param>
    /// <param name="DefaultValue">the value used when it is left out</param>
    /// <param name="Format">the format a text value is read with</param>
    public sealed record ReportQueryParameterInfo(string Name, QueryParameterTypes Type, bool Optional, string? DefaultValue, string? Format);

    /// <summary>
    /// A report query can not be run
    /// </summary>
    public sealed class ReportQueryException : Exception
    {
        /// <summary>
        /// Initializes a new instance
        /// </summary>
        public ReportQueryException(string message, Exception? innerException = null) : base(message, innerException)
        {
        }
    }
}
