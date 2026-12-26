using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Generator;

[Generator(LanguageNames.CSharp)]
public class QueryGenerator : IIncrementalGenerator
{
    // --- Data Models ---
    private record QueryField(string Type, string Name, bool IsRef, bool IsReadonly);

    private record QueryModel(
        bool IsSpan,
        string StructName,
        string NamespaceName,
        string entityFieldName,
        EquatableArray<QueryField> Fields,
        EquatableArray<string> WithTypes,
        EquatableArray<string> WithoutTypes,
        EquatableArray<string> ChangedTypes,
        EquatableArray<QueryField> Optionals
    );



    private record QueryParseResult(
        QueryModel? Model,
        EquatableArray<DiagnosticInfo> Diagnostics
    );

    private static DiagnosticInfo CreateDiagnostic(
        DiagnosticDescriptor descriptor,
        Location location,
        params string[] messageArgs
    )
    {
        var lineSpan = location.GetLineSpan();
        return new DiagnosticInfo(
            descriptor,
            lineSpan.Path ?? string.Empty,
            location.SourceSpan,
            lineSpan.Span,
            new(messageArgs.ToImmutableArray())
        );
    }



    // --- Initialization ---
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var queryModels = context
            .SyntaxProvider.CreateSyntaxProvider(
                predicate: static (s, _) => IsRefStruct(s),
                transform: static (ctx, _) => ParseQueryModel(ctx)
            )
            .Where(static m => m is not null);

