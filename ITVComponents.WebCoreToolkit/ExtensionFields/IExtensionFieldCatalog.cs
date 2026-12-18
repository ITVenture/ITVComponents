using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ITVComponents.WebCoreToolkit.ExtensionFields
{
    /// <summary>
    /// The extension fields per entity, for query tools: which entities have them, and which fields apply in a tenant.
    /// </summary>
    public interface IExtensionFieldCatalog
    {
        /// <summary>The registered entities.</summary>
        IReadOnlyList<ExtensionFieldEntity> Entities { get; }

        /// <summary>
        /// The registrations of an entity type (also when given a derived type, such as a lazy loading proxy). Empty when
        /// it has none.
        /// </summary>
        IReadOnlyList<ExtensionFieldEntity> For(Type entityType);

        /// <summary>
        /// The fields of an entity in a tenant (current when null), retired ones included and marked: their values stay
        /// queryable. Empty when no definition applies or it cannot be read (logged).
        /// </summary>
        Task<IReadOnlyList<ExtensionFieldInfo>> GetFieldsAsync(ExtensionFieldEntity entity, int? tenantId = null, CancellationToken cancellationToken = default);
    }

    /// <summary>A field as query tools see it.</summary>
    /// <param name="Name">the key of the value</param>
    /// <param name="Label">plain text or culture JSON (the name when the definition has none)</param>
    /// <param name="Kind">the kind</param>
    /// <param name="Retired">retired: no longer edited, values stay</param>
    /// <param name="Choices">the choices of choice fields, else empty</param>
    /// <param name="ValueType">the type the query functions read the value as (string, decimal?, bool?, DateTime?)</param>
    public sealed record ExtensionFieldInfo(string Name, string Label, ExtensionFieldKind Kind, bool Retired, IReadOnlyList<ExtensionFieldChoice> Choices, Type ValueType)
    {
        /// <summary>The type the query functions read a value of the given kind as.</summary>
        public static Type ValueTypeOf(ExtensionFieldKind kind) => kind switch
        {
            ExtensionFieldKind.Number => typeof(decimal?),
            ExtensionFieldKind.Boolean => typeof(bool?),
            ExtensionFieldKind.Date or ExtensionFieldKind.DateTime => typeof(DateTime?),
            _ => typeof(string)
        };
    }
}
