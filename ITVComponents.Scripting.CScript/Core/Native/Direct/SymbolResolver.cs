using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ITVComponents.Scripting.CScript.Core.Native.Collectible;
using Microsoft.CodeAnalysis;

namespace ITVComponents.Scripting.CScript.Core.Native.Direct
{
    /// <summary>
    /// Maps the symbols of a roslyn compilation to the runtime types and members they stand for
    /// </summary>
    /// <remarks>
    /// Only symbols from referenced assemblies (metadata) can be mapped. Symbols declared in the script itself (its
    /// fields, lambdas, local functions, anonymous types) have no runtime counterpart without emitting the script;
    /// the translator handles the ones it supports itself. Anything that cannot be mapped raises a
    /// <see cref="NotTranslatableException"/>.
    /// </remarks>
    internal sealed class SymbolResolver
    {
        private const BindingFlags AllMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private readonly Compilation compilation;
        private readonly Dictionary<IAssemblySymbol, Assembly> assemblies = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeSymbol, Type> types = new(SymbolEqualityComparer.IncludeNullability);
        private readonly Dictionary<ISymbol, MemberInfo> members = new(SymbolEqualityComparer.Default);

        public SymbolResolver(Compilation compilation)
        {
            this.compilation = compilation;
        }

        /// <summary>
        /// Gets the runtime type of a type symbol
        /// </summary>
        public Type GetType(ITypeSymbol symbol)
        {
            if (symbol == null)
            {
                throw new NotTranslatableException("an expression without a type");
            }

            if (!types.TryGetValue(symbol, out var retVal))
            {
                retVal = ResolveType(symbol);
                types[symbol] = retVal;
            }

            return retVal;
        }

        /// <summary>
        /// Gets the runtime method (or constructor) of a method symbol, constructed with its type arguments
        /// </summary>
        public MethodBase GetMethod(IMethodSymbol symbol)
        {
            if (symbol.ReducedFrom != null)
            {
                symbol = symbol.GetConstructedReducedFrom() ?? symbol.ReducedFrom;
            }

            if (!members.TryGetValue(symbol, out var retVal))
            {
                retVal = ResolveMethod(symbol);
                members[symbol] = retVal;
            }

            return (MethodBase)retVal;
        }

        /// <summary>
        /// Gets the runtime property of a property symbol
        /// </summary>
        public PropertyInfo GetProperty(IPropertySymbol symbol)
        {
            if (!members.TryGetValue(symbol, out var retVal) && symbol.ContainingType is { IsAnonymousType: true })
            {
                var anonymousType = GetType(symbol.ContainingType);
                retVal = anonymousType.GetProperty(symbol.Name) ?? throw new NotTranslatableException($"the property {symbol.Name} of an anonymous type");
                members[symbol] = retVal;
            }
            else if (retVal == null)
            {
                var declaringType = GetType(symbol.ContainingType);
                var accessor = symbol.OriginalDefinition.GetMethod ?? symbol.OriginalDefinition.SetMethod;
                var accessorDefinition = accessor != null ? ResolveDefinition<MethodBase>(accessor) : null;
                retVal = declaringType.GetProperties(AllMembers).FirstOrDefault(p =>
                             accessorDefinition != null
                                 ? (p.GetMethod?.HasSameMetadataDefinitionAs(accessorDefinition) ?? false) || (p.SetMethod?.HasSameMetadataDefinitionAs(accessorDefinition) ?? false)
                                 : p.Name == symbol.MetadataName)
                         ?? throw new NotTranslatableException($"the property {symbol.ToDisplayString()}, which was not found on {declaringType}");
                members[symbol] = retVal;
            }

            return (PropertyInfo)retVal;
        }

        /// <summary>
        /// Gets the runtime field of a field symbol
        /// </summary>
        public FieldInfo GetField(IFieldSymbol symbol)
        {
            if (!members.TryGetValue(symbol, out var retVal))
            {
                var declaringType = GetType(symbol.ContainingType);
                var definition = ResolveDefinition<FieldInfo>(symbol.OriginalDefinition);
                retVal = declaringType.IsConstructedGenericType
                    ? declaringType.GetMemberWithSameMetadataDefinitionAs(definition)
                    : definition;
                members[symbol] = retVal;
            }

            return (FieldInfo)retVal;
        }

        private Type ResolveType(ITypeSymbol symbol)
        {
            switch (symbol)
            {
                case IArrayTypeSymbol array:
                    var element = GetType(array.ElementType);
                    return array.IsSZArray ? element.MakeArrayType() : element.MakeArrayType(array.Rank);
                case INamedTypeSymbol { IsAnonymousType: true, TypeKind: TypeKind.Class } anonymous:
                    return AnonymousTypes.Get(anonymous.GetMembers().OfType<IPropertySymbol>().Select(p => (p.Name, GetType(p.Type))).ToArray());
                case INamedTypeSymbol { IsAnonymousType: true }:
                    throw new NotTranslatableException("an anonymous delegate type");
                case INamedTypeSymbol { IsScriptClass: true }:
                    throw new NotTranslatableException("a reference to the script class");
                case INamedTypeSymbol named when named.IsTupleType && !SymbolEqualityComparer.Default.Equals(named.TupleUnderlyingType ?? named, named):
                    return GetType(named.TupleUnderlyingType);
                case INamedTypeSymbol named:
                    var definition = ResolveTypeDefinition(named.OriginalDefinition);
                    if (!named.IsGenericType || SymbolEqualityComparer.Default.Equals(named, named.OriginalDefinition))
                    {
                        return definition;
                    }

                    // runtime type arguments of a nested generic type include the ones of the types containing it
                    var arguments = new List<Type>();
                    CollectTypeArguments(named, arguments);
                    return definition.MakeGenericType(arguments.ToArray());
                case IDynamicTypeSymbol:
                    throw new NotTranslatableException("dynamic");
                case ITypeParameterSymbol parameter:
                    throw new NotTranslatableException($"the open type parameter {parameter.Name}");
                default:
                    throw new NotTranslatableException($"the type {symbol.ToDisplayString()} ({symbol.TypeKind})");
            }
        }

