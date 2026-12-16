namespace ITVComponents.Reporting.Execution
{
    /// <summary>
    /// Evaluates the expressions of a report: data sources of loops, conditions, the placeholders of texts
    /// </summary>
    /// <remarks>
    /// The engine does not depend on one expression language. <see cref="PathExpressionEvaluator"/> reads values along
    /// member paths; an evaluator on the C# translation of CScript (checked against a policy) follows separately
    /// </remarks>
    public interface IExpressionEvaluator
    {
        /// <summary>
        /// Evaluates an expression
        /// </summary>
        /// <param name="expression">the expression</param>
        /// <param name="scope">the variables visible at this point</param>
        /// <param name="context">the execution context (services, culture)</param>
        /// <returns>the value</returns>
        object Evaluate(string expression, ReportScope scope, ReportExecutionContext context);
    }
}
