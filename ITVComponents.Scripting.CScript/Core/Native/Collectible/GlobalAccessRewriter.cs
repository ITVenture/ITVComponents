using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Scripting;
using Microsoft.CodeAnalysis.Scripting.Hosting;
using Microsoft.CodeAnalysis.Text;

namespace ITVComponents.Scripting.CScript.Core.Native.Collectible
{
    /// <summary>
    /// Turns the dynamic reads <c>Global.X</c> of a script into typed reads, so that the script needs the C# runtime
    /// binder (<c>Microsoft.CSharp</c>) less often or not at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The types of the arguments are known when the script is compiled: they are the runtime types of the values
    /// handed in. The C# runtime binder binds against exactly these runtime types, so a read typed with them behaves
    /// the same - it just binds at compile time. Each read <c>Global.X</c> becomes:
    /// </para>
    /// <list type="bullet">
    /// <item><c>((R)GetGlobalArgument("X"))</c> when the runtime type R of the value can be named in code (public,
    /// from a referenceable assembly);</item>
    /// <item><c>((T)GetGlobalArgument("X"))</c> when R cannot be named (an internal type, or the value is null) but the
    /// read is converted to a known type T anyway, as in <c>IServiceProvider services = Global.Services;</c>;</item>
    /// <item>unchanged (dynamic) otherwise: values that are dynamic themselves (an ExpandoObject, a CScript object
    /// literal), assignments to <c>Global.X</c>, calls <c>Global.X(...)</c>, and reads that fit none of the above.</item>
    /// </list>
    /// <para>
    /// The compiled code thus depends on the argument types: <see cref="GetSignature"/> describes them for the cache.
    /// When the rewritten script does not compile, the caller compiles the original one - never worse than before.
    /// </para>
    /// </remarks>
    public static class GlobalAccessRewriter
    {
        /// <summary>
        /// The member of <see cref="NativeScriptObjectHelper"/> the rewritten reads call
        /// </summary>
        public const string AccessorName = nameof(NativeScriptObjectHelper.GetGlobalArgument);

