using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ITVComponents.Scripting.CScript.ScriptValues;
using ITVComponents.Scripting.CScript.Security;

namespace ITVComponents.Scripting.CScript.Optimization
{
    public interface IScriptSymbol
    {
        void SetPreferredExecutor(IExecutor executor);

        /// <summary>
        /// Fuehrt den gespeicherten Executor aus, sofern er unter derselben Policy-Instanz entstanden ist.
        /// </summary>
        /// <remarks>
        /// Der Executor wurde unter der Policy des Laufs geprueft, in dem er entstand. Der Cache haengt am
        /// gepufferten Baum und ueberlebt den Lauf - unter einer anderen Policy darf er deshalb nicht
        /// greifen, sonst entfiele die Pruefung.
        /// </remarks>
        object InvokeExecutor(object value, ScriptValue[] arguments, bool bypassCompatibilityCheck, ScriptingPolicy policy, out bool success);

        bool CanInvokeExecutor(object value, ScriptValue[] arguments, bool bypassCompatibilityCheck, ScriptingPolicy policy);
    }
}
