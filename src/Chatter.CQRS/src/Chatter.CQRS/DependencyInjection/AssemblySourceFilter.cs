using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO.Enumeration;
using System.Linq;
using System.Reflection;

namespace Chatter.CQRS.DependencyInjection
{
    /// <summary>
    /// Filters a set of source assemblies by applying filters
    /// </summary>
    public interface IAssemblySourceFilter
    {
        /// <summary>
        /// Returns a subset of <see cref="Assembly"/> after applying filter criteria
        /// </summary>
        /// <returns></returns>
        [RequiresUnreferencedCode("Enumerates every type in each candidate assembly (Assembly.GetTypes) to match against a namespace selector, which trimming cannot statically analyze. Use AddChatterCqrsWithExplicitHandlers with AddCommandHandler/AddEventHandler/AddQueryHandler for an AOT-safe, explicit alternative.")]
        IEnumerable<Assembly> Apply();
    }

    /// <summary>
    /// Filters a set of source <see cref="Assembly"/> defined by <see cref="IAssemblyFilterSourceProvider"/>
    /// </summary>
    public class AssemblySourceFilter : IAssemblySourceFilter
    {
        /// <summary>
        /// The provider which returns the source set of <see cref=" Assembly"/> to be filtered
        /// </summary>
        public IAssemblyFilterSourceProvider AssemblySourceProvider { get; }
        /// <summary>
        /// The value which will be used to match on <see cref="Assembly.FullName"/> or <see cref="Type.Namespace"/> 
        /// </summary>
        public string NamespaceSelector { get; }
        /// <summary>
        /// An enumerable of <see cref="Assembly"/> which are the only assemblies returned by <see cref="Apply"/> when
        /// no <see cref="NamespaceSelector"/> is set. When a <see cref="NamespaceSelector"/> is set, they are included
        /// in the filtered list regardless of criteria matching.
        /// </summary>
        public IEnumerable<Assembly> ExplictAssemblies { get; }

        internal AssemblySourceFilter(IAssemblyFilterSourceProvider assemblySourceProvider, string namespaceSelector, IEnumerable<Assembly> explictAssemblies)
        {
            AssemblySourceProvider = assemblySourceProvider ?? throw new ArgumentNullException(nameof(assemblySourceProvider));
            NamespaceSelector = namespaceSelector;
            ExplictAssemblies = explictAssemblies ?? new List<Assembly>();
        }

        /// <summary>
        /// Applies filter criteria against the <see cref="IAssemblyFilterSourceProvider"/>, returning the <see cref="Assembly"/> that match.
        /// </summary>
        /// <returns>
        /// The <see cref="ExplictAssemblies"/> only, when <see cref="ExplictAssemblies"/> are supplied and no
        /// <see cref="NamespaceSelector"/> is set; otherwise the enumerable of assemblies that match filter criteria
        /// and any <see cref="ExplictAssemblies"/>
        /// </returns>
        [RequiresUnreferencedCode("Enumerates every type in each candidate assembly (Assembly.GetTypes) to match against NamespaceSelector, which trimming cannot statically analyze. Use AddChatterCqrsWithExplicitHandlers with AddCommandHandler/AddEventHandler/AddQueryHandler for an AOT-safe, explicit alternative.")]
        public IEnumerable<Assembly> Apply()
            => IsBoundedToExplicitAssemblies
                   ? ExplictAssemblies.Distinct()
                   : ExplictAssemblies.Union(GetAssembliesThatMatchNamespaceSelector());

        private bool IsBoundedToExplicitAssemblies
            => ExplictAssemblies.Any() && string.IsNullOrWhiteSpace(NamespaceSelector);

        [RequiresUnreferencedCode("Enumerates every type in each candidate assembly (Assembly.GetTypes) to match against NamespaceSelector, which trimming cannot statically analyze.")]
        private IEnumerable<Assembly> GetAssembliesThatMatchNamespaceSelector()
            => AssemblySourceProvider.GetSourceAssemblies().Where(assembly => SafeGetLoadableTypes(assembly)
                .Any(type => IsMatchingNamespaceSelector(type.Namespace)) || IsMatchingNamespaceSelector(assembly.FullName));

        /// <summary>
        /// Returns the types defined in <paramref name="assembly"/>, falling back to the loadable subset when the
        /// assembly contains unloadable types. A loaded assembly with unloadable types (e.g. a dynamic-proxy/mock
        /// assembly such as DynamicProxyGenAssembly2) would otherwise cause <see cref="Assembly.GetTypes"/> to throw
        /// <see cref="ReflectionTypeLoadException"/> and abort the entire assembly-source scan.
        /// </summary>
        [RequiresUnreferencedCode("Enumerates every type in assembly via Assembly.GetTypes, which trimming cannot statically analyze.")]
        internal static IEnumerable<Type> SafeGetLoadableTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types.Where(type => type is not null)!;
            }
        }

        private bool IsMatchingNamespaceSelector(string comparator)
            => string.IsNullOrWhiteSpace(NamespaceSelector)
                   || FileSystemName.MatchesSimpleExpression(NamespaceSelector, comparator ?? string.Empty, true);
    }
}
