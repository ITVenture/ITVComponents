using System;

namespace ITVComponents.Scripting.CScript.Core.Native.Direct
{
    /// <summary>
    /// A script uses something the direct translation into an expression tree does not support
    /// </summary>
    public sealed class NotTranslatableException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NotTranslatableException"/> class
        /// </summary>
        /// <param name="construct">what could not be translated, phrased to complete "the script uses ..."</param>
        public NotTranslatableException(string construct)
            : base($"The script cannot be run directly: it uses {construct}.")
        {
            Construct = construct;
        }

        /// <summary>
        /// Gets what could not be translated
        /// </summary>
        public string Construct { get; }
    }
}
