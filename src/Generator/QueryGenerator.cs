using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Data.Common;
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
        QueryModel model
    )
    {
        string source = GenerateSourceCode(model);
        string hintPrefix = string.IsNullOrEmpty(model.NamespaceName)
            ? ""
            : $"{model.NamespaceName}.";
        context.AddSource($"{hintPrefix}{model.StructName}Extensions.g.cs", source);
    }

    // --- Phase 1: Parsing ---
    private static QueryModel? ParseQueryModel(GeneratorSyntaxContext ctx)
    {   

        var structDecl = (StructDeclarationSyntax)ctx.Node;
        if (structDecl.TypeParameterList != null)
            return null;
        var symbol = ctx.SemanticModel.GetDeclaredSymbol(structDecl) as INamedTypeSymbol;

        if (symbol is null)
            return null;

        string Namespace = GetNamespace(symbol);

        var withTypes = new List<string>();
        var withoutTypes = new List<string>();
        var changedTypes = new List<string>();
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

                    if (attrName == "With")
                        withTypes.Add(typeArg);
                    else if (attrName == "Without")
                        withoutTypes.Add(typeArg);
                    else if (attrName == "Changed")
                        changedTypes.Add(typeArg);
                }
            }
        }

        if (!isQuery)
            return null;

        string entityFieldName = null;
        var fields = new List<QueryField>();
        var optional = new List<QueryField>();
        bool optionalMut = false;

        foreach (var f in structDecl.Members.OfType<FieldDeclarationSyntax>())
        {
            TypeSyntax typeSyntax = f.Declaration.Type;
            string rawType = typeSyntax.ToString();
            string cleanType = rawType;
            bool fieldIsSpan = false;
            bool fieldIsOptional = false;
            bool fieldIsOptionalMut = false;
            // Unwrap Span<T> to extract 'T' (e.g. Position) for SparseSet lookups
            if (typeSyntax is GenericNameSyntax genericType)
            {
                if (genericType.Identifier.Text == "Span")
                {
                    cleanType = genericType.TypeArgumentList.Arguments[0].ToString();
                    fieldIsSpan = true;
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

            string fieldName = f.Declaration.Variables.First().Identifier.Text;
            bool isReadonly = IsReadonly(f);

            if (cleanType == "Entity")
            {
                entityFieldName = fieldName;
            }
            else if (fieldIsOptional)
            {
                optional.Add(
                    new QueryField(
                        Type: cleanType,
                        Name: fieldName,
                        IsRef: fieldIsOptionalMut,
                        IsReadonly: false
                    )
                );
            }
            else
            {
                if (!fieldIsSpan)
                    isSpan = false;

                fields.Add(
                    new QueryField(
                        Type: cleanType, // Stores "Position" instead of "Span<Position>"
                        Name: fieldName,
                        IsRef: typeSyntax is RefTypeSyntax,
                        IsReadonly: isReadonly
                    )
                );
            }
        }

        if (fields.Count == 0)
            return null;

        return new QueryModel(
            isSpan,
            structDecl.Identifier.Text,
            Namespace,
            entityFieldName,
            new (fields.ToImmutableArray()),
            new (withTypes.ToImmutableArray()),
            new (withoutTypes.ToImmutableArray()),
            new (changedTypes.ToImmutableArray()),
            new (optional.ToImmutableArray())
        );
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
            StringBuilder spans = new();
            for (int i = 0; i < model.Fields.Count; i++)
            {
                var field = model.Fields[i];
                string comma = (i == model.Fields.Count - 1) ? "" : ",";
                string refStr = field.IsRef ? "ref" : "";
                spans.AppendLine(
                    $"        {field.Name} = CollectionsMarshal.AsSpan(query.World.GetSparseSet<{field.Type}>().GetDense()){comma}"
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

                        public static {{model.StructName}} Single(this Query<{{model.StructName}}> query){
                            return new {{model.StructName}}{ 
                                {{spans}}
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
        bool needTick = false;
        bool isMultiComponent = model.Fields.Count > 1;
        for (int i = 0; i < model.Fields.Count; i++)
        {
            var field = model.Fields[i];
            fields.AppendLine($"        private ref {field.Type} _dense{i};");
            fields.AppendLine($"        internal int _idx{i};");

            constructors.AppendLine($"            var set{i} = _ecs.GetSparseSet<{field.Type}>();");
            constructors.AppendLine(
                $"            _dense{i} = ref MemoryMarshal.GetReference(CollectionsMarshal.AsSpan(set{i}.GetDense()));"
            );

            if (isMultiComponent)
            {
                fields.AppendLine($"        private readonly int[][] _sparse{i};");
                fields.AppendLine($"        private ref int _cachedPage{i};");
                constructors.AppendLine($"          _sparse{i} = set{i}.GetSparseSet();");
                constructors.AppendLine($"          _cachedPage{i} = ref Unsafe.NullRef<int>();");
            }

            bool isChanged = model.ChangedTypes.Contains(field.Type);
            if (!field.IsReadonly || isChanged)
            {
                fields.AppendLine($"    private ref Tick _ticks{i};");
                constructors.AppendLine(
                    $"            _ticks{i} = ref MemoryMarshal.GetReference(set{i}.GetLastTicks());"
                );
                needTick = true;
            }
        }

        if (isMultiComponent)
        {
            fields.AppendLine($"        private int _cachedPageIndex;");
            constructors.AppendLine($"          _cachedPageIndex = -1;");
        }

        if (needTick)
        {
            fields.AppendLine($"        private Tick _currentTick;");
            constructors.AppendLine("        _currentTick = _ecs.GlobalTick;");
                
        }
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

    private static string GenerateSmallestSetOptimization(QueryModel model)
    {
        var sb = new StringBuilder();
        if (model.Fields.Count > 1)
        {
            for (int i = 0; i < model.Fields.Count - 1; i++)
            {
                sb.Append(i == 0 ? "            if(" : "            else if(");
                for (int j = i; j < model.Fields.Count; j++)
                {
                    if (i == j)
                        continue;
                    sb.Append($"set{i}.Size < set{j}.Size");
                    if (j < model.Fields.Count - 1)
                        sb.Append(" && ");
                }
                sb.AppendLine(")");
                sb.AppendLine("            {");
                sb.AppendLine($"                _indexDriver = {i};");
                sb.AppendLine(
                    $"                _entities  = ref MemoryMarshal.GetReference(CollectionsMarshal.AsSpan(set{i}.GetEntities()));"
                );
                sb.AppendLine($"                _denseLength = set{i}.Size;");
                sb.AppendLine("            }");
            }
            sb.AppendLine("            else");
            sb.AppendLine("            {");
            sb.AppendLine($"                _indexDriver = {model.Fields.Count - 1};");
            sb.AppendLine(
                $"                _entities = ref MemoryMarshal.GetReference(CollectionsMarshal.AsSpan(set{model.Fields.Count - 1}.GetEntities()));"
            );
            sb.AppendLine($"                _denseLength = set{model.Fields.Count - 1}.Size;");
            sb.AppendLine("            }");
        }
        else
        {
            sb.AppendLine(
                $"            _entities = ref MemoryMarshal.GetReference(CollectionsMarshal.AsSpan(set0.GetEntities()));"
            );
            sb.AppendLine($"            _denseLength = set0.Size;");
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

    private static string GenerateMoveNextLogic(QueryModel model, string filterChecks)
    {
        var sb = new StringBuilder();
        bool hasFilters = !string.IsNullOrEmpty(filterChecks);

        sb.AppendLine("        [MethodImpl(MethodImplOptions.AggressiveInlining)]");
        sb.AppendLine("        public bool MoveNext()");
        sb.AppendLine("        {");
        sb.AppendLine("            int index = _index;");
        sb.AppendLine("            int denseLength = _denseLength;");
        sb.AppendLine();

        if(model.Fields.Count == 1)
        {
            sb.AppendLine("         while(++index < denseLength){");
            if (hasFilters)
            {
                sb.AppendLine("             Entity entity = Unsafe.Add(ref _entities, index);");
                sb.AppendLine(filterChecks);
            }
            if (model.ChangedTypes.Contains(model.Fields[0].Type))
            {
                sb.AppendLine("             if(Unsafe.Add(ref _ticks0, index) <= _systemTick) continue;");

            }
            sb.AppendLine("             _index = index;");
            sb.AppendLine("             _idx0 = index;");
            if (!model.Fields[0].IsReadonly)
            {
                sb.AppendLine("             Unsafe.Add(ref _ticks0, index) = _currentTick;");
            }
            sb.AppendLine("             return true;");
            sb.AppendLine("         }");
            sb.AppendLine();
            sb.AppendLine("         _index = index;");
            sb.AppendLine("         return false;");
            sb.AppendLine("     }");

            return sb.ToString();
        }

        sb.AppendLine("            switch (_indexDriver) {");

        for (int driver = 0; driver < model.Fields.Count; driver++)
        {
            sb.AppendLine($"                case {driver}:");
            sb.AppendLine($"                    while(++index < _denseLength) {{");
            sb.AppendLine(
                          $"                        Entity entity = Unsafe.Add(ref _entities, index);");
            sb.AppendLine($"                        int entityId = entity.Id;");
            sb.AppendLine($"                        int pageIndex = entityId >> 12; // Page shift");
            sb.AppendLine($"                        int pageOffset = entityId & 4095; // Page mask");

            
            if (model.ChangedTypes.Contains(model.Fields[driver].Type))
            {
                sb.AppendLine(
                    $"                        if (Unsafe.Add(ref _ticks{driver}, _index) <= _systemTick) continue;"
                );
            }

            sb.AppendLine($"                         if (pageIndex != _cachedPageIndex && !TryLoadPages{driver}(pageIndex)) continue;");
            sb.AppendLine();

            for (int other = 0; other < model.Fields.Count; other++)
            {
                if (driver == other)
                    continue;

                sb.AppendLine($"                        int idx{other} = Unsafe.Add(ref _cachedPage{other}, pageOffset);");
                sb.AppendLine($"                        if (idx{other} < 0) continue;");
                if (model.ChangedTypes.Contains(model.Fields[other].Type))
                {
                    sb.AppendLine(
                        $"              if (Unsafe.Add(ref _ticks{other}, _idx{other}) <= _systemTick) continue;"
                    );
                }
            }
            if (hasFilters)
            {
                sb.Append(filterChecks);
            }

            sb.AppendLine();
            sb.AppendLine($"                        _index = index;");
            sb.AppendLine($"                        _idx{driver} = _index;");
            for (int other = 0; other < model.Fields.Count; other++)
            {
                if (driver == other)
                    continue;
                sb.AppendLine($"                        _idx{other} = idx{other};");
            }
            for (int i = 0; i < model.Fields.Count; i++)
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
        sb.AppendLine("         _index = index;");
        sb.AppendLine("         return false;");
        sb.AppendLine("     }");

        for(int driver = 0; driver < model.Fields.Count; driver++)
        {
            sb.AppendLine();
            sb.AppendLine("        [MethodImpl(MethodImplOptions.AggressiveInlining)]");
            sb.AppendLine($"        private bool TryLoadPages{driver}(int pageIndex)");
            sb.AppendLine("        {");

            for (int other = 0; other < model.Fields.Count; other++)
            {
                if (driver == other)
                    continue;

                sb.AppendLine(
                    $"            if ((uint)pageIndex >= (uint)_sparse{other}.Length) return false;"
                );
                sb.AppendLine($"            int[] page{other} = _sparse{other}[pageIndex];");
                sb.AppendLine($"            if (page{other} is null) return false;");
            }

            sb.AppendLine();
            for (int other = 0; other < model.Fields.Count; other++)
            {
                if (driver == other)
                    continue;

                sb.AppendLine(
                    $"            _cachedPage{other} = ref MemoryMarshal.GetArrayDataReference(page{other});"
                );
            }
            sb.AppendLine("            _cachedPageIndex = pageIndex;");
            sb.AppendLine("            return true;");
            sb.AppendLine("        }");
        }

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
                    $"                    {opt.Name} = _ecs.GetSparseSet<{opt.Type}>().GetReadonlyValue(CurrentEntity)"
                );
            }
            else
            {
                sb.AppendLine(
                    $"                    {opt.Name} = _ecs.GetSparseSet<{opt.Type}>().GetValue(CurrentEntity, _currentTick)"
                );
            }
        }
        return sb.ToString();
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

    private enum FieldAccess
    {
        Read = 1,
        Write = 2,
        ReadWrite = 3,
    }
}
