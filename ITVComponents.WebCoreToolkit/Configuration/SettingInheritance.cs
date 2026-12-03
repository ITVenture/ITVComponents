namespace ITVComponents.WebCoreToolkit.Configuration
{
    /// <summary>
    /// Decides whether a scoped setting that is written for the first time is visible to the child tenants of the
    /// tenant it is written for.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Applies only when the write CREATES the setting. An existing setting keeps its inheritance flag: it may have
    /// been set deliberately in the tenant-settings administration or by a tenant template, and an ordinary value
    /// update must not silently undo that.
    /// </para>
    /// <para>
    /// An enum and not a <c>bool</c> on purpose: <c>Update</c> already has a <c>bool useTenantEncryption</c>, and a
    /// second <c>bool</c> next to it would make <c>Update(value, true)</c> mean one thing to the compiler and possibly
    /// another to the reader.
    /// </para>
    /// <para>
    /// Only the tenant-tree setup knows inheritance. The flat setup ignores this value.
    /// </para>
    /// </remarks>
    public enum SettingInheritance
    {
        /// <summary>
        /// A newly created setting is inheritable: child tenants read it until they define their own. This is the
        /// default of the settings model, and what every write did before this choice existed.
        /// </summary>
        Default,

        /// <summary>
        /// A newly created setting applies to its own tenant only; child tenants do not see it.
        /// </summary>
        NotInheritable
    }
}
