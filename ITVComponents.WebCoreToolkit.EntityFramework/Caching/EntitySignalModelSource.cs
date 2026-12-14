using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ITVComponents.WebCoreToolkit.EntityFramework.Caching
{
    /// <summary>
    /// Supplies the EF model of <typeparamref name="TContext"/> to its <see cref="EntityChangeSignal{TContext}"/>
    /// when the context is not resolvable from DI and the instance may see writes before it saved one itself - e.g. a
    /// node behind a change backplane that only receives replayed writes. Registered through
    /// <see cref="EntityChangeSignalExtensions.UseEntitySignalModel{TContext}"/>.
    /// </summary>
    /// <typeparam name="TContext">the context</typeparam>
    public sealed class EntitySignalModelSource<TContext> where TContext : DbContext
    {
        private readonly Func<IServiceProvider, IModel> factory;

        /// <summary>
        /// Initializes a new instance of the <see cref="EntitySignalModelSource{TContext}"/> class.
        /// </summary>
        /// <param name="factory">builds the model, e.g. from a design-time instance that needs no connection</param>
        public EntitySignalModelSource(Func<IServiceProvider, IModel> factory)
        {
            this.factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        /// <summary>
        /// Builds the model.
        /// </summary>
        /// <param name="services">a scope's services</param>
        /// <returns>the model, or null</returns>
        public IModel GetModel(IServiceProvider services) => factory(services);
    }
}
