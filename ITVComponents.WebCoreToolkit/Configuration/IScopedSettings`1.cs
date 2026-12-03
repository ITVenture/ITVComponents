namespace ITVComponents.WebCoreToolkit.Configuration
{
    /// <summary>
    /// Injects Scope-driven settings with a specific settings-type
    /// </summary>
    /// <typeparam name="TSettings">the demanded settings-type</typeparam>
    public interface IScopedSettings<TSettings> where TSettings : class, new()
    {
        /// <summary>
        /// Gets the deserialized Settings-value. If it is not configured, an object is constructed, using the Default-Constructor.
        /// </summary>
        TSettings Value { get; }

        /// <summary>
        /// Gets the deserialized Settings-value. If it is not configured, null is returned (-> default(TSettings)).
        /// </summary>
        TSettings ValueOrDefault { get; }

        /// <summary>
        /// Gets the deserialized Settings-value. If it is not configured, an object is constructed, using the Default-Constructor.
        /// </summary>
        TSettings GetValue(string explicitSettingName);

        /// <summary>
        /// Gets the deserialized Settings-value. If it is not configured, null is returned (-> default(TSettings)).
        /// </summary>
        TSettings GetValueOrDefault(string explicitSettingName);

        /// <summary>
        /// Sets the value of this settings item for the current scope
        /// </summary>
        /// <param name="newValue">the value to write for the setting represented by this object</param>
        /// <param name="inheritance">whether the setting, if this write creates it, is inherited by child tenants. An existing setting keeps its flag</param>
        void Update(TSettings newValue, SettingInheritance inheritance = SettingInheritance.Default);

        /// <summary>
        /// Sets the value of this settings item for the current scope and encrypts string values that are prefixed with "encrypt:"
        /// </summary>
        /// <param name="newValue">the value to write for the setting represented by this object</param>
        /// <param name="useTenantEncryption">which key encrypts the "encrypt:"-prefixed values: true = the key of the current tenant, false = the global key</param>
        /// <param name="inheritance">whether the setting, if this write creates it, is inherited by child tenants. An existing setting keeps its flag</param>
        void Update(TSettings newValue, bool useTenantEncryption, SettingInheritance inheritance = SettingInheritance.Default);

        /// <summary>
        /// Sets the value of this settings item under an explicit setting name for the current scope
        /// </summary>
        /// <param name="explicitSettingName">the key to write instead of the one derived from the settings type</param>
        /// <param name="newValue">the value to write for the setting represented by this object</param>
        /// <param name="inheritance">whether the setting, if this write creates it, is inherited by child tenants. An existing setting keeps its flag</param>
        void Update(string explicitSettingName, TSettings newValue, SettingInheritance inheritance = SettingInheritance.Default);

        /// <summary>
        /// Sets the value of this settings item under an explicit setting name for the current scope and encrypts string values that are prefixed with "encrypt:"
        /// </summary>
        /// <param name="explicitSettingName">the key to write instead of the one derived from the settings type</param>
        /// <param name="newValue">the value to write for the setting represented by this object</param>
        /// <param name="useTenantEncryption">which key encrypts the "encrypt:"-prefixed values: true = the key of the current tenant, false = the global key</param>
        /// <param name="inheritance">whether the setting, if this write creates it, is inherited by child tenants. An existing setting keeps its flag</param>
        void Update(string explicitSettingName, TSettings newValue, bool useTenantEncryption, SettingInheritance inheritance = SettingInheritance.Default);
    }
}
