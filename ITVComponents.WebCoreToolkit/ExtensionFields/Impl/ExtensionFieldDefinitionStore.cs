using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Configuration;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITVComponents.WebCoreToolkit.ExtensionFields.Impl
{
    internal sealed class ExtensionFieldDefinitionStore : IExtensionFieldDefinitionStore
    {
        private readonly IServiceProvider services;
        private readonly IExtensionFieldContext context;
        private readonly ExtensionFieldsOptions options;
        private readonly ILogger<ExtensionFieldDefinitionStore> logger;

        public ExtensionFieldDefinitionStore(IServiceProvider services, IExtensionFieldContext context, IOptions<ExtensionFieldsOptions> options, ILogger<ExtensionFieldDefinitionStore> logger)
        {
            this.services = services;
            this.context = context;
            this.options = options.Value;
            this.logger = logger;
        }

        public int? CurrentTenantId
        {
            get
            {
                var tenantName = context.CurrentTenantName;
                if (string.IsNullOrEmpty(tenantName))
                {
                    logger.LogDebug("No current tenant, no extension field definition applies.");
                    return null;
                }

                var hierarchy = services.GetService<ITenantHierarchy>();
                if (hierarchy == null)
                {
                    logger.LogError("ITenantHierarchy is not registered (AddTenantHierarchy), extension fields can not resolve the tenant {Tenant}.", tenantName);
                    return null;
                }

                var retVal = hierarchy.IdOf(tenantName);
                if (retVal == null)
                {
                    logger.LogWarning("The tenant {Tenant} is unknown to the tenant hierarchy, no extension field definition applies.", tenantName);
                }

                return retVal;
            }
        }

        public async Task<ExtensionFieldsSource> GetEffectiveAsync(string settingsKey, int tenantId, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(settingsKey);
            try
            {
                return await LoadEffectiveAsync(settingsKey, tenantId, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not read the extension field definition {Key} for tenant {TenantId}.", settingsKey, tenantId);
                return null;
            }
        }

        public async Task<ExtensionFieldsEditState> GetForEditingAsync(string settingsKey, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(settingsKey);
            try
            {
                if (CurrentTenantId is not { } tenantId)
                {
                    logger.LogError("Extension field definition {Key} not loaded for editing: no current tenant.", settingsKey);
                    return null;
                }

                var effective = await LoadEffectiveAsync(settingsKey, tenantId, cancellationToken);
                return effective != null && effective.TenantId == tenantId
                    ? new ExtensionFieldsEditState(tenantId, effective.Definition, null)
                    : new ExtensionFieldsEditState(tenantId, null, effective);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not load the extension field definition {Key} for editing.", settingsKey);
                return null;
            }
        }

        public bool CanWrite(string settingsKey)
        {
            var required = options.Entities.Where(n => n.SettingsKey == settingsKey).Select(n => n.WritePermission).ToList();
            if (required.Count == 0)
            {
                logger.LogWarning("No entity with extension fields is registered for the settings key {Key}, its definition can not be changed.", settingsKey);
                return false;
            }

            if (required.Any(string.IsNullOrEmpty))
            {
                logger.LogDebug("An entity registered for {Key} has no write permission, its definition can not be changed through the toolkit.", settingsKey);
                return false;
            }

            return context.HasAll(required.Distinct().ToArray());
        }

        public async Task<ExtensionFieldsSaveResult> SaveAsync(string settingsKey, ExtensionFieldsDefinition definition, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(settingsKey);
            ArgumentNullException.ThrowIfNull(definition);
            if (!CanWrite(settingsKey))
            {
                logger.LogWarning("Saving the extension field definition {Key} refused: the user lacks the write permission.", settingsKey);
                return new ExtensionFieldsSaveResult(ExtensionFieldsSaveOutcome.NotAllowed);
            }

            try
            {
                if (CurrentTenantId is not { } tenantId)
                {
                    logger.LogError("Extension field definition {Key} not saved: no current tenant.", settingsKey);
                    return new ExtensionFieldsSaveResult(ExtensionFieldsSaveOutcome.Failed);
                }

                var settings = services.GetService<IScopedSettingsProvider>();
                if (settings == null)
                {
                    logger.LogError("Extension field definition {Key} not saved: no IScopedSettingsProvider is registered (UseTenantSettings).", settingsKey);
                    return new ExtensionFieldsSaveResult(ExtensionFieldsSaveOutcome.Failed);
                }

                ExtensionFieldsValidator.Normalize(definition);
                var previous = await LoadEffectiveAsync(settingsKey, tenantId, cancellationToken);
                var check = ExtensionFieldsValidator.Validate(definition, previous?.Definition);
                if (!check.IsOk)
                {
                    logger.LogWarning("Extension field definition {Key} for tenant {TenantId} not saved: {Problem} at field {Field}.",
                        settingsKey, tenantId, check.Problem, check.FieldName);
                    return new ExtensionFieldsSaveResult(ExtensionFieldsSaveOutcome.Invalid, check);
                }

                settings.UpdateJsonSetting(settingsKey, null, definition.ToJson());
                logger.LogInformation("Extension field definition {Key} saved for tenant {TenantId}: {Tabs} tab(s), {Fields} field(s).",
                    settingsKey, tenantId, definition.Tabs.Count, definition.AllFields.Count());
                return new ExtensionFieldsSaveResult(ExtensionFieldsSaveOutcome.Saved);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not save the extension field definition {Key}.", settingsKey);
                return new ExtensionFieldsSaveResult(ExtensionFieldsSaveOutcome.Failed);
            }
        }

        private async Task<ExtensionFieldsSource> LoadEffectiveAsync(string settingsKey, int tenantId, CancellationToken cancellationToken)
        {
            var hierarchy = services.GetService<ITenantHierarchy>();
            if (hierarchy == null)
            {
                logger.LogError("ITenantHierarchy is not registered (AddTenantHierarchy), the extension field definition {Key} can not be resolved.", settingsKey);
                return null;
            }

            var rowsReader = services.GetService<ITenantSettingRows>();
            if (rowsReader == null)
            {
                logger.LogError("ITenantSettingRows is not registered (UseTenantSettings of TenantSecurity), the extension field definition {Key} can not be read.", settingsKey);
                return null;
            }

            var lineage = Chain(hierarchy, tenantId);
            var rows = await rowsReader.ReadAsync(settingsKey, lineage, true, cancellationToken);
            for (var level = 0; level < lineage.Count; level++)
            {
                var member = lineage[level];
                var row = rows.FirstOrDefault(r => r.TenantId == member && (level == 0 || r.Inheritable));
                if (row == null || string.IsNullOrWhiteSpace(row.Value))
                {
                    continue;
                }

                // The first hit is the doorstop, also when it is broken: searching above it would silently apply a
                // foreign definition.
                try
                {
                    var definition = ExtensionFieldsDefinition.FromJson(row.Value);
                    if (definition == null)
                    {
                        logger.LogError("Extension field definition {Key} of tenant {TenantId} is JSON null; no extension fields apply.", settingsKey, member);
                        return null;
                    }

                    return new ExtensionFieldsSource(definition, member, hierarchy.NameOf(member));
                }
                catch (JsonException ex)
                {
                    logger.LogError(ex, "Extension field definition {Key} of tenant {TenantId} can not be read; no extension fields apply.", settingsKey, member);
                    return null;
                }
            }

            logger.LogDebug("No extension field definition {Key} for tenant {TenantId} or its ancestors.", settingsKey, tenantId);
            return null;
        }

        /// <summary>The tenant and its ancestors, nearest first, ending below <see cref="ExtensionFieldsOptions.StopBelowTenant"/>.</summary>
        private List<int> Chain(ITenantHierarchy hierarchy, int tenantId)
        {
            var retVal = new List<int> { tenantId };
            var boundary = options.StopBelowTenant;
            if (!string.IsNullOrEmpty(boundary) && string.Equals(hierarchy.NameOf(tenantId), boundary, StringComparison.OrdinalIgnoreCase))
            {
                return retVal;
            }

            foreach (var ancestor in hierarchy.AncestorsOf(tenantId))
            {
                if (!string.IsNullOrEmpty(boundary) && string.Equals(hierarchy.NameOf(ancestor), boundary, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                retVal.Add(ancestor);
            }

            return retVal;
        }
    }
}
