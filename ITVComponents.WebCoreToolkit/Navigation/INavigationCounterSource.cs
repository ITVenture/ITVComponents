namespace ITVComponents.WebCoreToolkit.Navigation
{
    /// <summary>
    /// Optionally implemented by an <see cref="INavigationBuilder"/> whose menu entries carry numbers: runs one
    /// counter query again, so the <see cref="INavigator"/> can recount without rebuilding the menu.
    /// </summary>
    public interface INavigationCounterSource
    {
        /// <summary>
        /// Runs the counter query and returns its first row as text, or null for "no number" (no row, or the query
        /// failed - which the implementation logs).
        /// </summary>
        /// <param name="counterQueryName">the name of the counter query (<see cref="Models.NavigationMenu.CounterQueryName"/>)</param>
        /// <returns>the number as text, or null</returns>
        string ReadCounter(string counterQueryName);
    }
}
