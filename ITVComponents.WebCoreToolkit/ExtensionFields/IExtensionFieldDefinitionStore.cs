using System.Threading;
using System.Threading.Tasks;

namespace ITVComponents.WebCoreToolkit.ExtensionFields
{
    /// <summary>
    /// Reads and writes the definitions of extension fields, stored as inheritable JSON tenant settings.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Doorstop:</b> the first definition from a tenant upwards applies, also when it cannot be read: searching further
    /// would silently apply a foreign definition. Definitions are not merged. The search ends below
    /// <see cref="ExtensionFieldsOptions.StopBelowTenant"/>.
    /// </para>
    /// <para>
    /// Read by tenant id and without the caller's tenant filter, because the tenant that owns an entity can be another one
    /// than the current. Written at the current tenant, inheritable.
    /// </para>
    /// </remarks>
    public interface IExtensionFieldDefinitionStore
    {
        /// <summary>The current tenant, or null (logged) when there is none or it is unknown to the tenant tree.</summary>
        int? CurrentTenantId { get; }

        /// <summary>
        /// The definition that applies at <paramref name="tenantId"/>, or null when there is none or it cannot be read
        /// (both logged, differently).
        /// </summary>
        Task<ExtensionFieldsSource> GetEffectiveAsync(string settingsKey, int tenantId, CancellationToken cancellationToken = default);

        /// <summary>The state for an editor at the current tenant, or null (logged) when it cannot be loaded.</summary>
        Task<ExtensionFieldsEditState> GetForEditingAsync(string settingsKey, CancellationToken cancellationToken = default);

        /// <summary>
        /// May the user change the definition of <paramref name="settingsKey"/>? Needs a registered entity with that key
        /// and its <see cref="ExtensionFieldEntity.WritePermission"/>.
        /// </summary>
        bool CanWrite(string settingsKey);

        /// <summary>
        /// Normalizes, checks against the definition in force (own or inherited: no stored field may disappear or change
        /// its kind) and stores the definition at the current tenant, inheritable.
        /// </summary>
        Task<ExtensionFieldsSaveResult> SaveAsync(string settingsKey, ExtensionFieldsDefinition definition, CancellationToken cancellationToken = default);
    }

    /// <summary>How saving went.</summary>
    public enum ExtensionFieldsSaveOutcome
    {
        /// <summary>Stored.</summary>
        Saved,

        /// <summary>The user may not change it.</summary>
        NotAllowed,

        /// <summary>The definition is invalid, see <see cref="ExtensionFieldsSaveResult.Check"/>.</summary>
        Invalid,

        /// <summary>Storing failed (logged).</summary>
        Failed
    }

    /// <summary>The result of <see cref="IExtensionFieldDefinitionStore.SaveAsync"/>.</summary>
    public sealed record ExtensionFieldsSaveResult(ExtensionFieldsSaveOutcome Outcome, ExtensionFieldsCheck Check = null);
}
