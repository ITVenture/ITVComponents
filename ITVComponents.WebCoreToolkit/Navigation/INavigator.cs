using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Models;

namespace ITVComponents.WebCoreToolkit.Navigation
{
    /// <summary>
    /// A navigation object that provides all required information for navigation
    /// </summary>
    public interface INavigator
    {
        /// <summary>
        /// Gets the Navigation-Collection for this site
        /// </summary>
        ICollection<NavigationMenu> SiteNavigation { get; }

        /// <summary>
        /// Gets the navigation entry that matches the current request path (the deepest active node), or null
        /// when the current page has no navigation entry. Its <see cref="NavigationMenu.MetadataValues"/> expose
        /// the per-entry metadata for the current page (e.g. a context-help slug).
        /// </summary>
        NavigationMenu SelectedNavigationItem { get; }

        /// <summary>
        /// Runs the counter queries again (<see cref="NavigationMenu.CounterQueryName"/>) - for the entries of one
        /// module, or for all entries with a counter when <paramref name="moduleUrl"/> is null - without rebuilding
        /// the menu, and recalculates the <c>"..."</c> of their parents. Raises <see cref="CountersChanged"/> when
        /// a number changed. Does nothing before the menu was built: nothing is shown yet.
        /// </summary>
        /// <param name="moduleUrl">the module whose number to recount, or null for all</param>
        /// <returns>true when a number changed</returns>
        bool RefreshCounters(string moduleUrl = null) => false;

        /// <summary>
        /// Whether the built menu shows a number for the given module - the cheap check before
        /// <see cref="RefreshCounters"/>.
        /// </summary>
        /// <param name="moduleUrl">the module url</param>
        /// <returns>true when an entry of that module has a counter query</returns>
        bool HasCounter(string moduleUrl) => false;

        /// <summary>
        /// Raised by <see cref="RefreshCounters"/> when a number changed. The menu component redraws on it.
        /// </summary>
        event EventHandler CountersChanged
        {
            add { }
            remove { }
        }
    }
}
