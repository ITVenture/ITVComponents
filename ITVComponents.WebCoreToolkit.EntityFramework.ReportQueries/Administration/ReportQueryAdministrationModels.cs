using ITVComponents.WebCoreToolkit.EntityFramework.Models;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Administration
{
    /// <summary>
    /// The permissions of the administration of the report queries. They concern the queries of ALL tenants (the store has no
    /// tenant filter) and the ad hoc queries run arbitrary code on the data sources: grant them to system administrators only
    /// </summary>
    public static class ReportQueryPermissions
    {
        /// <summary>See the stored queries</summary>
        public const string View = "ReportQueries.View";

        /// <summary>Create, change and delete stored queries</summary>
        public const string Write = "ReportQueries.Write";

        /// <summary>Run queries ad hoc on any configured data source</summary>
        public const string AdHoc = "ReportQueries.AdHoc";
    }

    /// <summary>
    /// A stored query in the list of the administration
    /// </summary>
    public sealed record ReportQueryListItem(int ReportQueryId, string Name, string? Description, string DataSource, int ParameterCount, int AssignmentCount,
        string? RequiredPermission, string? RequiredFeature);

    /// <summary>
    /// A page of the list of stored queries
    /// </summary>
    public sealed record ReportQueryListPage(IReadOnlyList<ReportQueryListItem> Items, int TotalCount);

    /// <summary>
    /// A tenant a query can be assigned to
    /// </summary>
    public sealed record ReportQueryTenant(int TenantId, string Name);

    /// <summary>
    /// A stored query as it is edited; <see cref="ReportQueryId"/> 0 for a new one
    /// </summary>
    public sealed class ReportQueryEdit
    {
        /// <summary>Gets or sets the id; 0 for a new query</summary>
        public int ReportQueryId { get; set; }

        /// <summary>Gets or sets the unique name</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the description</summary>
        public string? Description { get; set; }

        /// <summary>Gets or sets the key of the data source</summary>
        public string DataSource { get; set; } = string.Empty;

        /// <summary>Gets or sets the query (Linq or SQL, depending on the data source)</summary>
        public string QueryText { get; set; } = string.Empty;

        /// <summary>Gets or sets whether the Linq text is an expression whose value is returned</summary>
        public bool AutoReturn { get; set; } = true;

        /// <summary>Gets or sets the permission the user needs; empty for none</summary>
        public string? RequiredPermission { get; set; }

        /// <summary>Gets or sets the feature the tenant needs; empty for none</summary>
        public string? RequiredFeature { get; set; }

        /// <summary>Gets or sets the sample result (JSON) for the report designer</summary>
        public string? SampleResult { get; set; }

        /// <summary>Gets or sets the parameters in their order</summary>
        public List<ReportQueryEditParameter> Parameters { get; set; } = new();

        /// <summary>Gets or sets the tenants the query is assigned to</summary>
        public List<ReportQueryEditAssignment> Assignments { get; set; } = new();
    }

    /// <summary>
    /// A parameter of a query as it is edited
    /// </summary>
    public sealed class ReportQueryEditParameter
    {
        /// <summary>Gets or sets the name</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the type</summary>
        public QueryParameterTypes Type { get; set; } = QueryParameterTypes.String;

        /// <summary>Gets or sets the format texts are read with (e.g. a date format)</summary>
        public string? Format { get; set; }

        /// <summary>Gets or sets whether the argument may be left out</summary>
        public bool Optional { get; set; }

        /// <summary>Gets or sets the value used when the argument is left out</summary>
        public string? DefaultValue { get; set; }
    }

    /// <summary>
    /// An assignment of a query to a tenant as it is edited
    /// </summary>
    public sealed class ReportQueryEditAssignment
    {
        /// <summary>Gets or sets the tenant</summary>
        public int TenantId { get; set; }

        /// <summary>Gets or sets whether the sub tenants get the query too</summary>
        public bool Inheritable { get; set; } = true;
    }

    /// <summary>
    /// A query run ad hoc
    /// </summary>
    public sealed class AdHocQuery
    {
        /// <summary>Gets or sets the key of the data source</summary>
        public string DataSource { get; set; } = string.Empty;

        /// <summary>Gets or sets the query</summary>
        public string QueryText { get; set; } = string.Empty;

        /// <summary>Gets or sets whether the Linq text is an expression whose value is returned</summary>
        public bool AutoReturn { get; set; } = true;

        /// <summary>Gets or sets the parameters (e.g. those of a stored query opened in the workbench)</summary>
        public List<ReportQueryEditParameter> Parameters { get; set; } = new();

        /// <summary>Gets or sets the arguments as texts, read with the format of their parameter; empty ones are left out</summary>
        public Dictionary<string, string?> Arguments { get; set; } = new(StringComparer.Ordinal);

        /// <summary>Gets or sets the most rows read; null for the limit of the options</summary>
        public int? MaxRows { get; set; }
    }

    /// <summary>
    /// The result of an ad hoc query, flattened to a table
    /// </summary>
    /// <param name="Columns">the columns, in the order they first appear</param>
    /// <param name="Rows">the rows: column name to value (scalar values as they are, others as a short text)</param>
    /// <param name="Truncated">whether there were more rows than were read</param>
    /// <param name="Elapsed">how long running and reading took</param>
    /// <param name="SampleResult">the first rows as JSON, for the sample result of a stored query</param>
    public sealed record AdHocQueryResult(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, bool Truncated,
        TimeSpan Elapsed, string SampleResult);
}
