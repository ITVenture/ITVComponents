using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using ITVComponents.Scripting.CScript.Core.Native.Collectible;
using ITVComponents.Scripting.CScript.Exceptions;
using ITVComponents.Scripting.CScript.Security;
using ITVComponents.Scripting.CScript.Security.Restrictions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Scripting;
using Microsoft.CodeAnalysis.Scripting.Hosting;
using LinqExpression = System.Linq.Expressions.Expression;

namespace ITVComponents.Scripting.CScript.Core.Native.Direct
{
    /// <summary>
    /// Translates a roslyn script compilation into an expression tree, so the script runs without an assembly being
    /// emitted and loaded
    /// </summary>
    /// <remarks>
    /// <para>
    /// Roslyn binds the script as usual; the translation walks the bound tree (<see cref="IOperation"/>) and builds
    /// the same operations with <see cref="System.Linq.Expressions"/>. Lambdas the compiler converts to
    /// <see cref="Expression{TDelegate}"/> become quoted lambdas - built the way the C# compiler builds expression
    /// trees, so LINQ providers like Entity Framework see the same shapes.
    /// </para>
    /// <para>
    /// Anonymous types get runtime types from <see cref="AnonymousTypes"/>. What is not supported raises a
    /// <see cref="NotTranslatableException"/> naming the construct: dynamic, await, local functions,
    /// try/using/lock/switch, goto and the like. Code with compile errors
    /// raises a <see cref="CompilationErrorException"/>, as compiling it would.
    /// </para>
    /// </remarks>
    public static class ScriptTranslator
    {
        private static readonly InteractiveAssemblyLoader CompileOnlyLoader = new InteractiveAssemblyLoader();

        /// <summary>
        /// Builds the compilation of a script, as the scripting API would compile it
        /// </summary>
        /// <typeparam name="TResult">the type of the value the script yields</typeparam>
        /// <param name="code">the script text</param>
        /// <param name="options">the compiler options</param>
        /// <param name="globalsType">the type of the globals-object, or null</param>
        /// <returns>the compilation</returns>
        public static Compilation CreateCompilation<TResult>(string code, ScriptOptions options, Type globalsType)
        {
            return CSharpScript.Create<TResult>(code, options, globalsType, CompileOnlyLoader).GetCompilation();
        }

        /// <summary>
        /// Translates a script compilation into a runnable script
        /// </summary>
        /// <param name="compilation">the script compilation</param>
        /// <param name="globalsType">the type of the globals-object, or null when the script has none</param>
        /// <param name="resultType">the type of the value the script yields</param>
        /// <param name="description">what the script is, for diagnostics</param>
        /// <returns>the script</returns>
        /// <exception cref="NotTranslatableException">the script uses something the translation does not support</exception>
        /// <exception cref="CompilationErrorException">the script has compile errors</exception>
        public static DirectScript Translate(Compilation compilation, Type globalsType, Type resultType, string description)
        {
            return Translate(compilation, globalsType, resultType, description, null);
        }

        /// <summary>
        /// Translates a script compilation into a runnable script, checking every type and member it uses against a policy
        /// </summary>
        /// <param name="compilation">the script compilation</param>
        /// <param name="globalsType">the type of the globals-object, or null when the script has none</param>
        /// <param name="resultType">the type of the value the script yields</param>
        /// <param name="description">what the script is, for diagnostics</param>
        /// <param name="policy">the policy the script must keep, or null for none</param>
        /// <returns>the script</returns>
        /// <exception cref="NotTranslatableException">the script uses something the translation does not support</exception>
        /// <exception cref="ScriptSecurityException">the script uses something the policy denies</exception>
        /// <exception cref="CompilationErrorException">the script has compile errors</exception>
        public static DirectScript Translate(Compilation compilation, Type globalsType, Type resultType, string description, ScriptingPolicy policy)
        {
            var lambda = TranslateToLambda(compilation, globalsType, resultType, policy);
            return new DirectScript(lambda.Compile(), description);
        }

        /// <summary>
        /// Translates a script compilation into a lambda taking the globals-object and yielding the script value
        /// </summary>
        /// <param name="compilation">the script compilation</param>
        /// <param name="globalsType">the type of the globals-object, or null when the script has none</param>
        /// <param name="resultType">the type of the value the script yields</param>
        /// <returns>the lambda</returns>
        public static Expression<Func<object, object>> TranslateToLambda(Compilation compilation, Type globalsType, Type resultType)
        {
            return TranslateToLambda(compilation, globalsType, resultType, null);
        }

        /// <summary>
        /// Translates a script compilation into a lambda, checking every type and member it uses against a policy
        /// </summary>
        /// <param name="compilation">the script compilation</param>
        /// <param name="globalsType">the type of the globals-object, or null when the script has none</param>
        /// <param name="resultType">the type of the value the script yields</param>
        /// <param name="policy">the policy the script must keep, or null for none</param>
        /// <returns>the lambda</returns>
        /// <remarks>
        /// The check runs on what roslyn bound, so it sees every member the code really uses, also those that do not show
        /// in its text (extension methods behind <c>.Where(...)</c>, operators, user-defined conversions). Members of
        /// anonymous types, tuples and arrays, and the reads of typed <c>Global.X</c>, are not checked
        /// </remarks>
        public static Expression<Func<object, object>> TranslateToLambda(Compilation compilation, Type globalsType, Type resultType, ScriptingPolicy policy)
        {
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
            if (errors.Length != 0)
            {
                throw new CompilationErrorException(string.Join(Environment.NewLine, errors), errors);
            }

            compilation = ReturnTrailingExpression(compilation, resultType);
            return new Translation(compilation, globalsType, policy).Run();
        }

        /// <summary>
        /// A trailing expression (without semicolon) is the value of a script. The bound tree does not show its
        /// conversion to the result type - a lambda there would even stay unbound. Turning it into an explicit return
        /// makes the conversion visible
        /// </summary>
        private static Compilation ReturnTrailingExpression(Compilation compilation, Type resultType)
        {
            var tree = compilation.SyntaxTrees.Last();
            var root = (CompilationUnitSyntax)tree.GetRoot();
            if (resultType == typeof(object)
                || root.Members.LastOrDefault() is not GlobalStatementSyntax { Statement: ExpressionStatementSyntax { SemicolonToken.IsMissing: true } trailing })
            {
                return compilation;
            }

            if (!GlobalAccessRewriter.TryGetTypeName(resultType, new HashSet<Assembly>(), out var typeName))
            {
                throw new NotTranslatableException($"a result type that cannot be named in code ({resultType})");
            }

            var returnStatement = SyntaxFactory.ParseStatement($"return ({typeName})({trailing.Expression.ToFullString()});")
                .WithLeadingTrivia(trailing.GetLeadingTrivia());
            var newTree = tree.WithRootAndOptions(root.ReplaceNode(trailing, returnStatement), tree.Options);
            var retVal = compilation.ReplaceSyntaxTree(tree, newTree);
            var errors = retVal.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length != 0)
            {
                throw new NotTranslatableException($"a trailing expression that cannot be returned explicitly ({errors[0].GetMessage()})");
            }

            return retVal;
        }

        /// <summary>
        /// One translation of one script
        /// </summary>
        private sealed class Translation
        {
            private static readonly MethodInfo ConcatObjects = typeof(string).GetMethod(nameof(string.Concat), new[] { typeof(object), typeof(object) });
            private static readonly MethodInfo ConcatStrings = typeof(string).GetMethod(nameof(string.Concat), new[] { typeof(string), typeof(string) });
            private static readonly MethodInfo CreateDelegateMethod = typeof(MethodInfo).GetMethod(nameof(MethodInfo.CreateDelegate), new[] { typeof(Type), typeof(object) });