        private void CollectTypeArguments(INamedTypeSymbol named, List<Type> arguments)
        {
            if (named.ContainingType != null)
            {
                CollectTypeArguments(named.ContainingType, arguments);
            }

            arguments.AddRange(named.TypeArguments.Select(GetType));
        }

        private Type ResolveTypeDefinition(INamedTypeSymbol definition)
        {
            var assembly = GetAssembly(definition.ContainingAssembly, definition);
            if (definition.MetadataToken != 0)
            {
                try
                {
                    var byToken = assembly.ManifestModule.ResolveType(definition.MetadataToken);
                    if (byToken.Name == definition.MetadataName)
                    {
                        return byToken;
                    }
                }
                catch (ArgumentException)
                {
                    // the token does not belong to the module we found: look the type up by name below
                }
            }

            return assembly.GetType(MetadataName(definition), false)
                   ?? throw new NotTranslatableException($"the type {definition.ToDisplayString()}, which was not found in {assembly.FullName}");
        }

        private MethodBase ResolveMethod(IMethodSymbol symbol)
        {
            if (symbol.MethodKind is not (MethodKind.Ordinary or MethodKind.Constructor or MethodKind.StaticConstructor or MethodKind.PropertyGet or MethodKind.PropertySet
                or MethodKind.UserDefinedOperator or MethodKind.Conversion or MethodKind.DelegateInvoke or MethodKind.ExplicitInterfaceImplementation or MethodKind.BuiltinOperator))
            {
                throw new NotTranslatableException($"the {symbol.MethodKind} {symbol.ToDisplayString()}");
            }

            var declaringType = GetType(symbol.ContainingType);
            var methodDefinition = symbol.OriginalDefinition;
            if (methodDefinition.IsGenericMethod && !SymbolEqualityComparer.Default.Equals(methodDefinition, methodDefinition.ConstructedFrom))
            {
                methodDefinition = methodDefinition.ConstructedFrom;
            }

            var definition = ResolveDefinition<MethodBase>(methodDefinition);
            var retVal = declaringType.IsConstructedGenericType
                ? (MethodBase)declaringType.GetMemberWithSameMetadataDefinitionAs(definition)
                : definition;
            if (symbol.IsGenericMethod)
            {
                retVal = ((MethodInfo)retVal).MakeGenericMethod(symbol.TypeArguments.Select(GetType).ToArray());
            }

            return retVal;
        }

        private T ResolveDefinition<T>(ISymbol definition) where T : MemberInfo
        {
            if (definition.MetadataToken == 0)
            {
                throw new NotTranslatableException($"{definition.ToDisplayString()}, which is declared in the script");
            }

            var assembly = GetAssembly(definition.ContainingAssembly, definition);
            var retVal = assembly.ManifestModule.ResolveMember(definition.MetadataToken) as T;
            if (retVal == null || retVal.Name != definition.MetadataName)
            {
                throw new NotTranslatableException($"{definition.ToDisplayString()}, whose metadata does not match the loaded {assembly.GetName().Name}");
            }

            return retVal;
        }

        private Assembly GetAssembly(IAssemblySymbol symbol, ISymbol usedFor)
        {
            if (symbol == null)
            {
                throw new NotTranslatableException($"{usedFor.ToDisplayString()}, which belongs to no assembly");
            }

            if (assemblies.TryGetValue(symbol, out var retVal))
            {
                return retVal;
            }

            if (symbol.Identity.Name == compilation.AssemblyName || compilation.GetMetadataReference(symbol) == null && SymbolEqualityComparer.Default.Equals(symbol, compilation.Assembly))
            {
                throw new NotTranslatableException($"{usedFor.ToDisplayString()}, which is declared in the script");
            }

            string path = (compilation.GetMetadataReference(symbol) as PortableExecutableReference)?.FilePath;
            var candidates = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic && !DynamicBinderPurge.IsRetired(a)
                            && string.Equals(a.GetName().Name, symbol.Identity.Name, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            retVal = (path != null ? candidates.FirstOrDefault(a => SamePath(a.Location, path)) : null)
                     ?? candidates.FirstOrDefault(a => a.GetName().Version == symbol.Identity.Version)
                     ?? candidates.FirstOrDefault();
            if (retVal == null)
            {
                try
                {
                    retVal = Assembly.Load(new AssemblyName(symbol.Identity.GetDisplayName()));
                }
                catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
                {
                    throw new NotTranslatableException($"{usedFor.ToDisplayString()}: its assembly {symbol.Identity.Name} cannot be loaded ({ex.Message})");
                }
            }

            assemblies[symbol] = retVal;
            return retVal;
        }

        private static bool SamePath(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        private static string MetadataName(INamedTypeSymbol type)
        {
            if (type.ContainingType != null)
            {
                return $"{MetadataName(type.ContainingType)}+{type.MetadataName}";
            }

            var ns = type.ContainingNamespace;
            return ns == null || ns.IsGlobalNamespace ? type.MetadataName : $"{ns.ToDisplayString()}.{type.MetadataName}";
        }
    }
}
