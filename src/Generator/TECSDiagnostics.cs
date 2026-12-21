using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Generator
{
    // <summary>
    /// A object to make sure Roslyn's incremental generator pipeline caches the data
    /// </summary>
    /// <param name="Descriptor"></param>
    /// <param name="FilePath"></param>
    /// <param name="TextSpan"></param>
    /// <param name="LineSpan"></param>
    /// <param name="MessageArgs"></param>
    internal sealed record DiagnosticInfo(
        DiagnosticDescriptor Descriptor,
        string FilePath,
        TextSpan TextSpan,
        LinePositionSpan LineSpan,
        EquatableArray<string> MessageArgs
    )
    {
        public Diagnostic ToDiagnostic()
        {
            var location = Location.Create(FilePath, TextSpan, LineSpan);
            return Diagnostic.Create(
                Descriptor,
                location,
                MessageArgs.GetEnumerator()
            );
        }
    }
    internal static class TECSDiagnostics
    {
        private const string FrameworkName = "TECS";
        private const string Category = "TECS";


        // --- System Diagnostics (TECS0xx) ---
        public static readonly DiagnosticDescriptor SystemMustBeStatic = new(
            id: $"{FrameworkName}001",
            title: "System method must be static",
            messageFormat: $$"""System '{0}' must be static so {{FrameworkName}} can register it. Add the 'static' modifier.""",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public static readonly DiagnosticDescriptor SystemMustReturnVoid = new(
            id: $"{FrameworkName}002",
            title: "System method must return void",
            messageFormat: "System '{0}' must return void, but it returns '{1}'",
            category: FrameworkName,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public static readonly DiagnosticDescriptor UsupportedParameter = new(
            id: $"{FrameworkName}003",
            title: "Unsupported system parameter",
            messageFormat: $$"""Parameter '{1}' of system '{0}' has type '{2}' which {{FrameworkName}} can't inject. """ +
            "Supported: Query<T>, Res<T>, ResMut<T>, EventReader<T>, EventWriter<T>, CommandBuffer",
            category: FrameworkName,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public static readonly DiagnosticDescriptor SystemHasNoParameters = new(
            id: $"{FrameworkName}004",
            title: "System has no parameters",
            messageFormat: $$"""System '{0}' has no parameters, so {{FrameworkName}} can't register it. """
                + "Add at least one injectable parameter.",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );



        // --- Query Diagnostics (TECS1xx) ---

        public static readonly DiagnosticDescriptor QueryMustBeRefStruct = new(
            id: $"{FrameworkName}101",
            title: "Query struct must be a ref struct",
            messageFormat: "Query struct '{0}' must be declared as a 'ref struct'",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public static readonly DiagnosticDescriptor GenericQueryNotSupported = new(
            id: $"{FrameworkName}102",
            title: "Generic query structs are not supported",
            messageFormat: "Query struct '{0}' cannot declare generic type parameters",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public static readonly DiagnosticDescriptor QueryHasNoRequiredComponents = new(
            id: $"{FrameworkName}103",
            title: "Query struct has no required component fields",
            messageFormat: "Query struct '{0}' must declare at least one required component field (non-Entity, non-Optional)",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public static readonly DiagnosticDescriptor MixedSpanAndNonSpan = new(
            id: $"{FrameworkName}104",
            title: "Cannot mix span and non-span query fields",
            messageFormat: "Query struct '{0}' cannot mix Span/ReadOnlySpan fields with non-span component fields",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public static readonly DiagnosticDescriptor InvalidSpanQueryMember = new(
            id: $"{FrameworkName}105",
            title: "Unsupported member or attribute on span query",
            messageFormat: "Span query struct '{0}' cannot use {1} because raw dense spans do not support per-entity filtering or metadata",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public static readonly DiagnosticDescriptor DuplicateComponentType = new(
            id: $"{FrameworkName}106",
            title: "Duplicate component type in query struct",
            messageFormat: "Query struct '{0}' declares '{1}' more than once",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public static readonly DiagnosticDescriptor UnmatchedChangedFilter = new(
            id: $"{FrameworkName}107",
            title: "Changed filter does not match a required component field",
            messageFormat: "Query struct '{0}' specifies [Changed<{1}>], which is not a required component field and will be ignored",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        public static readonly DiagnosticDescriptor ConflictingWithWithout = new(
            id: $"{FrameworkName}108",
            title: "Conflicting With and Without filters",
            messageFormat: "Query struct '{0}' specifies both [With<{1}>] and [Without<{1}>], so it will never match any entity",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        public static DiagnosticDescriptor GetById(string id) => id switch
        {
            $"{FrameworkName}101" => QueryMustBeRefStruct,
            $"{FrameworkName}102" => GenericQueryNotSupported,
            $"{FrameworkName}103" => QueryHasNoRequiredComponents,
            $"{FrameworkName}104" => MixedSpanAndNonSpan,
            $"{FrameworkName}105" => InvalidSpanQueryMember,
            $"{FrameworkName}106" => DuplicateComponentType,
            $"{FrameworkName}107" => UnmatchedChangedFilter,
            $"{FrameworkName}108" => ConflictingWithWithout,
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, $"Unknown {FrameworkName} diagnostic ID.")
        };
    }
}