            private readonly Compilation compilation;
            private readonly SemanticModel model;
            private readonly SymbolResolver resolver;
            private readonly Type globalsType;
            private readonly ScriptingPolicy policy;
            private readonly ParameterExpression globalsParameter = LinqExpression.Parameter(typeof(object), "globals");
            private readonly ParameterExpression host;
            private readonly Dictionary<ISymbol, ParameterExpression> variables = new(SymbolEqualityComparer.Default);
            private readonly Dictionary<ILabelSymbol, LabelTarget> labels = new(SymbolEqualityComparer.Default);
            private readonly Stack<List<ParameterExpression>> scopes = new();
            private readonly Stack<LabelTarget> returnTargets = new();
            private readonly Stack<LinqExpression> conditionalInstances = new();
            private IOperation current;

            public Translation(Compilation compilation, Type globalsType, ScriptingPolicy policy)
            {
                this.compilation = compilation;
                this.globalsType = globalsType;
                this.policy = policy;
                model = compilation.GetSemanticModel(compilation.SyntaxTrees.Last());
                resolver = new SymbolResolver(compilation);
                host = globalsType != null ? LinqExpression.Variable(globalsType, "host") : null;
            }

            public Expression<Func<object, object>> Run()
            {
                var root = (CompilationUnitSyntax)model.SyntaxTree.GetRoot();
                var returnTarget = LinqExpression.Label(typeof(object), "result");
                returnTargets.Push(returnTarget);
                scopes.Push(new List<ParameterExpression>());
                var body = new List<LinqExpression>();
                if (host != null)
                {
                    scopes.Peek().Add(host);
                    body.Add(LinqExpression.Assign(host, LinqExpression.Convert(globalsParameter, globalsType)));
                }

                try
                {
                    foreach (var member in root.Members)
                    {
                        switch (member)
                        {
                            case FieldDeclarationSyntax field:
                                foreach (var declarator in field.Declaration.Variables)
                                {
                                    var symbol = model.GetDeclaredSymbol(declarator) ?? throw new NotTranslatableException($"the declaration of {declarator.Identifier}, which roslyn does not resolve");
                                    var variable = Variable(symbol);
                                    if (declarator.Initializer != null && model.GetOperation(declarator.Initializer) is IFieldInitializerOperation initializer)
                                    {
                                        body.Add(LinqExpression.Assign(variable, ConvertTo(Expr(initializer.Value), variable.Type)));
                                    }
                                }

                                break;
                            case GlobalStatementSyntax { Statement: ExpressionStatementSyntax { SemicolonToken.IsMissing: true } trailing } when member == root.Members.Last()
                                && model.GetOperation(trailing) is IExpressionStatementOperation { Operation.Type: { SpecialType: not SpecialType.System_Void } } trailingOperation:
                                // the trailing expression is the value of the script
                                body.Add(LinqExpression.Return(returnTarget, ConvertTo(Expr(trailingOperation.Operation), typeof(object))));
                                break;
                            case GlobalStatementSyntax statement:
                                body.Add(Statement(model.GetOperation(statement.Statement), statement.Statement));
                                break;
                            default:
                                throw new NotTranslatableException($"a {member.Kind()} declaration");
                        }
                    }
                }
                catch (NotTranslatableException ex) when (current != null && !ex.Construct.Contains("«", StringComparison.Ordinal))
                {
                    throw new NotTranslatableException($"{ex.Construct} at «{Excerpt(current.Syntax)}»");
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    throw new NotTranslatableException($"a construct the expression tree rejects ({ex.Message}) at «{Excerpt(current?.Syntax)}»");
                }

                body.Add(LinqExpression.Label(returnTarget, LinqExpression.Constant(null)));
                var block = LinqExpression.Block(typeof(object), scopes.Pop(), body);
                return LinqExpression.Lambda<Func<object, object>>(block, "script", new[] { globalsParameter });
            }

            /// <summary>
            /// Throws when the policy denies a call. The accessor of typed <c>Global.X</c>-reads is part of the host, not of
            /// the script, and stays allowed
            /// </summary>
            private void DemandMethod(MethodInfo method, Type receiverType, TypeAccessMode accessMode)
            {
                if (policy == null || method == null
                    || method.DeclaringType == typeof(NativeScriptObjectHelper) && method.Name == GlobalAccessRewriter.AccessorName)
                {
                    return;
                }

                if (policy.IsDeniedFor(method, receiverType, accessMode))
                {
                    throw Denied($"the method {method.DeclaringType}.{method.Name}");
                }
            }

            /// <summary>
            /// Operators and conversions come with their type: see <see cref="ScriptingPolicy.IsOperatorDeniedFor"/>
            /// </summary>
            private void DemandOperator(MethodInfo method)
            {
                if (policy != null && method != null && policy.IsOperatorDeniedFor(method))
                {
                    throw Denied($"the operator {method.DeclaringType}.{method.Name}");
                }
            }

            private void DemandProperty(PropertyInfo property, Type receiverType, IOperation reference)
            {
                if (policy == null)
                {
                    return;
                }

                var (read, write) = AccessOf(reference);
                var mode = (read ? PropertyAccessMode.Read : PropertyAccessMode.None) | (write ? PropertyAccessMode.Write : PropertyAccessMode.None);
                if (policy.IsDeniedFor(property, receiverType, mode, (property.GetMethod ?? property.SetMethod)?.IsStatic ?? false))
                {
                    throw Denied($"{(write ? "writing" : "reading")} the property {property.DeclaringType}.{property.Name}");
                }
            }

            private void DemandField(FieldInfo field, Type receiverType, IOperation reference)
            {
                if (policy == null)
                {
                    return;
                }

                var (read, write) = AccessOf(reference);
                var mode = (read ? FieldAccessMode.Read : FieldAccessMode.None) | (write ? FieldAccessMode.Write : FieldAccessMode.None);
                if (policy.IsDeniedFor(field, receiverType, mode))
                {
                    throw Denied($"{(write ? "writing" : "reading")} the field {field.DeclaringType}.{field.Name}");
                }
            }

            private void DemandConstruct(Type type)
            {
                if (policy != null && policy.IsDenied(type, TypeAccessMode.Construct, policy.CreateNewInstances))
                {
                    throw Denied($"creating an instance of {type}");
                }
            }

            /// <summary>
            /// typeof(X) is checked like a type literal of CScript: against TypeLoading, or the policy mode when that is not set
            /// </summary>
            private void DemandTypeLiteral(Type type)
            {
                if (policy == null)
                {
                    return;
                }

                var start = policy.TypeLoading != PolicyMode.Default ? policy.TypeLoading : policy.PolicyMode;
                if (policy.IsDenied(type.Assembly, start) || policy.IsDenied(type, TypeAccessMode.Direct, start))
                {
                    throw Denied($"the type {type}");
                }
            }

            private ScriptSecurityException Denied(string what)
            {
                return new ScriptSecurityException($"Access to {what} was denied by policy (at «{Excerpt(current?.Syntax)}»).");
            }

            /// <summary>
            /// Whether a member reference is read, written or both: the target of an assignment is written, the target of a
            /// compound assignment, of ++/-- and a ref-argument is read and written, an out-argument is written
            /// </summary>
            private static (bool Read, bool Write) AccessOf(IOperation reference)
            {
                switch (reference.Parent)
                {
                    case ISimpleAssignmentOperation assignment when assignment.Target == reference:
                        return (false, true);
                    case ICompoundAssignmentOperation compound when compound.Target == reference:
                    case IIncrementOrDecrementOperation:
                        return (true, true);
                    case IArgumentOperation { Parameter.RefKind: RefKind.Out }:
                        return (false, true);
                    case IArgumentOperation { Parameter.RefKind: RefKind.Ref }:
                        return (true, true);
                    default:
                        return (true, false);
                }
            }

            private static string Excerpt(SyntaxNode node)
            {
                var text = node?.ToString().Replace("\r", " ").Replace("\n", " ") ?? "?";
                return text.Length > 80 ? text.Substring(0, 80) + "…" : text;
            }

