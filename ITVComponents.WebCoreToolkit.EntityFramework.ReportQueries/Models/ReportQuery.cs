using System.ComponentModel.DataAnnotations;
using ITVComponents.WebCoreToolkit.EntityFramework.Models;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Models
{
    /// <summary>
    /// A stored, parameterized query that reports can use as data source. Maintained by the system administrator; tenants
    /// get it through <see cref="ReportQueryAssignment"/>s and can only pick it and bind its arguments
    /// </summary>
    public class ReportQuery
    {
        /// <summary>Gets or sets the key</summary>
        [Key]
        public int ReportQueryId { get; set; }

        /// <summary>Gets or sets the unique name reports refer to the query with</summary>
        [Required, MaxLength(128)]
        public string Name { get; set; } = null!;

        /// <summary>Gets or sets a description for the designer</summary>
        [MaxLength(1024)]
        public string? Description { get; set; }

        /// <summary>
        /// Gets or sets the key of the data source the query runs against (the friendly name of a DbContext or of a
        /// DynamicDataAdapter): a DbContext runs the text as Linq, a DynamicDataAdapter as SQL
        /// </summary>
        [Required, MaxLength(128)]
        public string DataSource { get; set; } = null!;

        /// <summary>Gets or sets the query</summary>
        [Required]
        public string QueryText { get; set; } = null!;

        /// <summary>Gets or sets whether the Linq text is an expression that is returned (no return statement of its own)</summary>
        public bool AutoReturn { get; set; }

        /// <summary>Gets or sets the permission a user needs to use the query; empty: no permission of its own</summary>
        [MaxLength(512)]
        public string? RequiredPermission { get; set; }

        /// <summary>
        /// Gets or sets the feature the current tenant must have to see the query; empty: no feature. Checked for the tenant that
        /// uses the query, also when the query is assigned to one of its ancestors
        /// </summary>
        [MaxLength(512)]
        public string? RequiredFeature { get; set; }

        /// <summary>
        /// Gets or sets a sample of the result (JSON, e.g. an array with one row). The designer takes the type of the data from
        /// it when the report has no sample data of its own
        /// </summary>
        public string? SampleResult { get; set; }

        /// <summary>Gets the parameters</summary>
        public List<ReportQueryParameter> Parameters { get; set; } = new();

        /// <summary>Gets the tenants the query is assigned to</summary>
        public List<ReportQueryAssignment> Assignments { get; set; } = new();
    }

    /// <summary>
    /// A parameter of a <see cref="ReportQuery"/>
    /// </summary>
    public class ReportQueryParameter
    {
        /// <summary>Gets or sets the key</summary>
        [Key]
        public int ReportQueryParameterId { get; set; }

        /// <summary>Gets or sets the query</summary>
        public int ReportQueryId { get; set; }

        /// <summary>Gets or sets the query</summary>
        public ReportQuery? Query { get; set; }

        /// <summary>Gets or sets the name the query text uses</summary>
        [Required, MaxLength(128)]
        public string ParameterName { get; set; } = null!;

        /// <summary>Gets or sets the type of the value</summary>
        public QueryParameterTypes ParameterType { get; set; }

        /// <summary>Gets or sets the format a text value is read with (e.g. for dates)</summary>
        [MaxLength(128)]
        public string? Format { get; set; }

        /// <summary>Gets or sets whether the argument may be left out</summary>
        public bool Optional { get; set; }

        /// <summary>Gets or sets the value used when the argument is left out</summary>
        [MaxLength(1024)]
        public string? DefaultValue { get; set; }

        /// <summary>Gets or sets the position in the designer</summary>
        public int SortOrder { get; set; }
    }

    /// <summary>
    /// Assigns a <see cref="ReportQuery"/> to a tenant
    /// </summary>
    public class ReportQueryAssignment
    {
        /// <summary>Gets or sets the key</summary>
        [Key]
        public int ReportQueryAssignmentId { get; set; }

        /// <summary>Gets or sets the query</summary>
        public int ReportQueryId { get; set; }

        /// <summary>Gets or sets the query</summary>
        public ReportQuery? Query { get; set; }

        /// <summary>Gets or sets the id of the tenant (the id stays when a tenant is renamed)</summary>
        public int TenantId { get; set; }

        /// <summary>Gets or sets whether the descendants of the tenant get the query too (each only with the required feature)</summary>
        public bool Inheritable { get; set; } = true;
    }
}