        context.RegisterSourceOutput(
            queryModels,
            static (spc, model) => Execute(spc, model)
        );
    }

    private static bool IsRefStruct(SyntaxNode node)
    {
        if (node is StructDeclarationSyntax structDecl)
        {
            return structDecl.Modifiers.Any(m => m.ValueText == "ref");
        }
        return false;
    }

    private static bool IsReadonly(FieldDeclarationSyntax fiedlDecl)
    {
        return fiedlDecl.Declaration.Type is RefTypeSyntax refType &&
            refType.ReadOnlyKeyword != default;
    }

    static string GetNamespace(INamedTypeSymbol symbol)
    {
        // If the struct isn't wrapped in a namespace, it's in the global namespace.
        if (symbol.ContainingNamespace == null || symbol.ContainingNamespace.IsGlobalNamespace)
        {
            return string.Empty;
        }

        // Otherwise, return the full namespace (e.g., "UnitTestsECS.Queries")
        return symbol.ContainingNamespace.ToDisplayString();
    }

    // --- Main Execution ---
    private static void Execute(
        SourceProductionContext context,
        QueryParseResult result
    )
    {
        foreach (var diag in result.Diagnostics)
        {
            context.ReportDiagnostic(diag.ToDiagnostic());
        }

        if (result.Model is null)
        {
            return;
        }
        string source = GenerateSourceCode(result.Model);
        string hintPrefix = string.IsNullOrEmpty(result.Model.NamespaceName)
            ? ""
            : $"{result.Model.NamespaceName}.";
        context.AddSource($"{hintPrefix}{result.Model.StructName}Extensions.g.cs", source);
    }

    private static QueryParseResult ParseQueryModel(GeneratorSyntaxContext ctx)
    {

        var structDecl = (StructDeclarationSyntax)ctx.Node;
        string structName = structDecl.Identifier.Text;
        if (structDecl.TypeParameterList != null)
            return null;
        var symbol = ctx.SemanticModel.GetDeclaredSymbol(structDecl) as INamedTypeSymbol;

        if (symbol is null)
            return null;

        string Namespace = GetNamespace(symbol);

        var withTypes = new List<(string Type, Location Location)>();
        var withoutTypes = new List<(string Type, Location loc)>();
        var changedTypes = new List<(string Type, Location loc)>();
        bool isQuery = false;
        bool isSpan = true;

        foreach (var attrList in structDecl.AttributeLists)
        {
            foreach (var attr in attrList.Attributes)
            {
                if (attr.Name is IdentifierNameSyntax nameSyntax)
                {
                    if (nameSyntax.Identifier.Text is "Query")
                        isQuery = true;
                }
                else if (attr.Name is GenericNameSyntax genericName)
                {
                    string attrName = genericName.Identifier.Text;
                    string typeArg = genericName.TypeArgumentList.Arguments[0].ToString();
                    Location loc = attr.GetLocation();

                    if (attrName == "With")
                        withTypes.Add((typeArg, loc));
                    else if (attrName == "Without")
                        withoutTypes.Add((typeArg, loc));
                    else if (attrName == "Changed")
                        changedTypes.Add((typeArg, loc));
                }
            }
        }

        if (!isQuery)
            return null;
        /*
        "TECS001"	"TECS101"	QueryMustBeRefStruct
        "TECS002"	"TECS102"	GenericQueryNotSupported
        "TECS003"	"TECS103"	QueryHasNoRequiredComponents
        "TECS004"	"TECS104"	MixedSpanAndNonSpan
        "TECS005"	"TECS105"	InvalidSpanQueryMember
        "TECS006"	"TECS106"	DuplicateComponentType
        "TECS007"	"TECS107"	UnmatchedChangedFilter
        "TECS008"	"TECS108"	ConflictingWithWithout
        */

        bool hasError = false;
        List<DiagnosticInfo> diagnostics = new();

        if (!IsRefStruct(structDecl))
        {
            diagnostics.Add(CreateDiagnostic(TECSDiagnostics.QueryMustBeRefStruct, structDecl.GetLocation(), structName));
            hasError = true;
        }


        if (structDecl.TypeParameterList != null)
        {
            diagnostics.Add(CreateDiagnostic(TECSDiagnostics.GenericQueryNotSupported, structDecl.GetLocation(), structName));
            hasError = true;
        }

        // Return early to avoid noisy cascading diagnostics
        if (hasError)
        {
            return new QueryParseResult(null, new EquatableArray<DiagnosticInfo>(diagnostics.ToImmutableArray()));
        }

        string entityFieldName = null;
        Location? entityFieldLocation = null;
        var fields = new List<QueryField>();
        var optional = new List<QueryField>();
        var optionalLocations = new List<(string type, Location location)>();
        var nonSpanLocations = new List<Location>();
        var seenComponentTypes = new HashSet<string>();
        bool optionalMut = false;
        bool hasAnySpan = false;

        foreach (var f in structDecl.Members.OfType<FieldDeclarationSyntax>())
        {
            TypeSyntax typeSyntax = f.Declaration.Type;
            string rawType = typeSyntax.ToString();
            string cleanType = rawType;
            bool fieldIsSpan = false;
            bool fieldIsReadonlySpan = false;
            bool fieldIsOptional = false;
            bool fieldIsOptionalMut = false;

            // Unwrap Span<T> to extract 'T' (e.g. Position) for SparseSet lookups
            if (typeSyntax is GenericNameSyntax genericType && genericType.TypeArgumentList.Arguments.Count == 1)
            {
                if (genericType.Identifier.Text == "Span")
                {
                    cleanType = genericType.TypeArgumentList.Arguments[0].ToString();
                    fieldIsSpan = true;
                    hasAnySpan = true;
                }
                else if (genericType.Identifier.Text == "ReadOnlySpan")
                {
                    cleanType = genericType.TypeArgumentList.Arguments[0].ToString();
                    fieldIsSpan = true;
                    fieldIsReadonlySpan = true;
                    hasAnySpan = true;

                }
                else if (genericType.Identifier.Text == "Option")
                {
                    cleanType = genericType.TypeArgumentList.Arguments[0].ToString();
                    fieldIsOptional = true;
                }
                else if (genericType.Identifier.Text == "OptionMut")
                {
                    cleanType = genericType.TypeArgumentList.Arguments[0].ToString();
                    fieldIsOptional = true;
                    fieldIsOptionalMut = true;
                }
            }
            else if (typeSyntax is RefTypeSyntax refType)
            {
                cleanType = refType.Type.ToString();
            }


            bool isRef = typeSyntax is RefTypeSyntax;
            bool isReadonly = fieldIsReadonlySpan || (!isRef && !fieldIsSpan) || IsReadonly(f);

            // Catch lines with more than 1 variable declared
            // ref struct TestQuery{
            //      ref Position a, b; <- catch b and return diagnostic      
            // }
            foreach (var variable in f.Declaration.Variables)
            {
                string fieldName = variable.Identifier.Text;
                Location loc = variable.GetLocation();
                if (cleanType == "Entity")
                {
                    if (entityFieldName is not null)
                    {
                        diagnostics.Add(CreateDiagnostic(
                            TECSDiagnostics.DuplicateComponentType,
                            loc,
                            structName,
                            "Entity"
                        ));
                        hasError = true;
                    }
                    else
                    {
                        entityFieldName = fieldName;
                        entityFieldLocation = loc;
                    }
                }
                else if (fieldIsOptional)
                {
                    if (!seenComponentTypes.Add(cleanType))
                    {
                        diagnostics.Add(CreateDiagnostic(
                            TECSDiagnostics.DuplicateComponentType,
                            loc,
                            structName,
                            cleanType
                        ));
                        hasError = true;
                    }
                    optional.Add(
                        new QueryField(
                            Type: cleanType,
                            Name: fieldName,
                            IsRef: fieldIsOptionalMut,
                            IsReadonly: false
                        )
                    );
                    optionalLocations.Add((cleanType, loc));
                }
                else
                {
                    if (!seenComponentTypes.Add(cleanType))
                    {
                        diagnostics.Add(CreateDiagnostic(
                            TECSDiagnostics.DuplicateComponentType,
                            loc,
                            structName,
                            cleanType
                        ));
                        hasError = true;
                    }
                    if (!fieldIsSpan)
                    {
                        isSpan = false;
                        nonSpanLocations.Add(loc);
                    }

                    fields.Add(
                        new QueryField(
                            Type: cleanType, // Stores "Position" instead of "Span<Position>"
                            Name: fieldName,
                            IsRef: isRef,
                            IsReadonly: isReadonly
                        )
                    );
                }
            }

        }
        if (fields.Count == 0)
        {
            diagnostics.Add(CreateDiagnostic(
                TECSDiagnostics.QueryHasNoRequiredComponents,
                structDecl.Identifier.GetLocation(),
                structName
            ));
            hasError = true;

        }

        // Reject mixed Span/non-Span structs and multi-component or filtered Span queries
        if (hasAnySpan)
        {
            if (!isSpan)
            {
                foreach (var loc in nonSpanLocations)
                {
                    diagnostics.Add(CreateDiagnostic(
                        TECSDiagnostics.MixedSpanAndNonSpan,
                        loc,
                        structName
                    ));
                }
                hasError = true;
            }

            foreach (var w in withTypes)
            {
                diagnostics.Add(CreateDiagnostic(
                    TECSDiagnostics.InvalidSpanQueryMember,
                    w.Location,
                    structName,
                    $"[With<{w.Type}>]"
                ));
                hasError = true;
            }

            foreach (var w in withoutTypes)
            {
                diagnostics.Add(CreateDiagnostic(
                    TECSDiagnostics.InvalidSpanQueryMember,
                    w.loc,
                    structName,
                    $"[Without<{w.Type}>]"
                ));
                hasError = true;
            }

            foreach (var w in changedTypes)
            {
                diagnostics.Add(CreateDiagnostic(
                    TECSDiagnostics.InvalidSpanQueryMember,
                    w.loc,
                    structName,
                    $"[Changed<{w.Type}>]"
                ));
                hasError = true;
            }
            foreach (var opt in optionalLocations)
            {
                diagnostics.Add(CreateDiagnostic(
                    TECSDiagnostics.InvalidSpanQueryMember,
                    opt.location,
                    structName,
                    $"an optional field for '{opt.type}'"
                ));
                hasError = true;
            }
            if (entityFieldLocation is not null)
            {
                diagnostics.Add(CreateDiagnostic(
                    TECSDiagnostics.InvalidSpanQueryMember,
                    entityFieldLocation,
                    structName,
                    "an 'Entity' field"
                ));
                hasError = true;
            }

        }
        else
        {
            if (changedTypes.Count > 0)
            {
                var requiredType = new HashSet<string>(fields.Select(f => f.Type));
                foreach (var c in changedTypes)
                {
                    if (!requiredType.Contains(c.Type))
                    {
                        diagnostics.Add(CreateDiagnostic(
                            TECSDiagnostics.UnmatchedChangedFilter,
                            c.loc,
                            structName,
                            c.Type
                        ));
                    }
                }
            }

            if (withTypes.Count > 0 && withoutTypes.Count > 0)
            {
                var withSet = new HashSet<string>(withTypes.Select(w => w.Type));
                foreach (var wo in withoutTypes)
                {
                    if (withSet.Contains(wo.Type))
                    {
                        diagnostics.Add(CreateDiagnostic(
                            TECSDiagnostics.ConflictingWithWithout,
                            wo.loc,
                            structName,
                            wo.Type
                        ));
                    }
                }
            }
        }

        if (hasError)
        {
            return new QueryParseResult(null, new(diagnostics.ToImmutableArray()));
        }

        var model = new QueryModel(
            isSpan,
            structDecl.Identifier.Text,
            Namespace,
            entityFieldName,
            new(fields.ToImmutableArray()),
            new(withTypes.Select(w => w.Type).ToImmutableArray()),
            new(withoutTypes.Select(wo => wo.Type).ToImmutableArray()),
            new(changedTypes.Select(c => c.Type).ToImmutableArray()),
            new(optional.ToImmutableArray())
        );

        return new(model, new(diagnostics.ToImmutableArray()));
    }

    // --- Phase 2: Generation ---
    private static string GenerateSourceCode(QueryModel model)
    {
        string namespaceStart = string.IsNullOrEmpty(model.NamespaceName)
            ? ""
            : $"namespace {model.NamespaceName}\n{{";
        var namespaceEnd = string.IsNullOrEmpty(model.NamespaceName) ? "" : "}";
        if (model.IsSpan)
        {
            StringBuilder setupSB = new();
            StringBuilder assignSB = new();
            bool hasWrites = model.Fields.Any(f => !f.IsReadonly);
            if (hasWrites)
            {
                setupSB.AppendLine("            Tick currentTick = ecs.GlobalTick;");
            }

            for (int i = 0; i < model.Fields.Count; i++)
            {
                var field = model.Fields[i];
                setupSB.AppendLine($"           var set{i} = ecs.GetSparseSet<{field.Type}>();");
                if (!field.IsReadonly)
                {
                    setupSB.AppendLine(
                        $"            set{i}.GetLastTicks().Slice(0, set{i}.Size).Fill(currentTick);"
                    );
                }

                string comma = i < model.Fields.Count - 1 ? "," : "";
                assignSB.AppendLine(
                    $"                {field.Name} = CollectionsMarshal.AsSpan(set{i}.GetDense()){comma}"
                );
            }

            return $$"""
                // <auto-generated/>
                using System;
                using System.Runtime.InteropServices;
                using System.Runtime.CompilerServices;
                using TECS;
                using TECS.Query;
                using TECS.Resources;

                {{namespaceStart}}

                    public static class {{model.StructName}}Extensions
                    {
                        {{GenerateAccess(FieldAccess.Read, model)}}
                        {{GenerateAccess(FieldAccess.Write, model)}}
                        
                        /// <summary>
                        /// Returns raw dense spans for each requested component without enforcing index alignment between them.
                        /// </summary>
                        /// <remarks>
                        /// Separate sparse sets are not guaranteed to stay aligned index-for-index. Because a caller may
                        /// intentionally rely on a coupled subset (such as only the first N entities) or work with unrelated
                        /// spans, this method performs no length or entity-alignment checks. If you expect full
                        /// entity-for-entity alignment, validate it at the call site (for example with
                        /// <c>Debug.Assert(a.Length == b.Length)</c>).
                        /// </remarks>
                        public static {{model.StructName}} Single(this Query<{{model.StructName}}> query){
                            var ecs = query.World;
                        {{setupSB}}
                            return new {{model.StructName}}{ 
                                {{assignSB}}
                            };
                        }
                    }
                {{namespaceEnd}}
                """;
        }
        var fieldsSB = new StringBuilder();
        var constructorsSB = new StringBuilder();
        var moveNextChecks = new StringBuilder();

        GenerateComponentCaches(model, fieldsSB, constructorsSB);
        GenerateFilterCaches(model, fieldsSB, constructorsSB, moveNextChecks);

        string smallestSetLogic = GenerateSmallestSetOptimization(model);
        string moveNextLogic = GenerateMoveNextLogic(model, moveNextChecks.ToString());
        string fieldAssignments = GenerateCurrentAssignments(model);

        bool needsEntity = model.Fields.Count > 1 || !string.IsNullOrEmpty(model.entityFieldName);
        string entityLocal = needsEntity
            ? "Entity entity = Unsafe.Add(ref _entities, _index);"
            : "";

        string singleMethod = GenerateSingleMethod(model);
        string readAccess = GenerateAccess(FieldAccess.Read, model);
        string writeAccess = GenerateAccess(FieldAccess.Write, model);
        string getMethod = GenerateGetMethod(model);
        return $$"""
            // <auto-generated/>
            using System;
            using System.Runtime.InteropServices;
            using System.Runtime.CompilerServices;
            using TECS;
            using TECS.Query;
            using TECS.Result;
            using TECS.Resources;

            {{namespaceStart}}

                public static class {{model.StructName}}Extensions
                {
                    {{readAccess}}
                    {{writeAccess}}
                    public static {{model.StructName}}Enumerator GetEnumerator(this Query<{{model.StructName}}> query)
                    {
                        return new {{model.StructName}}Enumerator(query.World, query.SystemTick);
                    }

                    {{singleMethod}}
                    
                    {{getMethod}}
                }



                public ref struct {{model.StructName}}Enumerator
                {
                    private readonly ECS _ecs;
                    private ref Entity _entities;
            {{fieldsSB}}
                    private readonly int _denseLength;
                    private int _index;
                    private int _indexDriver;
                    private readonly Tick _systemTick;

                    public {{model.StructName}}Enumerator(ECS ecs, Tick systemTick)
                    {
                        _ecs = ecs;
                        _index = -1;
                        _systemTick = systemTick;

            {{constructorsSB}}
            {{smallestSetLogic}}
                    }
    
            {{moveNextLogic}}
                     

                    public {{model.StructName}} Current
                    {
                        [MethodImpl(MethodImplOptions.AggressiveInlining)]
                        get
                        {
                            {{entityLocal}}
                            return new {{model.StructName}}
                            {
            {{fieldAssignments}}
                            };
                        }
                    }

                    public Entity CurrentEntity{
                        [MethodImpl(MethodImplOptions.AggressiveInlining)]
                        get{
                            return Unsafe.Add(ref _entities, _index);
                        }
                    }
                }

            {{namespaceEnd}}
            """;
    }

    // --- Generation Helpers ---
    private static void GenerateComponentCaches(
            QueryModel model,
            StringBuilder fields,
            StringBuilder constructors
        )
    {
        bool needTick = model.Optionals.Any(o => o.IsRef);
        int otherCount = model.Fields.Count - 1;
        bool isMultiComponent = otherCount > 0;

        for (int i = 0; i < model.Fields.Count; i++)
        {
            var field = model.Fields[i];
            fields.AppendLine($"        private ref {field.Type} _dense{i};");
            fields.AppendLine($"        internal int _idx{i};");

            constructors.AppendLine($"            var set{i} = _ecs.GetSparseSet<{field.Type}>();");
            constructors.AppendLine(
                $"            _dense{i} = ref MemoryMarshal.GetReference(CollectionsMarshal.AsSpan(set{i}.GetDense()));"
            );

            bool isChanged = model.ChangedTypes.Contains(field.Type);
            if (!field.IsReadonly || isChanged)
            {
                fields.AppendLine($"        private ref Tick _ticks{i};");
                constructors.AppendLine(
                    $"            _ticks{i} = ref MemoryMarshal.GetReference(set{i}.GetLastTicks());"
                );
                needTick = true;
            }
        }

        for (int k = 0; k < otherCount; k++)
        {
            fields.AppendLine($"        private readonly int[][] _sparseOther{k};");
            fields.AppendLine($"        private ref int _cachedPageOther{k};");
            constructors.AppendLine($"            _cachedPageOther{k} = ref Unsafe.NullRef<int>();");
        }

        if (isMultiComponent)
        {
            fields.AppendLine("        private int _cachedPageIndex;");
            constructors.AppendLine("            _cachedPageIndex = -1;");
        }

        if (needTick)
        {
            fields.AppendLine("        private readonly Tick _currentTick;");
            constructors.AppendLine("            _currentTick = _ecs.GlobalTick;");
        }
    }

    private static string GenerateSmallestSetOptimization(QueryModel model)
    {
        var sb = new StringBuilder();
        int count = model.Fields.Count;

        if (count == 1)
        {
            sb.AppendLine(
                "            _entities = ref MemoryMarshal.GetReference(CollectionsMarshal.AsSpan(set0.GetEntities()));"
            );
            sb.AppendLine("            _denseLength = set0.Size;");
            return sb.ToString();
        }

        for (int driver = 0; driver < count; driver++)
        {
            if (driver < count - 1)
            {
                sb.Append(driver == 0 ? "            if (" : "            else if (");
                bool firstCond = true;
                for (int j = driver + 1; j < count; j++)
                {
                    if (!firstCond)
                        sb.Append(" && ");
                    sb.Append($"set{driver}.Size <= set{j}.Size");
                    firstCond = false;
                }
                sb.AppendLine(")");
            }
            else
            {
                sb.AppendLine("            else");
            }

            sb.AppendLine("            {");
            sb.AppendLine($"                _indexDriver = {driver};");
            sb.AppendLine(
                $"                _entities = ref MemoryMarshal.GetReference(CollectionsMarshal.AsSpan(set{driver}.GetEntities()));"
            );
            sb.AppendLine($"                _denseLength = set{driver}.Size;");

            for (int k = 0; k < count - 1; k++)
            {
                int comp = k < driver ? k : k + 1;
                sb.AppendLine($"                _sparseOther{k} = set{comp}.GetSparseSet();");
            }
            sb.AppendLine("            }");
        }

        return sb.ToString();
    }

    private static string GenerateMoveNextLogic(QueryModel model, string filterChecks)
    {
        var sb = new StringBuilder();
        int count = model.Fields.Count;
        int otherCount = count - 1;
        bool hasFilters = !string.IsNullOrEmpty(filterChecks);

        sb.AppendLine("        [MethodImpl(MethodImplOptions.AggressiveInlining)]");
        sb.AppendLine("        public bool MoveNext()");
        sb.AppendLine("        {");
        sb.AppendLine("            int index = _index;");
        sb.AppendLine("            int denseLength = _denseLength;");
        sb.AppendLine();

        // Single-component fast path
        if (count == 1)
        {
            sb.AppendLine("            while (++index < denseLength)");
            sb.AppendLine("            {");
            if (hasFilters)
            {
                sb.AppendLine("                Entity entity = Unsafe.Add(ref _entities, index);");
                sb.Append(filterChecks);
            }
            if (model.ChangedTypes.Contains(model.Fields[0].Type))
            {
                sb.AppendLine(
                    "                if (Unsafe.Add(ref _ticks0, index) <= _systemTick) continue;"
                );
            }
            sb.AppendLine("                _index = index;");
            sb.AppendLine("                _idx0 = index;");
            if (!model.Fields[0].IsReadonly)
            {
                sb.AppendLine("                Unsafe.Add(ref _ticks0, index) = _currentTick;");
            }
            sb.AppendLine("                return true;");
            sb.AppendLine("            }");
            sb.AppendLine();
            sb.AppendLine("            _index = index;");
            sb.AppendLine("            return false;");
            sb.AppendLine("        }");
            return sb.ToString();
        }

        // Multi-component path: outer switch + N-1 non-driver page caches
        sb.AppendLine("            switch (_indexDriver)");
        sb.AppendLine("            {");

        for (int driver = 0; driver < count; driver++)
        {
            sb.AppendLine($"                case {driver}:");
            sb.AppendLine("                    while (++index < denseLength)");
            sb.AppendLine("                    {");
            sb.AppendLine("                        Entity entity = Unsafe.Add(ref _entities, index);");
            sb.AppendLine("                        int entityId = entity.Id;");
            sb.AppendLine("                        int pageIndex = entityId >> 12;");
            sb.AppendLine("                        int pageOffset = entityId & 4095;");
            sb.AppendLine();

            if (model.ChangedTypes.Contains(model.Fields[driver].Type))
            {
                sb.AppendLine(
                    $"                        if (Unsafe.Add(ref _ticks{driver}, index) <= _systemTick) continue;"
                );
            }

            sb.AppendLine(
                "                        if (pageIndex != _cachedPageIndex && !TryLoadPages(pageIndex)) continue;"
            );
            sb.AppendLine();

            for (int k = 0; k < otherCount; k++)
            {
                int comp = k < driver ? k : k + 1;
                sb.AppendLine(
                    $"                        int idxOther{k} = Unsafe.Add(ref _cachedPageOther{k}, pageOffset);"
                );
                sb.AppendLine($"                        if (idxOther{k} < 0) continue;");

                if (model.ChangedTypes.Contains(model.Fields[comp].Type))
                {
                    sb.AppendLine(
                        $"                        if (Unsafe.Add(ref _ticks{comp}, idxOther{k}) <= _systemTick) continue;"
                    );
                }
            }

            if (hasFilters)
            {
                sb.Append(filterChecks);
            }

            sb.AppendLine();
            sb.AppendLine("                        _index = index;");
            sb.AppendLine($"                        _idx{driver} = index;");
            for (int k = 0; k < otherCount; k++)
            {
                int comp = k < driver ? k : k + 1;
                sb.AppendLine($"                        _idx{comp} = idxOther{k};");
            }

            for (int i = 0; i < count; i++)
            {
                if (!model.Fields[i].IsReadonly)
                {
                    sb.AppendLine(
                        $"                        Unsafe.Add(ref _ticks{i}, _idx{i}) = _currentTick;"
                    );
                }
            }

            sb.AppendLine("                        return true;");
            sb.AppendLine("                    }");
            sb.AppendLine("                    break;");
        }

        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            _index = index;");
        sb.AppendLine("            return false;");
        sb.AppendLine("        }");

        // Single shared page-boundary helper for all drivers
        sb.AppendLine();
        sb.AppendLine("        [MethodImpl(MethodImplOptions.AggressiveInlining)]");
        sb.AppendLine("        private bool TryLoadPages(int pageIndex)");
        sb.AppendLine("        {");

        for (int k = 0; k < otherCount; k++)
        {
            sb.AppendLine(
                $"            if ((uint)pageIndex >= (uint)_sparseOther{k}.Length) return false;"
            );
            sb.AppendLine($"            int[] page{k} = _sparseOther{k}[pageIndex];");
            sb.AppendLine($"            if (page{k} is null) return false;");
        }

        sb.AppendLine();
        for (int k = 0; k < otherCount; k++)
        {
            sb.AppendLine(
                $"            _cachedPageOther{k} = ref MemoryMarshal.GetArrayDataReference(page{k});"
            );
        }
        sb.AppendLine("            _cachedPageIndex = pageIndex;");
        sb.AppendLine("            return true;");
        sb.AppendLine("        }");

        return sb.ToString();
    }

    private static string GenerateCurrentAssignments(QueryModel model)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(model.entityFieldName))
        {
            sb.AppendLine($"                    {model.entityFieldName} = entity,");
        }
        for (int i = 0; i < model.Fields.Count; i++)
        {
            var field = model.Fields[i];
            string comma = (i == model.Fields.Count - 1) ? "" : ",";
            string refStr = field.IsRef ? "ref" : "";
            sb.AppendLine(
                $"                    {field.Name} = {refStr} Unsafe.Add(ref _dense{i}, _idx{i}){comma}"
            );
        }
        var optionalComma = model.Optionals.Count > 0 ? "," : "";
        sb.AppendLine(optionalComma);
        for (int i = 0; i < model.Optionals.Count; i++)
        {
            var opt = model.Optionals[i];
            string comma = (i == model.Optionals.Count - 1) ? "" : ",";
            if (!opt.IsRef)
            {
                sb.AppendLine(
                    $"                    {opt.Name} = _ecs.GetSparseSet<{opt.Type}>().GetReadonlyValue(CurrentEntity){comma} "
                );
            }
            else
            {
                sb.AppendLine(
                    $"                    {opt.Name} = _ecs.GetSparseSet<{opt.Type}>().GetValue(CurrentEntity, _currentTick){comma} "
                );
            }
        }
        return sb.ToString();
    }

    private static string GenerateSingleMethod(QueryModel model)
    {
        var idx = new StringBuilder();
        var getSets = new StringBuilder();
        var objectInit = new StringBuilder();
        string comma = "";

        if (!string.IsNullOrEmpty(model.entityFieldName))
        {
            objectInit.AppendLine($" {model.entityFieldName} = entity,");
        }
        for (int i = 0; i < model.Fields.Count; i++)
        {
            idx.AppendLine($"int idx{i} = enumerator._idx{i};");
            getSets.AppendLine(
                $"            var set{i} = _ecs.GetSparseSet<{model.Fields[i].Type}>();"
            );
            getSets.AppendLine(
                $"            ref var dense{i} = ref MemoryMarshal.GetReference(CollectionsMarshal.AsSpan(set{i}.GetDense()));"
            );

            comma = (i == model.Fields.Count - 1) ? "" : ",";
            string refStr = model.Fields[i].IsRef ? "ref" : "";
            objectInit.AppendLine(
                $" {model.Fields[i].Name} = {refStr} Unsafe.Add(ref dense{i}, idx{i}){comma}"
            );
        }
        if (model.Optionals.Count > 0 && model.Fields.Count > 0)
        {
            objectInit.AppendLine(",");
        }
        for (int i = 0; i < model.Optionals.Count; i++)
        {
            var opt = model.Optionals[i];
            comma = (i == model.Optionals.Count - 1) ? "" : ",";

            if (!opt.IsRef)
            {
                objectInit.AppendLine(
                    $"            {opt.Name} = query.World.GetSparseSet<{opt.Type}>().GetReadonlyValue(entity){comma}"
                );
            }
            else
            {
                objectInit.AppendLine(
                    $"            {opt.Name} = query.World.GetSparseSet<{opt.Type}>().GetValue(entity,query.World.GlobalTick){comma}"
                );
            }
        }

        bool needsEntity = model.Fields.Count > 1 || !string.IsNullOrEmpty(model.entityFieldName);
        string entity =
            (needsEntity || model.Optionals.Count > 0)
                ? "Entity entity = enumerator.CurrentEntity;"
                : "";

        string method = $$"""
                public static QueryResult<{{model.StructName}},QuerySingleError> Single(this Query<{{model.StructName}}> query)
                {
                    var enumerator = query.GetEnumerator();
                    bool hasFirst = enumerator.MoveNext();
                        if (!hasFirst)
                        {
                          return QuerySingleError.Empty; 
                        }
                        {{entity}}
                        {{idx}}
                        if (enumerator.MoveNext())
                        {
                          return QuerySingleError.Multiple;
                        }

                        var _ecs = query.World;

                        {{getSets}}
                        return new {{model.StructName}}{
                            {{objectInit}}
                        };
                }

            """;

        return method;
    }

    private static string GenerateAccess(FieldAccess fieldAccess, QueryModel model)
    {
        bool readOnly = fieldAccess == FieldAccess.Read;
        string access = readOnly ? "Reads" : "Writes";

        var names = new List<string>();

        foreach (var field in model.Fields)
            if (readOnly || !field.IsReadonly)
                names.Add($"typeof({field.Type})");

        foreach (var opt in model.Optionals)
            if (readOnly || opt.IsRef)
                names.Add($"typeof({opt.Type})");

        string types = string.Join(", ", names);
        return $$"""
            public static Type[] Get{{access}} = new Type[]{ 
              {{types}} 
                    };
            """;
    }

    private static string GenerateGetMethod(QueryModel model)
    {
        var structName = model.StructName;
        var components = new StringBuilder();
        var checks = new StringBuilder();
        var assignment = new StringBuilder();
        var optionals = new StringBuilder();

        string comma;
        for (int i = 0; i < model.Fields.Count; i++)
        {
            var field = model.Fields[i];
            components.AppendLine(
                $"            var comp{i} = query.World.GetSparseSet<{field.Type}>().GetValue(entity, query.World.GlobalTick) ;"
            );

            checks.AppendLine(
                $"            if(comp{i}.IsNone) return QueryOption<{structName}>.None();"
            );
            comma = (i == model.Fields.Count - 1) ? "" : ",";
            assignment.AppendLine($"            {field.Name} = ref comp{i}.Unwrap(){comma}");
        }

        comma = model.Optionals.Count > 0 ? "," : "";
        assignment.AppendLine(comma);
        for (int i = 0; i < model.Optionals.Count; i++)
        {
            var opt = model.Optionals[i];
            comma = (i == model.Optionals.Count - 1) ? "" : ",";
            if (!opt.IsRef)
            {
                assignment.AppendLine(
                    $"            {opt.Name} = query.World.GetSparseSet<{opt.Type}>().GetReadonlyValue(entity){comma}"
                );
            }
            else
            {
                assignment.AppendLine(
                    $"            {opt.Name} = query.World.GetSparseSet<{opt.Type}>().GetValue(entity, query.World.GlobalTick){comma}"
                );
            }
        }

        return $$"""
            public static QueryOption<{{structName}}> Get(this Query<{{structName}}> query, Entity entity){
              //Get components
                {{components}}

                {{checks}}
                var ret = QueryOption<{{structName}}>.Some(new {{structName}}{

                          {{assignment}}
                          });
                    return ret;
            }
            """;
    }

    private static void GenerateFilterCaches(
        QueryModel model,
        StringBuilder fields,
        StringBuilder constructors,
        StringBuilder checks
    )
    {
        for (int i = 0; i < model.WithTypes.Count; i++)
        {
            string type = model.WithTypes[i];
            fields.AppendLine($"        private readonly SparseSet<{type}> _with{i};");
            constructors.AppendLine($"            _with{i} = _ecs.GetSparseSet<{type}>();");
            checks.AppendLine($"                        if (!_with{i}.Contains(entity)) continue;");
        }

        for (int i = 0; i < model.WithoutTypes.Count; i++)
        {
            string type = model.WithoutTypes[i];
            fields.AppendLine($"        private readonly SparseSet<{type}> _without{i};");
            constructors.AppendLine($"            _without{i} = _ecs.GetSparseSet<{type}>();");
            checks.AppendLine(
                $"                        if (_without{i}.Contains(entity)) continue;"
            );
        }
    }

    private enum FieldAccess
    {
        Read = 1,
        Write = 2,
        ReadWrite = 3,
    }
}