            #region statements

            private LinqExpression Statement(IOperation operation, SyntaxNode syntax = null)
            {
                if (operation == null)
                {
                    throw new NotTranslatableException($"«{Excerpt(syntax)}», which roslyn does not bind to an operation");
                }

                current = operation;
                switch (operation)
                {
                    case IExpressionStatementOperation expressionStatement:
                        return Expr(expressionStatement.Operation);
                    case IReturnOperation { Kind: OperationKind.Return } returnOperation:
                        var target = returnTargets.Peek();
                        return returnOperation.ReturnedValue == null || target.Type == typeof(void)
                            ? LinqExpression.Return(target, target.Type == typeof(void) ? null : LinqExpression.Default(target.Type))
                            : LinqExpression.Return(target, ConvertTo(Expr(returnOperation.ReturnedValue), target.Type));
                    case IBlockOperation block:
                        return Scoped(block.Locals, () => block.Operations.Select(o => Statement(o)).ToList());
                    case IVariableDeclarationGroupOperation group:
                        return Declarations(group);
                    case IConditionalOperation { WhenTrue: not null } conditional when conditional.Type == null:
                        var test = ConvertTo(Expr(conditional.Condition), typeof(bool));
                        return conditional.WhenFalse == null
                            ? LinqExpression.IfThen(test, Statement(conditional.WhenTrue))
                            : LinqExpression.IfThenElse(test, Statement(conditional.WhenTrue), Statement(conditional.WhenFalse));
                    case IWhileLoopOperation whileLoop:
                        return WhileLoop(whileLoop);
                    case IForLoopOperation forLoop:
                        return ForLoop(forLoop);
                    case IForEachLoopOperation forEachLoop:
                        return ForEachLoop(forEachLoop);
                    case IBranchOperation { BranchKind: BranchKind.Break or BranchKind.Continue } branch:
                        return LinqExpression.Goto(Label(branch.Target));
                    case IThrowOperation throwOperation:
                        return Throw(throwOperation);
                    case IEmptyOperation:
                        return LinqExpression.Empty();
                    default:
                        throw new NotTranslatableException(Describe(operation));
                }
            }

            private LinqExpression Declarations(IVariableDeclarationGroupOperation group)
            {
                var assignments = new List<LinqExpression>();
                foreach (var declaration in group.Declarations)
                {
                    foreach (var declarator in declaration.Declarators)
                    {
                        var variable = Variable(declarator.Symbol);
                        var initializer = declarator.Initializer ?? declaration.Initializer;
                        if (initializer != null)
                        {
                            assignments.Add(LinqExpression.Assign(variable, ConvertTo(Expr(initializer.Value), variable.Type)));
                        }
                    }
                }

                return assignments.Count == 0 ? LinqExpression.Empty() : LinqExpression.Block(typeof(void), assignments);
            }

            private LinqExpression WhileLoop(IWhileLoopOperation loop)
            {
                var exit = Label(loop.ExitLabel);
                var next = Label(loop.ContinueLabel);
                return Scoped(loop.Locals, () =>
                {
                    var condition = ConvertTo(Expr(loop.Condition), typeof(bool));
                    if (loop.ConditionIsUntil)
                    {
                        condition = LinqExpression.Not(condition);
                    }

                    var body = Statement(loop.Body);
                    return new List<LinqExpression>
                    {
                        loop.ConditionIsTop
                            ? LinqExpression.Loop(LinqExpression.IfThenElse(condition, LinqExpression.Block(body, LinqExpression.Label(next)), LinqExpression.Break(exit)), exit)
                            : LinqExpression.Loop(LinqExpression.Block(body, LinqExpression.Label(next), LinqExpression.IfThen(LinqExpression.Not(condition), LinqExpression.Break(exit))), exit)
                    };
                });
            }

            private LinqExpression ForLoop(IForLoopOperation loop)
            {
                var exit = Label(loop.ExitLabel);
                var next = Label(loop.ContinueLabel);
                return Scoped(loop.Locals, () =>
                {
                    var retVal = loop.Before.Select(o => Statement(o)).ToList();
                    var condition = loop.Condition != null ? ConvertTo(Expr(loop.Condition), typeof(bool)) : LinqExpression.Constant(true);
                    var iteration = new List<LinqExpression> { Statement(loop.Body), LinqExpression.Label(next) };
                    iteration.AddRange(loop.AtLoopBottom.Select(o => Statement(o)));
                    retVal.Add(LinqExpression.Loop(LinqExpression.IfThenElse(condition, LinqExpression.Block(typeof(void), iteration), LinqExpression.Break(exit)), exit));
                    return retVal;
                });
            }

            private LinqExpression ForEachLoop(IForEachLoopOperation loop)
            {
                if (loop.IsAsynchronous || loop.LoopControlVariable is not IVariableDeclaratorOperation control)
                {
                    throw new NotTranslatableException(loop.IsAsynchronous ? "await foreach" : "a deconstructing foreach");
                }

                var exit = Label(loop.ExitLabel);
                var next = Label(loop.ContinueLabel);

                // the collection is shown converted to the interface foreach uses; enumerate the actual type instead
                var collectionOperation = loop.Collection is IConversionOperation { IsImplicit: true, Conversion.IsUserDefined: false } conversion ? conversion.Operand : loop.Collection;
                var collection = Expr(collectionOperation);
                return Scoped(ImmutableArray<ILocalSymbol>.Empty, () =>
                {
                    ParameterExpression item = null;
                    LinqExpression Iteration(LinqExpression currentValue)
                    {
                        return Scoped(loop.Locals, () =>
                        {
                            item = Variable(control.Symbol);
                            return new List<LinqExpression> { LinqExpression.Assign(item, ConvertTo(currentValue, item.Type)), Statement(loop.Body), LinqExpression.Label(next) };
                        });
                    }

                    if (collection.Type.IsSZArray)
                    {
                        var array = LinqExpression.Variable(collection.Type, "array");
                        var index = LinqExpression.Variable(typeof(int), "index");
                        scopes.Peek().Add(array);
                        scopes.Peek().Add(index);
                        return new List<LinqExpression>
                        {
                            LinqExpression.Assign(array, collection),
                            LinqExpression.Assign(index, LinqExpression.Constant(0)),
                            LinqExpression.Loop(
                                LinqExpression.IfThenElse(
                                    LinqExpression.LessThan(index, LinqExpression.ArrayLength(array)),
                                    LinqExpression.Block(Iteration(LinqExpression.ArrayIndex(array, index)), LinqExpression.PreIncrementAssign(index)),
                                    LinqExpression.Break(exit)),
                                exit)
                        };
                    }

                    var getEnumerator = FindMethod(collection.Type, "GetEnumerator")
                                        ?? throw new NotTranslatableException($"foreach over {collection.Type}, which has no GetEnumerator");
                    var enumeratorType = getEnumerator.ReturnType;
                    var moveNext = FindMethod(enumeratorType, "MoveNext") ?? throw new NotTranslatableException($"foreach with the enumerator {enumeratorType}, which has no MoveNext");
                    var currentProperty = FindProperty(enumeratorType, "Current") ?? throw new NotTranslatableException($"foreach with the enumerator {enumeratorType}, which has no Current");
                    var enumerator = LinqExpression.Variable(enumeratorType, "enumerator");
                    scopes.Peek().Add(enumerator);
                    var instance = getEnumerator.DeclaringType != null && getEnumerator.DeclaringType.IsInterface && !getEnumerator.DeclaringType.IsAssignableFrom(collection.Type) ? collection : collection;
                    var loopExpression = LinqExpression.Loop(
                        LinqExpression.IfThenElse(
                            LinqExpression.Call(AsDeclaring(enumerator, moveNext), moveNext),
                            Iteration(LinqExpression.Property(AsDeclaring(enumerator, currentProperty.GetMethod), currentProperty)),
                            LinqExpression.Break(exit)),
                        exit);
                    LinqExpression dispose = null;
                    if (typeof(IDisposable).IsAssignableFrom(enumeratorType))
                    {
                        dispose = LinqExpression.Call(LinqExpression.Convert(enumerator, typeof(IDisposable)), typeof(IDisposable).GetMethod(nameof(IDisposable.Dispose)));
                        if (!enumeratorType.IsValueType)
                        {
                            dispose = LinqExpression.IfThen(LinqExpression.ReferenceNotEqual(enumerator, LinqExpression.Constant(null, enumeratorType)), dispose);
                        }
                    }
                    else if (!enumeratorType.IsValueType && !enumeratorType.IsSealed)
                    {
                        var disposable = LinqExpression.Variable(typeof(IDisposable), "disposable");
                        dispose = LinqExpression.Block(new[] { disposable },
                            LinqExpression.Assign(disposable, LinqExpression.TypeAs(enumerator, typeof(IDisposable))),
                            LinqExpression.IfThen(LinqExpression.ReferenceNotEqual(disposable, LinqExpression.Constant(null, typeof(IDisposable))),
                                LinqExpression.Call(disposable, typeof(IDisposable).GetMethod(nameof(IDisposable.Dispose)))));
                    }

                    return new List<LinqExpression>
                    {
                        LinqExpression.Assign(enumerator, LinqExpression.Call(AsDeclaring(instance, getEnumerator), getEnumerator)),
                        dispose != null ? LinqExpression.TryFinally(loopExpression, dispose) : loopExpression
                    };
                });
            }

