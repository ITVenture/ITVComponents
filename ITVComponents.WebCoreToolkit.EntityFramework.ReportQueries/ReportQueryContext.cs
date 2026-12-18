using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Models;
using Microsoft.EntityFrameworkCore;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries
{
    /// <summary>
    /// The store of the report queries. Holds no tenant filter: the rows belong to the system administrator, which tenant
    /// sees which query decides <see cref="IReportQueryCatalog"/> from the assignments
    /// </summary>
    public class ReportQueryContext : DbContext
    {
        /// <summary>
        /// Initializes a new instance
        /// </summary>
        public ReportQueryContext(DbContextOptions<ReportQueryContext> options) : base(options)
        {
        }

        /// <summary>Gets the queries</summary>
        public DbSet<ReportQuery> ReportQueries => Set<ReportQuery>();

        /// <summary>Gets the parameters of the queries</summary>
        public DbSet<ReportQueryParameter> ReportQueryParameters => Set<ReportQueryParameter>();

        /// <summary>Gets the assignments of the queries to tenants</summary>
        public DbSet<ReportQueryAssignment> ReportQueryAssignments => Set<ReportQueryAssignment>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.ConfigureReportQueries();
        }
    }

    /// <summary>
    /// The schema of the report queries; runs at design time (migrations) and at run time
    /// </summary>
    public static class ReportQueryModel
    {
        /// <summary>
        /// Configures keys, relations and indexes of the report queries
        /// </summary>
        public static ModelBuilder ConfigureReportQueries(this ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ReportQuery>(b =>
            {
                b.HasIndex(n => n.Name).IsUnique();
                b.HasMany(n => n.Parameters).WithOne(n => n.Query).HasForeignKey(n => n.ReportQueryId).OnDelete(DeleteBehavior.Cascade);
                b.HasMany(n => n.Assignments).WithOne(n => n.Query).HasForeignKey(n => n.ReportQueryId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<ReportQueryParameter>(b =>
            {
                b.HasIndex(n => new { n.ReportQueryId, n.ParameterName }).IsUnique();
            });
            modelBuilder.Entity<ReportQueryAssignment>(b =>
            {
                b.HasIndex(n => new { n.ReportQueryId, n.TenantId }).IsUnique();
                b.HasIndex(n => n.TenantId);
            });
            return modelBuilder;
        }
    }
}
