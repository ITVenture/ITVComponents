using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITVComponents.WebCoreToolkit.ExtensionFields.Impl
{
    internal sealed class ExtensionFieldCatalog : IExtensionFieldCatalog
    {
        private readonly IExtensionFieldDefinitionStore store;
        private readonly ILogger<ExtensionFieldCatalog> logger;
        private readonly IReadOnlyList<ExtensionFieldEntity> entities;

        public ExtensionFieldCatalog(IExtensionFieldDefinitionStore store, IOptions<ExtensionFieldsOptions> options, ILogger<ExtensionFieldCatalog> logger)
        {
            this.store = store;
            this.logger = logger;
            entities = options.Value.Entities.ToList();
        }

        public IReadOnlyList<ExtensionFieldEntity> Entities => entities;

        public IReadOnlyList<ExtensionFieldEntity> For(Type entityType)
        {
            ArgumentNullException.ThrowIfNull(entityType);
            return entities.Where(n => n.EntityType.IsAssignableFrom(entityType)).ToList();
        }

        public async Task<IReadOnlyList<ExtensionFieldInfo>> GetFieldsAsync(ExtensionFieldEntity entity, int? tenantId = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(entity);
            var tenant = tenantId ?? store.CurrentTenantId;
            if (tenant == null)
            {
                logger.LogDebug("No tenant, no extension fields of {Entity}.", entity.EntityType.Name);
                return Array.Empty<ExtensionFieldInfo>();
            }

            var source = await store.GetEffectiveAsync(entity.SettingsKey, tenant.Value, cancellationToken);
            if (source == null)
            {
                return Array.Empty<ExtensionFieldInfo>();
            }

            return source.Definition.AllFields
                .Where(f => !string.IsNullOrWhiteSpace(f.Name))
                .Select(f => new ExtensionFieldInfo(f.Name, string.IsNullOrWhiteSpace(f.Label) ? f.Name : f.Label, f.Kind, f.Retired,
                    ExtensionField.HasChoices(f.Kind) ? (IReadOnlyList<ExtensionFieldChoice>)(f.Choices ?? new()).ToList() : Array.Empty<ExtensionFieldChoice>(),
                    ExtensionFieldInfo.ValueTypeOf(f.Kind)))
                .ToList();
        }
    }
}