        private static readonly Regex GlobalRead = new(@"\bGlobal\s*\.\s*(?<name>@?[A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly InteractiveAssemblyLoader CompileOnlyLoader = new InteractiveAssemblyLoader();

        /// <summary>
        /// Describes the types of the arguments a script reads through <c>Global</c>. Two calls with the same signature
        /// get the same rewritten code
        /// </summary>
        /// <param name="code">the script text</param>
        /// <param name="arguments">the values the script finds in <c>Global</c></param>
        /// <returns>the signature; empty when the script reads nothing through Global</returns>
        public static string GetSignature(string code, IDictionary<string, object> arguments)
        {
            var names = GlobalRead.Matches(code).Select(m => m.Groups["name"].Value.TrimStart('@')).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
            if (names.Length == 0)
            {
                return string.Empty;
            }

            var retVal = new StringBuilder();
            foreach (var name in names)
            {
                retVal.Append(name).Append('=');
                if (!arguments.TryGetValue(name, out var value))
                {
                    retVal.Append('~');
                }
                else if (value == null)
                {
                    retVal.Append('0');
                }
                else if (value is IDynamicMetaObjectProvider)
                {
                    retVal.Append('d');
                }
                else
                {
                    retVal.Append(value.GetType().AssemblyQualifiedName);
                }

                retVal.Append(';');
            }

            return retVal.ToString();
        }

        /// <summary>
        /// Rewrites the reads of <c>Global.X</c> of a script into typed reads
        /// </summary>
        /// <param name="code">the script text</param>
        /// <param name="options">the options the script is compiled with</param>
        /// <param name="arguments">the values the script finds in <c>Global</c></param>
        /// <param name="rewrittenOptions">the options extended by the assemblies of the argument types</param>
        /// <param name="typedReads">the number of reads that were rewritten</param>
        /// <returns>the rewritten text, or null when nothing could be rewritten</returns>
        public static string Rewrite(string code, ScriptOptions options, IDictionary<string, object> arguments, out ScriptOptions rewrittenOptions, out int typedReads)
        {
            var retVal = Prepare(code, options, arguments);
            rewrittenOptions = retVal.Options;
            typedReads = retVal.TypedReads;
            return retVal.Typed?.SyntaxTrees.Last().ToString();
        }

        /// <summary>
        /// Builds the compilations of a script: as written, and with the reads of <c>Global.X</c> typed. Both are
        /// ready to be emitted, so the script is analyzed and compiled on one compilation
        /// </summary>
        /// <param name="code">the script text</param>
        /// <param name="options">the options the script is compiled with</param>
        /// <param name="arguments">the values the script finds in <c>Global</c></param>
        /// <returns>the compilations</returns>
        public static PreparedScript Prepare(string code, ScriptOptions options, IDictionary<string, object> arguments)
        {
            // the assemblies of the argument types are referenced from the start: the typed compilation then only
            // swaps the syntax tree and keeps everything roslyn has already loaded for the references
            var assemblies = new HashSet<Assembly>();
            foreach (var value in arguments.Values)
            {
                if (value != null && value is not IDynamicMetaObjectProvider)
                {
                    TryGetTypeName(value.GetType(), assemblies, out _);
                }
            }

            var extended = assemblies.Count == 0 ? options : options.AddReferences(assemblies);
            var original = CSharpScript.Create<object>(code, extended, typeof(NativeScriptObjectHelper), CompileOnlyLoader).GetCompilation();
            if (GlobalRead.Matches(code).Count == 0)
            {
                return new PreparedScript(original, null, extended, 0);
            }

            var tree = original.SyntaxTrees.Last();
            var model = original.GetSemanticModel(tree);
            var globalReferences = tree.GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>()
                .Where(n => n.Identifier.ValueText == "Global" && IsGlobalsMember(model.GetSymbolInfo(n).Symbol))
                .ToArray();

            // Global as a whole (handed on, cast to a dictionary, indexed) may be changed in ways not visible here:
            // a typed read could then meet a value of another type. Such scripts keep reading through dynamic
            if (globalReferences.Length == 0 || globalReferences.Any(n => n.Parent is not MemberAccessExpressionSyntax parent || parent.Expression != n))
            {
                return new PreparedScript(original, null, extended, 0);
            }

            var accesses = globalReferences.Select(n => (MemberAccessExpressionSyntax)n.Parent).ToArray();

            // a value the script writes may have another type when it is read again
            var writtenNames = new HashSet<string>(accesses.Where(IsWrittenOrCalled).Select(a => a.Name.Identifier.ValueText), StringComparer.Ordinal);
            var changes = new List<TextChange>();
            var unused = new HashSet<Assembly>();
            foreach (var access in accesses)
            {
                if (writtenNames.Contains(access.Name.Identifier.ValueText)
                    || access.Name is not IdentifierNameSyntax
                    || !arguments.TryGetValue(access.Name.Identifier.ValueText, out var value)
                    || value is IDynamicMetaObjectProvider
                    || model.GetOperation(access) is not IDynamicMemberReferenceOperation operation)
                {
                    continue;
                }

                string typeName = null;
                if (value != null && TryGetTypeName(value.GetType(), unused, out var runtimeName))
                {
                    typeName = runtimeName;
                }
                else if (operation.Parent is IConversionOperation { Type: { TypeKind: not TypeKind.Dynamic and not TypeKind.Error } target })
                {
                    typeName = target.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                }

                if (typeName != null)
                {
                    string literal = SymbolDisplay.FormatLiteral(access.Name.Identifier.ValueText, true);
                    changes.Add(new TextChange(access.Span, $"(({typeName}){AccessorName}({literal}))"));
                }
            }

            if (changes.Count == 0)
            {
                return new PreparedScript(original, null, extended, 0);
            }

            var typedTree = tree.WithChangedText(tree.GetText().WithChanges(changes));
            return new PreparedScript(original, original.ReplaceSyntaxTree(tree, typedTree), extended, changes.Count);
        }

        /// <summary>
        /// The compilations of a script prepared by <see cref="Prepare"/>
        /// </summary>
        public sealed class PreparedScript
        {
            internal PreparedScript(Compilation original, Compilation typed, ScriptOptions options, int typedReads)
            {
                Original = original;
                Typed = typed;
                Options = options;
                TypedReads = typedReads;
            }

            /// <summary>
            /// Gets the compilation of the script as written
            /// </summary>
            public Compilation Original { get; }

            /// <summary>
            /// Gets the compilation with typed reads of Global, or null when nothing could be typed
            /// </summary>
            public Compilation Typed { get; }

            /// <summary>
            /// Gets the options extended by the assemblies of the argument types
            /// </summary>
            public ScriptOptions Options { get; }

            /// <summary>
            /// Gets the number of reads that were typed
            /// </summary>
            public int TypedReads { get; }
        }

        /// <summary>
        /// Gets a value indicating whether a symbol is the <c>Global</c> property of the globals object
        /// </summary>
        private static bool IsGlobalsMember(ISymbol symbol)
            => symbol is IPropertySymbol { Name: nameof(NativeScriptObjectHelper.Global) } property
               && property.ContainingType?.Name == nameof(NativeScriptObjectHelper)
               && property.ContainingType.ContainingNamespace?.ToDisplayString() == typeof(NativeScriptObjectHelper).Namespace;

        /// <summary>
        /// Gets a value indicating whether a read cannot be typed: it is assigned, incremented, passed by reference or
        /// called as a method
        /// </summary>
        private static bool IsWrittenOrCalled(MemberAccessExpressionSyntax access)
        {
            SyntaxNode node = access;
            while (node.Parent is ParenthesizedExpressionSyntax)
            {
                node = node.Parent;
            }

            return node.Parent switch
            {
                AssignmentExpressionSyntax assignment => assignment.Left == node,
                PrefixUnaryExpressionSyntax prefix => prefix.IsKind(SyntaxKind.PreIncrementExpression) || prefix.IsKind(SyntaxKind.PreDecrementExpression),
                PostfixUnaryExpressionSyntax => true,
                InvocationExpressionSyntax invocation => invocation.Expression == node,
                ArgumentSyntax argument => !argument.RefKindKeyword.IsKind(SyntaxKind.None),
                _ => false
            };
        }

        /// <summary>
        /// Gets the C# name of a runtime type, if code can name it
        /// </summary>
        /// <param name="type">the runtime type</param>
        /// <param name="assemblies">collects the assemblies that must be referenced for the name</param>
        /// <param name="name">the fully qualified name</param>
        /// <returns>true when the type can be named</returns>
        public static bool TryGetTypeName(Type type, ISet<Assembly> assemblies, out string name)
        {
            name = null;
            if (type.IsArray)
            {
                if (!TryGetTypeName(type.GetElementType(), assemblies, out var element))
                {
                    return false;
                }

                name = $"{element}[{new string(',', type.GetArrayRank() - 1)}]";
                return true;
            }

            if (type.IsPointer || type.IsByRef || type.IsGenericParameter || !type.IsVisible
                || type.Assembly.IsDynamic || string.IsNullOrEmpty(type.Assembly.Location)
                || type.Name.Contains('<'))
            {
                return false;
            }

            var arguments = type.IsGenericType ? type.GetGenericArguments() : Type.EmptyTypes;
            var argumentNames = new string[arguments.Length];
            for (int i = 0; i < arguments.Length; i++)
            {
                if (!TryGetTypeName(arguments[i], assemblies, out argumentNames[i]))
                {
                    return false;
                }
            }

            // a nested type carries the type arguments of its declaring types too; hand each level its own share
            var chain = new List<Type>();
            for (var t = type.IsGenericType ? type.GetGenericTypeDefinition() : type; t != null; t = t.DeclaringType)
            {
                chain.Insert(0, t);
            }

            var retVal = new StringBuilder("global::");
            if (!string.IsNullOrEmpty(chain[0].Namespace))
            {
                retVal.Append(chain[0].Namespace).Append('.');
            }

            int consumed = 0;
            for (int i = 0; i < chain.Count; i++)
            {
                var level = chain[i];
                if (i > 0)
                {
                    retVal.Append('.');
                }

                string simpleName = level.Name;
                int tick = simpleName.IndexOf('`');
                retVal.Append(tick < 0 ? simpleName : simpleName.Substring(0, tick));
                int total = level.IsGenericTypeDefinition ? level.GetGenericArguments().Length : 0;
                int own = total - consumed;
                if (own > 0)
                {
                    retVal.Append('<').Append(string.Join(", ", argumentNames.Skip(consumed).Take(own))).Append('>');
                    consumed = total;
                }
            }

            assemblies.Add(type.Assembly);
            name = retVal.ToString();
            return true;
        }
    }
}
