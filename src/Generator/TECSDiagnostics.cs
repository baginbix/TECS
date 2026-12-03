using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Generator
{
    internal static class TECSDiagnostics
    {
        private const string FrameworkName = "TECS";
        private const string Category      = "TECS";

        public static readonly DiagnosticDescriptor SystemMustBeStatic = new(
            id: $"{FrameworkName}001",
            title: "System method must be static",
            messageFormat: $$"""System '{0}' must be static so {{FrameworkName}} can register it. Add the 'static' modifer.""",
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
            "Supported: Query<T>, Res<T>, ResMut<T>, EventReader<T>, EventWriter<T>, CommandBuffer" ,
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

    }
} 