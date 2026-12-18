using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using ITVComponents.EFRepo.DynamicData;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ITVComponents.EFRepo.Test.DynamicContextSpike
{
    /// <summary>
    /// Spike: describes one table as it would come out of a table registry
    /// </summary>
    public class SpikeTableMap
    {
        /// <summary>the name the user sees and the query uses (entity name of the shared-type entity)</summary>
        public string LogicalName { get; set; }

        public string Schema { get; set; }

        public string PhysicalName { get; set; }

        public IList<TableColumnDefinition> Columns { get; set; }

        /// <summary>bound fixed table: readable only</summary>
        public bool ReadOnly { get; set; }

        /// <summary>shared table / bound table: rows belong to the tenant in this column</summary>
        public string TenantColumn { get; set; }
    }

    /// <summary>
    /// Spike: builds a finalized EF model of property-bag entities from table descriptions
    /// </summary>
    public static class SpikeDynamicModel
    {
        public const string ReadOnlyAnnotation = "Spike:ReadOnly";
        public const string TenantColumnAnnotation = "Spike:TenantColumn";

        public static IModel Build(ModelBuilder modelBuilder, IEnumerable<SpikeTableMap> tables)
        {
            // the filter references the context-type; EF replaces the constant with the executing context
            var contextTemplate = Expression.Constant(RuntimeHelpers.GetUninitializedObject(typeof(SpikeDynamicContext)), typeof(SpikeDynamicContext));
            foreach (var table in tables)
            {
                modelBuilder.SharedTypeEntity<Dictionary<string, object>>(table.LogicalName, b =>
                {
                    b.ToTable(table.PhysicalName, table.Schema);
                    foreach (var col in table.Columns.OrderBy(n => n.Position))
                    {
                        var type = col.Type.ManagedType;
                        if (col.Nullable && type.IsValueType && Nullable.GetUnderlyingType(type) == null)
                        {
                            type = typeof(Nullable<>).MakeGenericType(type);
                        }

                        var prop = b.IndexerProperty(type, col.ColumnName).HasColumnName(col.ColumnName);
                        if (!string.IsNullOrEmpty(col.DataType))
                        {
                            prop.HasColumnType(col.DataLength is > 0 or -1 ? $"{col.DataType}({(col.DataLength == -1 ? "max" : col.DataLength)})" : col.DataType);
                        }

                        prop.IsRequired(!col.Nullable);
                        if (col.IsIdentity)
                        {
                            prop.ValueGeneratedOnAdd();
                        }
                        else
                        {
                            prop.ValueGeneratedNever();
                        }
                    }

                    var keys = table.Columns.Where(n => n.IsPrimaryKey).Select(n => n.ColumnName).ToArray();
                    if (keys.Length != 0)
                    {
                        b.HasKey(keys);
                    }
                    else
                    {
                        b.HasNoKey();
                    }

                    if (table.ReadOnly)
                    {
                        b.HasAnnotation(ReadOnlyAnnotation, true);
                    }

                    if (!string.IsNullOrEmpty(table.TenantColumn))
                    {
                        b.HasAnnotation(TenantColumnAnnotation, table.TenantColumn);
                        var row = Expression.Parameter(typeof(Dictionary<string, object>), "r");
                        var column = Expression.Call(typeof(EF), nameof(EF.Property), new[] { typeof(string) }, row, Expression.Constant(table.TenantColumn));
                        var tenant = Expression.Property(contextTemplate, nameof(SpikeDynamicContext.CurrentTenant));
                        b.HasQueryFilter(Expression.Lambda<Func<Dictionary<string, object>, bool>>(Expression.Equal(column, tenant), row));
                    }
                });
            }

            return modelBuilder.FinalizeModel();
        }
    }

    /// <summary>
    /// Spike: the dynamic context; the model comes from outside (UseModel)
    /// </summary>
    public class SpikeDynamicContext : DbContext
    {
        public SpikeDynamicContext(DbContextOptions options, string currentTenant) : base(options)
        {
            CurrentTenant = currentTenant;
        }

        public string CurrentTenant { get; }

        public IQueryable<Dictionary<string, object>> Table(string logicalName)
        {
            return Set<Dictionary<string, object>>(logicalName);
        }

        public DbSet<Dictionary<string, object>> Rows(string logicalName)
        {
            return Set<Dictionary<string, object>>(logicalName);
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            foreach (var entry in ChangeTracker.Entries().Where(n => n.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                if (entry.Metadata.FindAnnotation(SpikeDynamicModel.ReadOnlyAnnotation)?.Value is true)
                {
                    throw new InvalidOperationException($"Table {entry.Metadata.Name} is read-only in the dynamic context.");
                }

                if (entry.Metadata.FindAnnotation(SpikeDynamicModel.TenantColumnAnnotation)?.Value is string tenantColumn)
                {
                    var prop = entry.Property(tenantColumn);
                    if (entry.State == EntityState.Added)
                    {
                        prop.CurrentValue = CurrentTenant;
                    }
                    else if (entry.State == EntityState.Modified && !Equals(prop.OriginalValue, prop.CurrentValue))
                    {
                        throw new InvalidOperationException($"The tenant of a row in {entry.Metadata.Name} can not be changed.");
                    }
                }
            }

            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
    }
}
