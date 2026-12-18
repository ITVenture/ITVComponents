using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.Reporting.Model;

namespace ITVComponents.Reporting.Design
{
    /// <summary>
    /// A value offered for a property marked with <see cref="ReportChoicesAttribute"/>
    /// </summary>
    /// <param name="Value">the value that is stored</param>
    /// <param name="Label">the text shown; null shows the value</param>
    /// <param name="Description">an explanation, shown below the label; null for none</param>
    public sealed record ReportChoice(string Value, string Label = null, string Description = null);

    /// <summary>
    /// What a <see cref="ReportChoiceProvider"/> works on: the property of an object of the report being designed
    /// </summary>
    public sealed class ReportChoiceContext
    {
        /// <summary>
        /// Initializes a new instance
        /// </summary>
        public ReportChoiceContext(ReportDesignModel model, object owner, PropertyInfo property, IServiceProvider services, CancellationToken cancellation = default)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            Owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Property = property ?? throw new ArgumentNullException(nameof(property));
            Services = services;
            Cancellation = cancellation;
        }

        /// <summary>Gets the design model; changes go through it so they can be undone</summary>
        public ReportDesignModel Model { get; }

        /// <summary>Gets the object whose property is edited</summary>
        public object Owner { get; }

        /// <summary>Gets the property</summary>
        public PropertyInfo Property { get; }

        /// <summary>Gets the services of the host; null when the designer has none</summary>
        public IServiceProvider Services { get; }

        /// <summary>Gets the cancellation of the operation</summary>
        public CancellationToken Cancellation { get; }
    }

    /// <summary>
    /// Supplies the values of a property marked with <see cref="ReportChoicesAttribute"/> and applies a chosen one. The designer
    /// creates it with the services of the host, so a derived class can take services in its constructor
    /// </summary>
    public abstract class ReportChoiceProvider
    {
        /// <summary>
        /// Gets the values to offer
        /// </summary>
        public abstract Task<IReadOnlyList<ReportChoice>> GetChoicesAsync(ReportChoiceContext context);

        /// <summary>
        /// Applies a chosen (or entered) value. The default sets the property; override it to change more at once (e.g. fill in
        /// the arguments of a query), inside <see cref="ReportDesignModel.Batch"/> so it is undone as one step
        /// </summary>
        /// <param name="context">the property</param>
        /// <param name="value">the value; null when it was cleared</param>
        public virtual Task ChooseAsync(ReportChoiceContext context, string value)
        {
            context.Model.SetValue(context.Owner, context.Property, value);
            return Task.CompletedTask;
        }
    }
}
