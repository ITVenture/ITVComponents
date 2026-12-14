using System;

namespace ITVComponents.EFRepo.DataAnnotations
{
    /// <summary>
    /// Marks a reference navigation through which an entity WITHOUT its own partition column (by default
    /// <c>TenantId</c>) belongs to a partition: a write to the entity is then reported for the partition of the
    /// row the navigation points to (e.g. <c>UserRole.Role</c> - the user role belongs to the role's tenant).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Deliberately explicit. Following every foreign key would misfile global entities: a global menu entry that
    /// points to a tenant-bound permission would suddenly be reported as a change of that tenant.
    /// </para>
    /// <para>
    /// Several marked navigations report the union of their partitions (a role-to-role link in a hierarchy can
    /// span two tenants). An entity with neither its own partition column nor a marked navigation, and every
    /// write whose partition cannot be determined, is reported as global - never as the wrong partition.
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
    public class WritePartitionSourceAttribute : Attribute
    {
    }
}
