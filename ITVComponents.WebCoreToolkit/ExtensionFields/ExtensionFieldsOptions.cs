using System;
using System.Collections.Generic;
using System.Linq.Expressions;

namespace ITVComponents.WebCoreToolkit.ExtensionFields
{
    /// <summary>
    /// Which entities have extension fields, and where their definitions stop being inherited. Filled by
    /// <c>services.AddExtensionFields(o =&gt; o.Entity&lt;Customer&gt;(c =&gt; c.CustomFields, "MiniStore.CustomerFields"))</c>.
    /// </summary>
    public sealed class ExtensionFieldsOptions
    {
        /// <summary>
        /// Optional: the name of a tenant whose definitions do not reach its sub tenants (typically the operator, whose
        /// customers are not the shops' customers). Looking up from a sub tenant stops below it; for the tenant itself
        /// only its own definition applies. Empty = the whole chain up to the root.
        /// </summary>
        public string StopBelowTenant { get; set; }

        /// <summary>The registered entities.</summary>
        public List<ExtensionFieldEntity> Entities { get; } = new();

        /// <summary>Registers an entity with a JSON column of extension field values.</summary>
        /// <typeparam name="TEntity">the entity</typeparam>
        /// <param name="property">the string property holding the values (flat JSON object, see <see cref="ExtensionFieldValues"/>)</param>
        /// <param name="settingsKey">the tenant settings key of the definition</param>
        /// <param name="writePermission">the permission needed to change the definition; empty = nobody may change it through the toolkit</param>
        /// <param name="label">display name for designers (plain text or culture JSON); empty = the entity's name</param>
        /// <returns>these options</returns>
        public ExtensionFieldsOptions Entity<TEntity>(Expression<Func<TEntity, string>> property, string settingsKey, string writePermission = null, string label = null)
        {
            ArgumentNullException.ThrowIfNull(property);
            if (property.Body is not MemberExpression { Member: { } member } || member.DeclaringType?.IsAssignableFrom(typeof(TEntity)) != true)
            {
                throw new ArgumentException("Expected a property of the entity, like c => c.CustomFields.", nameof(property));
            }

            return Entity(typeof(TEntity), member.Name, settingsKey, writePermission, label);
        }

        /// <summary>Registers an entity with a JSON column of extension field values.</summary>
        /// <param name="entityType">the entity</param>
        /// <param name="propertyName">the string property holding the values</param>
        /// <param name="settingsKey">the tenant settings key of the definition</param>
        /// <param name="writePermission">the permission needed to change the definition; empty = nobody may change it through the toolkit</param>
        /// <param name="label">display name for designers; empty = the entity's name</param>
        /// <returns>these options</returns>
        public ExtensionFieldsOptions Entity(Type entityType, string propertyName, string settingsKey, string writePermission = null, string label = null)
        {
            ArgumentNullException.ThrowIfNull(entityType);
            if (string.IsNullOrWhiteSpace(propertyName))
            {
                throw new ArgumentException("The property is required.", nameof(propertyName));
            }

            if (string.IsNullOrWhiteSpace(settingsKey))
            {
                throw new ArgumentException("The settings key is required.", nameof(settingsKey));
            }

            Entities.RemoveAll(n => n.EntityType == entityType && n.PropertyName == propertyName);
            Entities.Add(new ExtensionFieldEntity(entityType, propertyName, settingsKey, string.IsNullOrWhiteSpace(writePermission) ? null : writePermission,
                string.IsNullOrWhiteSpace(label) ? entityType.Name : label));
            return this;
        }
    }

    /// <summary>An entity with extension fields.</summary>
    /// <param name="EntityType">the entity</param>
    /// <param name="PropertyName">its string property holding the values</param>
    /// <param name="SettingsKey">the tenant settings key of the definition (several entities may share one)</param>
    /// <param name="WritePermission">the permission needed to change the definition, or null</param>
    /// <param name="Label">display name (plain text or culture JSON)</param>
    public sealed record ExtensionFieldEntity(Type EntityType, string PropertyName, string SettingsKey, string WritePermission, string Label);
}