            private static LinqExpression AsDeclaring(LinqExpression instance, MethodInfo method)
            {
                return method.DeclaringType != null && method.DeclaringType != instance.Type && (method.DeclaringType.IsInterface || instance.Type.IsValueType)
                    ? LinqExpression.Convert(instance, method.DeclaringType)
                    : instance;
            }

            private static MethodInfo FindMethod(Type type, string name)
            {
                return type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)
                       ?? type.GetInterfaces().OrderByDescending(i => i.IsGenericType).Select(i => i.GetMethod(name, Type.EmptyTypes)).FirstOrDefault(m => m != null);
            }

            private static PropertyInfo FindProperty(Type type, string name)
            {
                return type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
                       ?? type.GetInterfaces().OrderByDescending(i => i.IsGenericType).Select(i => i.GetProperty(name)).FirstOrDefault(p => p != null);
            }

            private LinqExpression Throw(IThrowOperation operation)
            {
                if (operation.Exception == null)
                {
                    throw new NotTranslatableException("a rethrow");
                }

                var type = operation.Type != null ? resolver.GetType(operation.Type) : typeof(void);
                return LinqExpression.Throw(Expr(operation.Exception), type);
            }

            private LinqExpression Scoped(ImmutableArray<ILocalSymbol> locals, Func<List<LinqExpression>> build)
            {
                scopes.Push(new List<ParameterExpression>());
                try
                {
                    foreach (var local in locals)
                    {
                        Variable(local);
                    }

                    var body = build();
                    if (body.Count == 0)
                    {
                        body.Add(LinqExpression.Empty());
                    }

                    return LinqExpression.Block(typeof(void), scopes.Peek(), body);
                }
                finally
                {
                    scopes.Pop();
                }
            }

            private ParameterExpression Variable(ISymbol symbol)
            {
                if (!variables.TryGetValue(symbol, out var retVal))
                {
                    var type = symbol switch
                    {
                        ILocalSymbol local => local.Type,
                        IFieldSymbol field => field.Type,
                        _ => throw new NotTranslatableException($"the {symbol.Kind} {symbol.Name} as a variable")
                    };
                    retVal = LinqExpression.Variable(resolver.GetType(type), symbol.Name);
                    variables[symbol] = retVal;
                    scopes.Peek().Add(retVal);
                }

                return retVal;
            }

            private LabelTarget Label(ILabelSymbol symbol)
            {
                if (!labels.TryGetValue(symbol, out var retVal))
                {
                    retVal = LinqExpression.Label(symbol.Name);
                    labels[symbol] = retVal;
                }

                return retVal;
            }

            #endregion

            #region expressions

