using System;

namespace ITVComponents.Reporting.Model
{
    /// <summary>
    /// Marks a text property whose values come from the host, e.g. the names of stored queries. The designer offers the values
    /// of the provider in a list and lets it react to a choice (<see cref="Design.ReportChoiceProvider"/>)
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, Inherited = true)]
    public sealed class ReportChoicesAttribute : Attribute
    {
        /// <summary>
        /// Initializes a new instance
        /// </summary>
        /// <param name="providerType">a type deriving from <see cref="Design.ReportChoiceProvider"/>; the designer creates it with
        /// the services of the host (constructor injection)</param>
        public ReportChoicesAttribute(Type providerType)
        {
            ProviderType = providerType ?? throw new ArgumentNullException(nameof(providerType));
        }

        /// <summary>Gets the type of the provider</summary>
        public Type ProviderType { get; }

        /// <summary>Gets or sets whether a value that is not in the list can be entered (default true)</summary>
        public bool AllowFreeText { get; set; } = true;
    }
}
