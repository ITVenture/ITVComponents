using System;

namespace ITVComponents.Reporting.Model
{
    /// <summary>
    /// Marks a text property of an element that holds an expression or a text with placeholders. The designer edits it with
    /// completion and checks it against the variables visible at the element
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, Inherited = true)]
    public sealed class ReportExpressionAttribute : Attribute
    {
        /// <summary>
        /// Initializes a new instance
        /// </summary>
        /// <param name="kind">how the text is read</param>
        public ReportExpressionAttribute(ReportExpressionKind kind = ReportExpressionKind.Expression)
        {
            Kind = kind;
        }

        /// <summary>Gets how the text is read</summary>
        public ReportExpressionKind Kind { get; }
    }

    /// <summary>
    /// How the text of a <see cref="ReportExpressionAttribute"/> property is read
    /// </summary>
    public enum ReportExpressionKind
    {
        /// <summary>The whole text is one expression (e.g. <c>Customer.Name</c>)</summary>
        Expression,

        /// <summary>A text with placeholders <c>{expression}</c> or <c>{expression:format}</c> (<see cref="Execution.TextTemplate"/>)</summary>
        Template
    }
}