            private LinqExpression Expr(IOperation operation)
            {
                if (operation == null)
                {
                    throw new NotTranslatableException("an expression roslyn does not bind");
                }

                current = operation;
                // a constant lifted to a nullable stays a converted constant, as the C# compiler builds it
                if (operation.ConstantValue.HasValue && operation is not (IFieldInitializerOperation or IVariableInitializerOperation)
                    && !(operation is IConversionOperation { Type.OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, Operand.ConstantValue.Value: not null }))
                {
                    return Constant(operation.ConstantValue.Value, operation.Type);
                }

                switch (operation)
                {
                    case IConversionOperation conversion:
                        return Conversion(conversion);
                    case ILocalReferenceOperation local:
                        return Variable(local.Local);
                    case IParameterReferenceOperation parameter:
                        return variables.TryGetValue(parameter.Parameter, out var parameterExpression)
                            ? parameterExpression
                            : throw new NotTranslatableException($"the parameter {parameter.Parameter.Name} outside of its lambda");
                    case IFieldReferenceOperation field when field.Field.ContainingType?.IsScriptClass == true:
                        return Variable(field.Field);
                    case IFieldReferenceOperation field:
                        var fieldInfo = resolver.GetField(field.Field);
                        var fieldInstance = field.Field.IsStatic ? null : Expr(field.Instance);
                        DemandField(fieldInfo, fieldInstance?.Type, field);
                        return LinqExpression.Field(fieldInstance, fieldInfo);
                    case IPropertyReferenceOperation property:
                        return Property(property);
                    case IArrayElementReferenceOperation element:
                        return LinqExpression.ArrayAccess(Expr(element.ArrayReference), element.Indices.Select(i => ConvertTo(Expr(i), typeof(int))));
                    case IInvocationOperation invocation:
                        return Invocation(invocation);
                    case IBinaryOperation binary:
                        return Binary(binary.OperatorKind, Expr(binary.LeftOperand), Expr(binary.RightOperand), binary.OperatorMethod, binary.IsChecked, binary.Type);
                    case IUnaryOperation unary:
                        return Unary(unary);
                    case IConditionalOperation conditional when conditional.Type != null:
                        var conditionalType = resolver.GetType(conditional.Type);
                        return LinqExpression.Condition(ConvertTo(Expr(conditional.Condition), typeof(bool)), ConvertTo(Expr(conditional.WhenTrue), conditionalType), ConvertTo(Expr(conditional.WhenFalse), conditionalType), conditionalType);
                    case ICoalesceOperation coalesce:
                        return Coalesce(coalesce);
                    case IConditionalAccessOperation conditionalAccess:
                        return ConditionalAccess(conditionalAccess);
                    case IConditionalAccessInstanceOperation:
                        return conditionalInstances.Count != 0 ? conditionalInstances.Peek() : throw new NotTranslatableException("a conditional access without its target");
                    case IObjectCreationOperation creation:
                        return ObjectCreation(creation);
                    case IAnonymousObjectCreationOperation anonymous:
                        return AnonymousObjectCreation(anonymous);
                    case IArrayCreationOperation arrayCreation:
                        return ArrayCreation(arrayCreation);
                    case IDelegateCreationOperation delegateCreation:
                        return DelegateCreation(delegateCreation.Target, resolver.GetType(delegateCreation.Type));
                    case ISimpleAssignmentOperation assignment:
                        var assignmentTarget = Expr(assignment.Target);
                        return LinqExpression.Assign(assignmentTarget, ConvertTo(Expr(assignment.Value), assignmentTarget.Type));
                    case ICompoundAssignmentOperation compound:
                        return CompoundAssignment(compound);
                    case IIncrementOrDecrementOperation increment:
                        var incremented = Expr(increment.Target);
                        return increment.Kind == OperationKind.Increment
                            ? increment.IsPostfix ? LinqExpression.PostIncrementAssign(incremented) : LinqExpression.PreIncrementAssign(incremented)
                            : increment.IsPostfix ? LinqExpression.PostDecrementAssign(incremented) : LinqExpression.PreDecrementAssign(incremented);
                    case IInterpolatedStringOperation interpolated:
                        return InterpolatedString(interpolated);
                    case ITypeOfOperation typeOf:
                        var typeLiteral = resolver.GetType(typeOf.TypeOperand);
                        DemandTypeLiteral(typeLiteral);
                        return LinqExpression.Constant(typeLiteral, typeof(Type));
                    case IDefaultValueOperation defaultValue:
                        return LinqExpression.Default(resolver.GetType(defaultValue.Type));
                    case IIsTypeOperation isType:
                        var typeTest = LinqExpression.TypeIs(Expr(isType.ValueOperand), resolver.GetType(isType.TypeOperand));
                        return isType.IsNegated ? LinqExpression.Not(typeTest) : typeTest;
                    case IIsPatternOperation isPattern:
                        return IsPattern(isPattern);
                    case IThrowOperation throwOperation:
                        return Throw(throwOperation);
                    case IDeclarationExpressionOperation declaration:
                        return Expr(declaration.Expression);
                    case IDiscardOperation discard:
                        var discarded = LinqExpression.Variable(resolver.GetType(discard.Type), "_");
                        scopes.Peek().Add(discarded);
                        return discarded;
                    case ITupleOperation tuple:
                        return Tuple(tuple);
                    case ITranslatedQueryOperation query:
                        return Expr(query.Operation);
                    case { Kind: OperationKind.None } when IsHost(operation):
                        var hostType = resolver.GetType(operation.Type);
                        return hostType == host.Type ? host : LinqExpression.Convert(host, hostType);
                    case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }:
                        throw new NotTranslatableException("the script itself (this)");
                    default:
                        throw new NotTranslatableException(Describe(operation));
                }
            }

            private bool IsHost(IOperation operation)
            {
                return host != null && operation.Type != null && operation.IsImplicit && resolver.GetType(operation.Type).IsAssignableFrom(globalsType);
            }

            private static string Describe(IOperation operation)
            {
                return operation switch
                {
                    IDynamicMemberReferenceOperation or IDynamicInvocationOperation or IDynamicIndexerAccessOperation or IDynamicObjectCreationOperation => "dynamic",
                    IAwaitOperation => "await",
                    ILocalFunctionOperation => "a local function",
                    IAnonymousFunctionOperation => "a lambda without a target type",
                    { Kind: OperationKind.Invalid } => "code roslyn could not bind",
                    _ => $"{operation.Kind} («{Excerpt(operation.Syntax)}»)"
                };
            }

            private LinqExpression Constant(object value, ITypeSymbol typeSymbol)
            {
                if (typeSymbol == null)
                {
                    return LinqExpression.Constant(value, typeof(object));
                }

                var type = resolver.GetType(typeSymbol);
                if (value == null)
                {
                    return LinqExpression.Constant(null, type.IsValueType && Nullable.GetUnderlyingType(type) == null ? typeof(object) : type);
                }

                var plain = Nullable.GetUnderlyingType(type) ?? type;
                if (plain.IsEnum)
                {
                    value = Enum.ToObject(plain, value);
                }
                else if (value.GetType() != plain && value is IConvertible && plain.IsPrimitive | plain == typeof(decimal) | plain == typeof(string))
                {
                    value = Convert.ChangeType(value, plain, System.Globalization.CultureInfo.InvariantCulture);
                }
                else if (!plain.IsInstanceOfType(value))
                {
                    return LinqExpression.Convert(LinqExpression.Constant(value), type);
                }

                return LinqExpression.Constant(value, type);
            }

            private LinqExpression Conversion(IConversionOperation conversion)
            {
                var target = resolver.GetType(conversion.Type);
                if (conversion.Operand is IAnonymousFunctionOperation or IDelegateCreationOperation && (typeof(Delegate).IsAssignableFrom(target) || IsExpressionType(target)))
                {
                    var functionTarget = conversion.Operand is IDelegateCreationOperation inner ? inner.Target : conversion.Operand;
                    return DelegateCreation(functionTarget, target);
                }

                var operand = Expr(conversion.Operand);
                if (conversion.IsTryCast)
                {
                    return LinqExpression.TypeAs(operand, target);
                }

                if (operand.Type == target)
                {
                    return operand;
                }

                if (target.IsByRefLike)
                {
                    // span conversions (C# 14): the compiler calls the conversion operator instead of converting
                    var spanOperator = (conversion.Conversion.MethodSymbol != null ? resolver.GetMethod(conversion.Conversion.MethodSymbol) as MethodInfo : null)
                                       ?? target.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m => m.Name == "op_Implicit" && m.ReturnType == target
                                           && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsAssignableFrom(operand.Type))
                                       ?? throw new NotTranslatableException($"the conversion of {operand.Type} to {target}");
                    DemandOperator(spanOperator);
                    return LinqExpression.Call(spanOperator, ConvertTo(operand, spanOperator.GetParameters()[0].ParameterType));
                }

                if (conversion.Conversion.IsUserDefined)
                {
                    var method = (MethodInfo)resolver.GetMethod(conversion.Conversion.MethodSymbol);
                    DemandOperator(method);
                    return conversion.IsChecked ? LinqExpression.ConvertChecked(operand, target, method) : LinqExpression.Convert(operand, target, method);
                }

                // the C# compiler leaves out implicit reference conversions as well (an IQueryable argument stays the DbSet)
                if (conversion.IsImplicit && conversion.Conversion.IsReference && !operand.Type.IsValueType && target.IsAssignableFrom(operand.Type))
                {
                    return operand;
                }

                return conversion.IsChecked && conversion.Conversion.IsNumeric ? LinqExpression.ConvertChecked(operand, target) : LinqExpression.Convert(operand, target);
            }

            private static bool IsExpressionType(Type type)
            {
                return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Expression<>);
            }

            private LinqExpression ConvertTo(LinqExpression expression, Type type)
            {
                if (type == typeof(void) || expression.Type == type)
                {
                    return expression;
                }

                // like the C# compiler: no Convert for implicit reference conversions (an argument List<T> for IEnumerable<T>)
                if (!expression.Type.IsValueType && !type.IsValueType && type.IsAssignableFrom(expression.Type))
                {
                    return expression;
                }

                return LinqExpression.Convert(expression, type);
            }

            private LinqExpression Property(IPropertyReferenceOperation property)
            {
                var info = resolver.GetProperty(property.Property);
                var instance = property.Property.IsStatic ? null : Expr(property.Instance);
                DemandProperty(info, instance?.Type, property);
                if (instance != null && info.DeclaringType != null && !info.DeclaringType.IsAssignableFrom(instance.Type))
                {
                    instance = LinqExpression.Convert(instance, info.DeclaringType);
                }
                else if (instance != null && instance.Type.IsValueType && info.DeclaringType != instance.Type)
                {
                    instance = LinqExpression.Convert(instance, info.DeclaringType);
                }

                if (property.Arguments.Length == 0)
                {
                    return LinqExpression.Property(instance, info);
                }

                var parameters = info.GetIndexParameters();
                return LinqExpression.Property(instance, info, Arguments(property.Arguments, parameters));
            }

            private LinqExpression[] Arguments(ImmutableArray<IArgumentOperation> arguments, ParameterInfo[] parameters)
            {
                var retVal = new LinqExpression[parameters.Length];
                foreach (var argument in arguments)
                {
                    int ordinal = argument.Parameter?.Ordinal ?? throw new NotTranslatableException("an argument without a parameter (__arglist)");
                    var parameterType = parameters[ordinal].ParameterType;
                    var value = Expr(argument.Value);
                    retVal[ordinal] = parameterType.IsByRef ? value : ConvertTo(value, parameterType);
                }

                return retVal;
            }

            private LinqExpression Invocation(IInvocationOperation invocation)
            {
                if (invocation.TargetMethod.MethodKind == MethodKind.DelegateInvoke)
                {
                    var target = Expr(invocation.Instance);
                    var invoke = target.Type.GetMethod("Invoke") ?? throw new NotTranslatableException($"a call of {target.Type}, which has no Invoke");
                    return LinqExpression.Invoke(target, Arguments(invocation.Arguments, invoke.GetParameters()));
                }

                if (resolver.GetMethod(invocation.TargetMethod) is not MethodInfo method)
                {
                    throw new NotTranslatableException($"the constructor call {invocation.TargetMethod.ToDisplayString()}");
                }

                var arguments = Arguments(invocation.Arguments, method.GetParameters());
                if (method.IsStatic)
                {
                    var isExtension = invocation.TargetMethod.IsExtensionMethod && arguments.Length != 0;
                    DemandMethod(method, isExtension ? arguments[0].Type : null, isExtension ? TypeAccessMode.Extension : TypeAccessMode.StaticMethod);
                    return LinqExpression.Call(method, arguments);
                }

                var instance = Expr(invocation.Instance);
                DemandMethod(method, instance.Type, TypeAccessMode.InstanceMethod);
                if (method.DeclaringType != null && method.DeclaringType != instance.Type && (instance.Type.IsValueType || !method.DeclaringType.IsAssignableFrom(instance.Type)))
                {
                    instance = LinqExpression.Convert(instance, method.DeclaringType);
                }

                return LinqExpression.Call(instance, method, arguments);
            }

            private LinqExpression Binary(BinaryOperatorKind kind, LinqExpression left, LinqExpression right, IMethodSymbol operatorMethod, bool isChecked, ITypeSymbol resultType)
            {
                var method = operatorMethod != null ? (MethodInfo)resolver.GetMethod(operatorMethod) : null;
                DemandOperator(method);
                if (method == null && kind == BinaryOperatorKind.Add && (left.Type == typeof(string) || right.Type == typeof(string)))
                {
                    // string concatenation, as the C# compiler builds it for expression trees
                    method = left.Type == typeof(string) && right.Type == typeof(string) ? ConcatStrings : ConcatObjects;
                    if (method == ConcatObjects)
                    {
                        left = left.Type.IsValueType ? ConvertTo(left, typeof(object)) : left;
                        right = right.Type.IsValueType ? ConvertTo(right, typeof(object)) : right;
                    }

                    return LinqExpression.Add(left, right, method);
                }

                // the C# compiler compares and combines enums as their underlying type in expression trees
                Type enumType = null;
                if (method == null && EnumOf(left.Type) is { } leftEnum && EnumOf(right.Type) == leftEnum)
                {
                    enumType = left.Type;
                    left = AsUnderlying(left);
                    right = AsUnderlying(right);
                }

                var retVal = BinaryCore(kind, left, right, method, isChecked);
                return enumType != null && kind is BinaryOperatorKind.And or BinaryOperatorKind.Or or BinaryOperatorKind.ExclusiveOr
                    ? LinqExpression.Convert(retVal, enumType)
                    : retVal;
            }

            private static Type EnumOf(Type type)
            {
                var plain = Nullable.GetUnderlyingType(type) ?? type;
                return plain.IsEnum ? plain : null;
            }

            private static LinqExpression AsUnderlying(LinqExpression expression)
            {
                var enumType = EnumOf(expression.Type);
                var underlying = Enum.GetUnderlyingType(enumType);
                if (Nullable.GetUnderlyingType(expression.Type) != null)
                {
                    underlying = typeof(Nullable<>).MakeGenericType(underlying);
                }

                if (expression is ConstantExpression constant)
                {
                    return LinqExpression.Constant(constant.Value == null ? null : Convert.ChangeType(constant.Value, Enum.GetUnderlyingType(enumType), System.Globalization.CultureInfo.InvariantCulture), underlying);
                }

                return LinqExpression.Convert(expression, underlying);
            }

            private static LinqExpression BinaryCore(BinaryOperatorKind kind, LinqExpression left, LinqExpression right, MethodInfo method, bool isChecked)
            {
                return kind switch
                {
                    BinaryOperatorKind.Add => isChecked ? LinqExpression.AddChecked(left, right, method) : LinqExpression.Add(left, right, method),
                    BinaryOperatorKind.Subtract => isChecked ? LinqExpression.SubtractChecked(left, right, method) : LinqExpression.Subtract(left, right, method),
                    BinaryOperatorKind.Multiply => isChecked ? LinqExpression.MultiplyChecked(left, right, method) : LinqExpression.Multiply(left, right, method),
                    BinaryOperatorKind.Divide => LinqExpression.Divide(left, right, method),
                    BinaryOperatorKind.Remainder => LinqExpression.Modulo(left, right, method),
                    BinaryOperatorKind.LeftShift => LinqExpression.LeftShift(left, right, method),
                    BinaryOperatorKind.RightShift => LinqExpression.RightShift(left, right, method),
                    BinaryOperatorKind.And => LinqExpression.And(left, right, method),
                    BinaryOperatorKind.Or => LinqExpression.Or(left, right, method),
                    BinaryOperatorKind.ExclusiveOr => LinqExpression.ExclusiveOr(left, right, method),
                    BinaryOperatorKind.ConditionalAnd => LinqExpression.AndAlso(left, right, method),
                    BinaryOperatorKind.ConditionalOr => LinqExpression.OrElse(left, right, method),
                    BinaryOperatorKind.Equals => LinqExpression.Equal(left, right, false, method),
                    BinaryOperatorKind.NotEquals => LinqExpression.NotEqual(left, right, false, method),
                    BinaryOperatorKind.LessThan => LinqExpression.LessThan(left, right, false, method),
                    BinaryOperatorKind.LessThanOrEqual => LinqExpression.LessThanOrEqual(left, right, false, method),
                    BinaryOperatorKind.GreaterThan => LinqExpression.GreaterThan(left, right, false, method),
                    BinaryOperatorKind.GreaterThanOrEqual => LinqExpression.GreaterThanOrEqual(left, right, false, method),
                    _ => throw new NotTranslatableException($"the operator {kind}")
                };
            }

            private LinqExpression Unary(IUnaryOperation unary)
            {
                var operand = Expr(unary.Operand);
                var method = unary.OperatorMethod != null ? (MethodInfo)resolver.GetMethod(unary.OperatorMethod) : null;
                DemandOperator(method);
                return unary.OperatorKind switch
                {
                    UnaryOperatorKind.Not => LinqExpression.Not(operand, method),
                    UnaryOperatorKind.BitwiseNegation => LinqExpression.OnesComplement(operand, method),
                    UnaryOperatorKind.Minus => unary.IsChecked ? LinqExpression.NegateChecked(operand, method) : LinqExpression.Negate(operand, method),
                    UnaryOperatorKind.Plus => LinqExpression.UnaryPlus(operand, method),
                    _ => throw new NotTranslatableException($"the operator {unary.OperatorKind}")
                };
            }

            private LinqExpression CompoundAssignment(ICompoundAssignmentOperation compound)
            {
                var target = Expr(compound.Target);
                var value = Expr(compound.Value);
                var left = target;
                if (compound.OperatorMethod == null && left.Type != value.Type && left.Type != typeof(string) && value.Type != typeof(string))
                {
                    left = ConvertTo(left, value.Type);
                }

                var result = Binary(compound.OperatorKind, left, value, compound.OperatorMethod, compound.IsChecked, compound.Type);
                return LinqExpression.Assign(target, ConvertTo(result, target.Type));
            }

            private LinqExpression Coalesce(ICoalesceOperation coalesce)
            {
                var resultType = resolver.GetType(coalesce.Type);
                var value = Expr(coalesce.Value);
                var whenNull = Expr(coalesce.WhenNull);
                if (Nullable.GetUnderlyingType(value.Type) is { } underlying && (resultType == underlying || resultType == value.Type))
                {
                    return ConvertTo(LinqExpression.Coalesce(value, ConvertTo(whenNull, resultType)), resultType);
                }

                if (!value.Type.IsValueType && value.Type != resultType && resultType.IsAssignableFrom(value.Type))
                {
                    value = LinqExpression.Convert(value, resultType);
                }

                return ConvertTo(LinqExpression.Coalesce(value, ConvertTo(whenNull, value.Type)), resultType);
            }

            private LinqExpression ConditionalAccess(IConditionalAccessOperation access)
            {
                var target = Expr(access.Operation);
                var temp = LinqExpression.Variable(target.Type, "target");
                bool isNullable = Nullable.GetUnderlyingType(target.Type) != null;
                if (target.Type.IsValueType && !isNullable)
                {
                    throw new NotTranslatableException("a conditional access on a value that cannot be null");
                }

                conditionalInstances.Push(isNullable ? LinqExpression.Property(temp, "Value") : temp);
                LinqExpression whenNotNull;
                try
                {
                    whenNotNull = Expr(access.WhenNotNull);
                }
                finally
                {
                    conditionalInstances.Pop();
                }

                var isNull = isNullable
                    ? (LinqExpression)LinqExpression.Not(LinqExpression.Property(temp, "HasValue"))
                    : LinqExpression.ReferenceEqual(temp, LinqExpression.Constant(null, target.Type));
                if (access.Type == null || access.Type.SpecialType == SpecialType.System_Void)
                {
                    return LinqExpression.Block(typeof(void), new[] { temp }, LinqExpression.Assign(temp, target), LinqExpression.IfThen(LinqExpression.Not(isNull), whenNotNull));
                }

                var resultType = resolver.GetType(access.Type);
                return LinqExpression.Block(resultType, new[] { temp },
                    LinqExpression.Assign(temp, target),
                    LinqExpression.Condition(isNull, LinqExpression.Default(resultType), ConvertTo(whenNotNull, resultType), resultType));
            }

            private LinqExpression ObjectCreation(IObjectCreationOperation creation)
            {
                var type = resolver.GetType(creation.Type);
                DemandConstruct(type);
                NewExpression newExpression;
                if (creation.Constructor == null || creation.Constructor.IsImplicitlyDeclared && type.IsValueType && creation.Arguments.Length == 0)
                {
                    newExpression = LinqExpression.New(type);
                }
                else
                {
                    var constructor = (ConstructorInfo)resolver.GetMethod(creation.Constructor);
                    newExpression = LinqExpression.New(constructor, Arguments(creation.Arguments, constructor.GetParameters()));
                }

                if (creation.Initializer == null || creation.Initializer.Initializers.Length == 0)
                {
                    return newExpression;
                }

                var initializers = creation.Initializer.Initializers;
                if (initializers.All(i => i is ISimpleAssignmentOperation { Target: IPropertyReferenceOperation { Arguments.Length: 0 } or IFieldReferenceOperation }))
                {
                    var bindings = new List<MemberBinding>();
                    foreach (ISimpleAssignmentOperation assignment in initializers)
                    {
                        current = assignment;
                        MemberInfo member;
                        Type memberType;
                        if (assignment.Target is IPropertyReferenceOperation property)
                        {
                            var info = resolver.GetProperty(property.Property);
                            DemandProperty(info, type, assignment.Target);
                            member = info;
                            memberType = info.PropertyType;
                        }
                        else
                        {
                            var info = resolver.GetField(((IFieldReferenceOperation)assignment.Target).Field);
                            DemandField(info, type, assignment.Target);
                            member = info;
                            memberType = info.FieldType;
                        }

                        bindings.Add(LinqExpression.Bind(member, ConvertTo(Expr(assignment.Value), memberType)));
                    }

                    return LinqExpression.MemberInit(newExpression, bindings);
                }

                if (initializers.All(i => i is IInvocationOperation { Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ImplicitReceiver } }))
                {
                    var elements = new List<ElementInit>();
                    foreach (IInvocationOperation add in initializers)
                    {
                        current = add;
                        var method = (MethodInfo)resolver.GetMethod(add.TargetMethod);
                        DemandMethod(method, type, method.IsStatic ? TypeAccessMode.Extension : TypeAccessMode.InstanceMethod);
                        elements.Add(LinqExpression.ElementInit(method, Arguments(add.Arguments, method.GetParameters())));
                    }

                    return LinqExpression.ListInit(newExpression, elements);
                }

                throw new NotTranslatableException("an object initializer with nested or indexed members");
            }

            /// <summary>
            /// <c>new { a.X, Y = 1 }</c> becomes a constructor call naming the properties, as the C# compiler builds it:
            /// LINQ providers map the members of the projection by these names
            /// </summary>
            private LinqExpression AnonymousObjectCreation(IAnonymousObjectCreationOperation creation)
            {
                var type = resolver.GetType(creation.Type);
                var constructor = type.GetConstructors().Single();
                var parameters = constructor.GetParameters();
                var properties = new MemberInfo[creation.Initializers.Length];
                var values = new LinqExpression[creation.Initializers.Length];
                for (int i = 0; i < creation.Initializers.Length; i++)
                {
                    if (creation.Initializers[i] is not ISimpleAssignmentOperation { Target: IPropertyReferenceOperation property } assignment)
                    {
                        throw new NotTranslatableException("an anonymous type initialized in an unexpected way");
                    }

                    properties[i] = resolver.GetProperty(property.Property);
                    values[i] = ConvertTo(Expr(assignment.Value), parameters[i].ParameterType);
                }

                return LinqExpression.New(constructor, values, properties);
            }

            private LinqExpression ArrayCreation(IArrayCreationOperation creation)
            {
                var arrayType = resolver.GetType(creation.Type);
                var elementType = arrayType.GetElementType();
                if (creation.Initializer == null)
                {
                    return LinqExpression.NewArrayBounds(elementType, creation.DimensionSizes.Select(d => ConvertTo(Expr(d), typeof(int))));
                }

                if (creation.DimensionSizes.Length != 1 || creation.Initializer.ElementValues.Any(e => e is IArrayInitializerOperation))
                {
                    throw new NotTranslatableException("a multi-dimensional array initializer");
                }

                return LinqExpression.NewArrayInit(elementType, creation.Initializer.ElementValues.Select(e => ConvertTo(Expr(e), elementType)));
            }

            private LinqExpression Tuple(ITupleOperation tuple)
            {
                var type = resolver.GetType(tuple.Type ?? throw new NotTranslatableException("a tuple without a type"));
                var constructor = type.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == tuple.Elements.Length)
                                  ?? throw new NotTranslatableException("a tuple with more than seven elements");
                var parameters = constructor.GetParameters();
                return LinqExpression.New(constructor, tuple.Elements.Select((e, i) => ConvertTo(Expr(e), parameters[i].ParameterType)));
            }

            private LinqExpression DelegateCreation(IOperation target, Type targetType)
            {
                switch (target)
                {
                    case IAnonymousFunctionOperation function:
                        return Lambda(function, targetType);
                    case IMethodReferenceOperation methodReference when !IsExpressionType(targetType):
                        var method = resolver.GetMethod(methodReference.Method) as MethodInfo
                                     ?? throw new NotTranslatableException("a constructor as method group");
                        DemandMethod(method, method.IsStatic ? null : resolver.GetType(methodReference.Instance?.Type), method.IsStatic ? TypeAccessMode.StaticMethod : TypeAccessMode.InstanceMethod);
                        if (method.IsStatic)
                        {
                            return LinqExpression.Constant(method.CreateDelegate(targetType), targetType);
                        }

                        return LinqExpression.Convert(
                            LinqExpression.Call(LinqExpression.Constant(method, typeof(MethodInfo)), CreateDelegateMethod, LinqExpression.Constant(targetType, typeof(Type)), ConvertTo(Expr(methodReference.Instance), typeof(object))),
                            targetType);
                    default:
                        throw new NotTranslatableException($"a delegate created from {target?.Kind}");
                }
            }

            private LinqExpression Lambda(IAnonymousFunctionOperation function, Type targetType)
            {
                if (function.Symbol.IsAsync)
                {
                    throw new NotTranslatableException("an async lambda");
                }

                bool isExpressionTree = IsExpressionType(targetType);
                var delegateType = isExpressionTree ? targetType.GetGenericArguments()[0] : targetType;
                var invoke = delegateType.GetMethod("Invoke") ?? throw new NotTranslatableException($"a lambda converted to {targetType}");
                var invokeParameters = invoke.GetParameters();
                if (invokeParameters.Length != function.Symbol.Parameters.Length)
                {
                    throw new NotTranslatableException($"a lambda that does not match {delegateType}");
                }

                var parameters = function.Symbol.Parameters.Select((p, i) =>
                {
                    var parameter = LinqExpression.Parameter(invokeParameters[i].ParameterType, p.Name);
                    variables[p] = parameter;
                    return parameter;
                }).ToArray();
                var returnType = invoke.ReturnType;
                LinqExpression body;
                if (function.Body.Operations.Length == 1 && function.Body.Locals.IsEmpty && function.Body.Operations[0] is IReturnOperation { ReturnedValue: not null } single)
                {
                    body = ConvertTo(Expr(single.ReturnedValue), returnType);
                }
                else if (function.Body.Operations.Length == 2 && returnType == typeof(void) && function.Body.Locals.IsEmpty
                         && function.Body.Operations[0] is IExpressionStatementOperation onlyStatement && function.Body.Operations[1] is IReturnOperation { ReturnedValue: null, IsImplicit: true })
                {
                    body = Expr(onlyStatement.Operation);
                }
                else if (isExpressionTree)
                {
                    throw new NotTranslatableException("a statement lambda in an expression tree");
                }
                else
                {
                    var returnTarget = LinqExpression.Label(returnType, "return");
                    returnTargets.Push(returnTarget);
                    try
                    {
                        var statements = Statement(function.Body);
                        body = LinqExpression.Block(returnType, statements, LinqExpression.Label(returnTarget, returnType == typeof(void) ? null : LinqExpression.Default(returnType)));
                    }
                    finally
                    {
                        returnTargets.Pop();
                    }
                }

                var lambda = LinqExpression.Lambda(delegateType, body, parameters);
                return isExpressionTree ? LinqExpression.Quote(lambda) : lambda;
            }

            private LinqExpression InterpolatedString(IInterpolatedStringOperation interpolated)
            {
                var format = new StringBuilder();
                var arguments = new List<LinqExpression>();
                foreach (var part in interpolated.Parts)
                {
                    switch (part)
                    {
                        case IInterpolatedStringTextOperation text:
                            format.Append(((string)text.Text.ConstantValue.Value ?? string.Empty).Replace("{", "{{").Replace("}", "}}"));
                            break;
                        case IInterpolationOperation interpolation:
                            format.Append('{').Append(arguments.Count);
                            if (interpolation.Alignment != null)
                            {
                                format.Append(',').Append(interpolation.Alignment.ConstantValue.Value);
                            }

                            if (interpolation.FormatString != null)
                            {
                                format.Append(':').Append(interpolation.FormatString.ConstantValue.Value);
                            }

                            format.Append('}');
                            arguments.Add(ConvertTo(Expr(interpolation.Expression), typeof(object)));
                            break;
                        default:
                            throw new NotTranslatableException("an interpolated string handler");
                    }
                }

                if (arguments.Count == 0)
                {
                    return LinqExpression.Constant(format.ToString().Replace("{{", "{").Replace("}}", "}"));
                }

                var formatExpression = LinqExpression.Constant(format.ToString());
                if (arguments.Count <= 3)
                {
                    var parameterTypes = new[] { typeof(string) }.Concat(Enumerable.Repeat(typeof(object), arguments.Count)).ToArray();
                    return LinqExpression.Call(typeof(string).GetMethod(nameof(string.Format), parameterTypes), new[] { formatExpression }.Concat(arguments));
                }

                return LinqExpression.Call(typeof(string).GetMethod(nameof(string.Format), new[] { typeof(string), typeof(object[]) }), formatExpression, LinqExpression.NewArrayInit(typeof(object), arguments));
            }

            private LinqExpression IsPattern(IIsPatternOperation isPattern)
            {
                var value = Expr(isPattern.Value);
                if (value is ParameterExpression or ConstantExpression)
                {
                    return Pattern(value, isPattern.Pattern);
                }

                var temp = LinqExpression.Variable(value.Type, "matched");
                return LinqExpression.Block(typeof(bool), new[] { temp }, LinqExpression.Assign(temp, value), Pattern(temp, isPattern.Pattern));
            }

            private LinqExpression Pattern(LinqExpression value, IPatternOperation pattern)
            {
                current = pattern;
                switch (pattern)
                {
                    case IConstantPatternOperation constant:
                        var constantValue = Expr(constant.Value);
                        if (constantValue is ConstantExpression { Value: null })
                        {
                            return value.Type.IsValueType && Nullable.GetUnderlyingType(value.Type) == null
                                ? LinqExpression.Constant(false)
                                : LinqExpression.Equal(value, LinqExpression.Constant(null, value.Type));
                        }

                        if (constantValue.Type == value.Type)
                        {
                            return LinqExpression.Equal(value, constantValue);
                        }

                        return LinqExpression.AndAlso(LinqExpression.TypeIs(value, constantValue.Type), LinqExpression.Equal(LinqExpression.Convert(value, constantValue.Type), constantValue));
                    case ITypePatternOperation typePattern:
                        return LinqExpression.TypeIs(value, resolver.GetType(typePattern.MatchedType));
                    case IDeclarationPatternOperation declaration:
                        var matched = resolver.GetType(declaration.MatchedType ?? declaration.InputType);
                        var test = declaration.MatchesNull ? (LinqExpression)LinqExpression.Constant(true) : LinqExpression.TypeIs(value, matched);
                        if (declaration.DeclaredSymbol == null)
                        {
                            return test;
                        }

                        var variable = Variable(declaration.DeclaredSymbol);
                        return LinqExpression.AndAlso(test, LinqExpression.Block(typeof(bool), LinqExpression.Assign(variable, ConvertTo(value, variable.Type)), LinqExpression.Constant(true)));
                    case INegatedPatternOperation negated:
                        return LinqExpression.Not(Pattern(value, negated.Pattern));
                    case IBinaryPatternOperation binaryPattern:
                        var leftPattern = Pattern(value, binaryPattern.LeftPattern);
                        var rightPattern = Pattern(value, binaryPattern.RightPattern);
                        return binaryPattern.OperatorKind == BinaryOperatorKind.Or ? LinqExpression.OrElse(leftPattern, rightPattern) : LinqExpression.AndAlso(leftPattern, rightPattern);
                    case IRelationalPatternOperation relational:
                        var compared = Expr(relational.Value);
                        return Binary(relational.OperatorKind, ConvertTo(value, compared.Type), compared, null, false, null);
                    case IDiscardPatternOperation:
                        return LinqExpression.Constant(true);
                    default:
                        throw new NotTranslatableException($"the pattern {pattern.Kind}");
                }
            }

            #endregion
        }
    }
}
