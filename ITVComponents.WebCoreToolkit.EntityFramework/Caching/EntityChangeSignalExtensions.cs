using System;
using ITVComponents.WebCoreToolkit.Backplane;
using ITVComponents.WebCoreToolkit.Caching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ITVComponents.WebCoreToolkit.EntityFramework.Caching
{
    /// <summary>
    /// Registers the EF-backed change-signal - without knowing what the topics are about.
    /// </summary>
    public static class EntityChangeSignalExtensions
    {
        /// <summary>
        /// Registers <see cref="EntityChangeSignal{TContext}"/> as the implementation of
        /// <see cref="IEntityChangeSignal{TContext}"/> and - for the given context - also as the
        /// context-agnostic <see cref="IEntityChangeSignal"/>.
        /// </summary>
        /// <typeparam name="TContext">the context that answers the non-generic signal</typeparam>
        /// <param name="services">the services-collection to register in</param>
        /// <returns>the same services-collection</returns>
        /// <remarks>
        /// <para>
        /// Die Registrierung ist <b>offen generisch</b>: damit ist das Signal fuer JEDEN Kontext
        /// aufloesbar, sobald es fuer ihn einen <c>IEntityWriteTracker&lt;TContext&gt;</c> gibt - fuer den
        /// Workflow-Kontext also genauso wie fuer den Security-Kontext. Themen bringt jeder Verbraucher
        /// selbst mit (<c>EntitySignalOptions&lt;TContext&gt;</c>); diese Methode legt keine fest.
        /// </para>
        /// <para>
        /// Der nicht-generische Alias ist fuer die Verbraucher, die den Kontext nicht benennen koennen
        /// (Navigation, Berechtigungs-Bereich, <c>EntityChangeRefresher</c>). Er kann nur EINEM Kontext
        /// gehoeren - deshalb steht er hier als Typ-Argument und nicht implizit fest.
        /// </para>
        /// <para>
        /// Ohne aktiven Schreib-Verfolger bleibt das Signal ein stiller No-op (es meldet
        /// <c>DateTime.MinValue</c> und loest nie aus) - das ist beabsichtigt: die puffernden Verbraucher
        /// fallen damit auf ihr TTL-Verhalten zurueck.
        /// </para>
        /// </remarks>
        public static IServiceCollection AddEntityChangeSignal<TContext>(this IServiceCollection services)
            where TContext : DbContext
        {
            services.AddEntityChangeSignal();
            services.TryAddSingleton<IEntityChangeSignal>(sp => sp.GetRequiredService<IEntityChangeSignal<TContext>>());
            return services;
        }

        /// <summary>
        /// Registers the signal for every context - <b>without</b> claiming the context-agnostic
        /// <see cref="IEntityChangeSignal"/>.
        /// </summary>
        /// <param name="services">the services-collection to register in</param>
        /// <returns>the same services-collection</returns>
        /// <remarks>
        /// Der Weg fuer jeden Kontext, der <b>nicht</b> der Kontext der kontext-blinden Verbraucher ist -
        /// zum Beispiel den Workflow-Kontext. Den nicht-generischen Alias darf er nicht beanspruchen: er
        /// wird per <c>TryAdd</c> registriert, also gewinnt schlicht der erste Anmelder. Waere das der
        /// Workflow-Kontext, haengen Navigation und Berechtigungs-Puffer danach still am falschen Signal
        /// und werden nie mehr ungueltig - ein Fehler, den man an der Oberflaeche als "Rechte ziehen nicht"
        /// erlebt und an ganz anderer Stelle sucht.
        /// </remarks>
        public static IServiceCollection AddEntityChangeSignal(this IServiceCollection services)
        {
            services.TryAddSingleton(typeof(IEntityChangeSignal<>), typeof(EntityChangeSignal<>));
            return services;
        }

        /// <summary>
        /// Tells the change signal of <typeparamref name="TContext"/> how to obtain the context's EF model, for a
        /// context that is not registered in DI (e.g. created by the plugin factory). Usually not needed: the write
        /// tracker hands the model over at the first save. It is needed where writes can arrive before this instance
        /// saved anything itself - replayed writes from other instances (<see cref="UseEntityWriteBackplane{TContext}"/>).
        /// </summary>
        /// <typeparam name="TContext">the context</typeparam>
        /// <param name="services">the services-collection to register in</param>
        /// <param name="modelFactory">builds the model, e.g. from a design-time instance that needs no connection</param>
        /// <returns>the same services-collection</returns>
        public static IServiceCollection UseEntitySignalModel<TContext>(this IServiceCollection services,
            Func<IServiceProvider, Microsoft.EntityFrameworkCore.Metadata.IModel> modelFactory)
            where TContext : DbContext
        {
            services.AddSingleton(new EntitySignalModelSource<TContext>(modelFactory));
            return services;
        }

        /// <summary>
        /// Carries the writes of <typeparamref name="TContext"/> to the other instances of the application over the
        /// host's <see cref="IChangeBackplane"/> (a singleton the host registers), and replays theirs here. Needed
        /// once an application runs on several nodes: without it, every buffer, the menu and every change-driven
        /// re-render only see the writes of their own node. Call it once per context whose writes matter - at least
        /// for the security context; the context needs the entity write tracker.
        /// </summary>
        /// <typeparam name="TContext">the context whose writes travel</typeparam>
        /// <param name="services">the services-collection to register in</param>
        /// <returns>the same services-collection</returns>
        public static IServiceCollection UseEntityWriteBackplane<TContext>(this IServiceCollection services)
            where TContext : DbContext
        {
            services.TryAddSingleton<BackplaneNode>();
            services.AddSingleton<IHostedService, EntityWriteBackplaneBridge<TContext>>();
            return services;
        }
    }
}
