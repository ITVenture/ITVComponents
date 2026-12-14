namespace ITVComponents.WebCoreToolkit.Net.TelerikUi.AdminViews.Options
{
    public class NetUiPartOptions
    {
        public string TenantParam { get; set; }
        
        public bool WithTenants { get; set; }

        public bool WithoutTenants { get; set; }

        public bool WithAreas { get;set; }

        public bool WithoutAreas { get; set; } = true;

        public bool WithSecurity { get; set; } = true;

        public bool WithoutSecurity { get; set; } = false;

        public bool UseFilteredForeignKeys { get; set; } = false;
        public bool UseViews { get; set; } = false;
        public bool UseValidationAdapters { get; set; } = false;

        public bool UseScriptLocalization { get; set; } = false;
        public string? LayoutPage { get; set; }
        public bool UseHealthView { get; set; } = false;
        public bool UseControllerView { get; set; } = false;

        public bool UseViewsView { get; set; } = false;

        public bool UseTagHelperView { get; set; } = false;

        public bool UseViewComponentView { get; set; }
        public bool RegisterHub { get; set; }

        /// <summary>
        /// Set when the SignalR hub itself is scaled out (Redis backplane, Azure SignalR): then the instance where a
        /// module data change arose reaches every browser alone, and changes arriving from other instances over
        /// the change backplane are not sent to the hub a second time. Leave it off with sticky sessions and no
        /// SignalR backplane - then every instance serves the browsers connected to it.
        /// </summary>
        public bool HubHasBackplane { get; set; }
    }
}
