using System;
using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

foreach (var assembly in new[] { typeof(Compilation).Assembly, typeof(CSharpCompilation).Assembly })
{
    Console.WriteLine(assembly.FullName);
    if (assembly.GetName().Version != new Version(4, 8, 0, 0))
        throw new InvalidOperationException($"Unexpected Roslyn version: {assembly.FullName}");
}

var partialMethod = new MethodGenerateInfo(
    "void",
    "M",
    "await System.Threading.Tasks.Task.Yield();"
)
{
    GenerateType = MethodGenerateType.Partial,
    IsAsync = true,
};
var getterSource = TestHelper.CreateCompilation(
    "Getter",
    "class C { int P => throw new System.Exception(); }"
);
var property = (IPropertySymbol)getterSource.GetTypeByMetadataName("C")!.GetMembers("P")[0];
var body = property.GetGetMethodContent();
using (
    TestHelper.CompileAndLoadCollectible(
        "Members",
        $"partial class C {{ partial void M(); {partialMethod} int Read() {{ {body} }} }}"
    )
) { }
var field = new FieldGenerateInfo("global::System.Nullable<int>", "@class") { Default = "7" };
if (
    TestHelper.FieldCompilation<int?>(field) != 7
    || TestHelper.FieldCompilation<int?>(field, input: null) is not null
)
    throw new InvalidOperationException("Nullable keyword field did not round-trip.");
var pair = new PropertyGenerateInfo("(int A, string B)", "@event")
{
    ExpressionBody = "(1, \"ok\")",
};
if (TestHelper.PropertyCompilation<(int, string)>(pair) != (1, "ok"))
    throw new InvalidOperationException("Tuple property did not round-trip.");

var context = GeneratorContext.ForType<ProbeGenerator>();
var legacy = new FieldGenerateInfo("object", "Value") { Default = "\"seed\"" };
if (TestHelper.FieldCompilation<object>(context, legacy) is not "seed")
    throw new InvalidOperationException("Reading the field with a read context was not honored.");
using (
    var scope = TestHelper.CompileAndLoadCollectible(
        "Names",
        "namespace @namespace { public class @class { public @class Self; } }"
    )
)
{
    var member = scope.Assembly.GetType("namespace.class", true)!.GetField("Self")!;
    TestHelper.GenerateInfoCheck(
        new FieldGenerateInfo(member.FieldType.GetGlobalFullName(), "Self")
        {
            Accessibility = Accessibility.Public,
        },
        member
    );
}

// MethodCompilation: async awaiting and custom-host (struct readonly member) under Roslyn 4.8
var asyncMethod = new MethodGenerateInfo(
    "System.Threading.Tasks.Task<int>",
    "ComputeAsync",
    "return 42;"
)
{
    Accessibility = Accessibility.Public,
    IsAsync = true,
    IsStatic = true,
};
if (TestHelper.MethodCompilation<int>(asyncMethod) != 42)
    throw new InvalidOperationException("Async method compilation did not await the result.");
var readOnlyMethod = new MethodGenerateInfo("int", "ReadOnlyValue", "return 5;")
{
    Accessibility = Accessibility.Public,
    IsReadOnly = true,
};
var readOnlyHost = new MemberHost("internal struct Program");
if (TestHelper.MethodCompilationInHost<int>(readOnlyMethod, readOnlyHost) != 5)
    throw new InvalidOperationException(
        "In-host compilation did not execute the readonly struct method."
    );

// CreateCompilation(SyntaxTree[]): fixed assembly name and tree preservation
var tree = CSharpSyntaxTree.ParseText("class C {}", path: "C.cs");
var treeCompilation = TestHelper.CreateCompilation(
    new[] { tree },
    "FixedTrees",
    fixedAssemblyName: true
);
if (
    treeCompilation.AssemblyName != "FixedTrees"
    || treeCompilation.SyntaxTrees.Length != 1
    || ReferenceEquals(treeCompilation.SyntaxTrees[0], tree) is false
)
    throw new InvalidOperationException(
        "CreateCompilation(SyntaxTree[]) did not preserve trees or name."
    );

var sources = new[] { "class Input {}" };
var success = TestHelper.RunGeneratorFromCompilation(
    new ProbeGenerator(),
    TestHelper.CreateCompilation("Probe", sources)
);
success.ThrowIfErrors();
if (success.OutputCompilation.GetTypeByMetadataName("Generated") is null)
    throw new InvalidOperationException("Missing generated type.");

// VerifyIncrementalCaching: default object graph checking (trackedStepNames omitted) under Roslyn 4.8
var cleanRun = TestHelper.VerifyIncrementalCaching<CleanTrackingGenerator>(sources);
if (cleanRun.GeneratedTrees.Length != 1)
    throw new InvalidOperationException(
        "Incremental caching run did not produce the expected source."
    );
try
{
    TestHelper.VerifyIncrementalCaching<LeakingTrackingGenerator>(
        sources,
        verifySameTreeEdit: false
    );
    throw new InvalidOperationException(
        "Leaking Roslyn Location was not detected by default object graph check."
    );
}
catch (GenerateInfoException ex)
{
    if (
        ex.Message.Contains("Location") is false
        || ex.Message.Contains("LeakingStep") is false
        || ex.Message.Contains("LeakedLocation") is false
    )
        throw new InvalidOperationException($"Unexpected object graph error: {ex.Message}", ex);
}
TestHelper.VerifyIncrementalCaching<LeakingTrackingGenerator>(
    sources,
    checkObjectGraphForRoslynTypes: false,
    verifySameTreeEdit: false
);

// CORE-05: ref readonly parameters (RefReadOnlyParameter) under Roslyn 4.8
const string refReadonlySource =
    "namespace RefReadonly;\n"
    + "public class Service\n"
    + "{\n"
    + "    public void Accept(ref readonly int value) { }\n"
    + "}\n";
var refReadonlyCompilation = TestHelper.CreateCompilation(
    "RefReadonly",
    refReadonlySource,
    parseOptions: new CSharpParseOptions(LanguageVersion.CSharp12)
);
var accept =
    refReadonlyCompilation.GetTypeByMetadataName("RefReadonly.Service")!.GetMembers("Accept")[0]
        as IMethodSymbol
    ?? throw new InvalidOperationException("Missing ref readonly method.");
if (accept.Parameters[0].RefKind != RefKind.RefReadOnlyParameter)
    throw new InvalidOperationException(
        "ref readonly parameter was not parsed as RefReadOnlyParameter."
    );
if (accept.BuildInvocationStatement("svc", "1") != "svc.Accept(1);")
    throw new InvalidOperationException("ref readonly invocation should not add in by default.");
if (
    accept.BuildInvocationStatement("svc", new[] { "x" }, includeInModifier: true)
    != "svc.Accept(in x);"
)
    throw new InvalidOperationException("ref readonly invocation did not add in when requested.");
if (
    accept.BuildInvocationStatement("svc", new[] { "ref x" }, includeInModifier: true)
    != "svc.Accept(ref x);"
)
    throw new InvalidOperationException("ref readonly invocation did not preserve ref prefix.");
var refReadonlyCaller =
    "namespace RefReadonly;\n"
    + "public class Caller\n"
    + "{\n"
    + "    public void Run(Service svc, int x)\n"
    + "    {\n"
    + "        "
    + accept.BuildInvocationStatement("svc", "1")
    + "\n        "
    + accept.BuildInvocationStatement("svc", new[] { "x" }, includeInModifier: true)
    + "\n        "
    + accept.BuildInvocationStatement("svc", new[] { "ref x" }, includeInModifier: true)
    + "\n    }\n}\n";
var refReadonlyCallerCompilation = TestHelper.CreateCompilation(
    "RefReadonlyCaller",
    new[] { refReadonlySource, refReadonlyCaller },
    parseOptions: new CSharpParseOptions(LanguageVersion.CSharp12)
);
foreach (var diagnostic in refReadonlyCallerCompilation.GetDiagnostics())
{
    if (diagnostic.Severity == DiagnosticSeverity.Error)
        throw new InvalidOperationException($"ref readonly caller failed to compile: {diagnostic}");
}

// CORE-07: nullable reference annotation digest under Roslyn 4.8
const string nullableHintSource =
    "#nullable enable\n"
    + "using System.Collections.Generic;\n"
    + "public class NullableHolder\n"
    + "{\n"
    + "    public IEnumerable<string> NotNull { get; set; } = null!;\n"
    + "    public IEnumerable<string?> Nullable { get; set; } = null!;\n"
    + "    public string? Annotated { get; set; }\n"
    + "}\n";
var nullableHintCompilation = TestHelper.CreateCompilation("NullableHints", nullableHintSource);
var nullableHolder = nullableHintCompilation.GetTypeByMetadataName("NullableHolder")!;
var notNullType = nullableHolder.GetMembers("NotNull")[0] is IPropertySymbol notNullProperty
    ? notNullProperty.Type
    : throw new InvalidOperationException("Missing NotNull property.");
var nullableType = nullableHolder.GetMembers("Nullable")[0] is IPropertySymbol nullableProperty
    ? nullableProperty.Type
    : throw new InvalidOperationException("Missing Nullable property.");
var annotatedType = nullableHolder.GetMembers("Annotated")[0] is IPropertySymbol annotatedProperty
    ? annotatedProperty.Type
    : throw new InvalidOperationException("Missing Annotated property.");
if (
    notNullType.GetSafeHintName()
    != "System_Collections_Generic_IEnumerable_Of_System_String_0bb321a2.g.cs"
)
    throw new InvalidOperationException(
        $"Unexpected non-null hint name: {notNullType.GetSafeHintName()}"
    );
if (
    nullableType.GetSafeHintName()
    != "System_Collections_Generic_IEnumerable_Of_System_String_Nullable_a40f8b5b.g.cs"
)
    throw new InvalidOperationException(
        $"Unexpected nullable hint name: {nullableType.GetSafeHintName()}"
    );
if (annotatedType.GetSafeHintName() != "System_String_Nullable_5d9371d3.g.cs")
    throw new InvalidOperationException(
        $"Unexpected nullable string hint name: {annotatedType.GetSafeHintName()}"
    );
if (notNullType.GetSafeHintName() == nullableType.GetSafeHintName())
    throw new InvalidOperationException(
        "Nullable annotations did not produce distinct hint names."
    );
if (
    notNullType.GetUnderlineFullName() != "System_Collections_Generic_IEnumerable_Of_System_String"
    || nullableType.GetUnderlineFullName()
        != "System_Collections_Generic_IEnumerable_Of_System_String_Nullable"
)
    throw new InvalidOperationException("Unexpected nullable underline full name.");
var constructedNotNull = nullableHintCompilation
    .GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1")!
    .Construct(nullableHintCompilation.GetSpecialType(SpecialType.System_String));
if (constructedNotNull.GetSafeHintName() != notNullType.GetSafeHintName())
    throw new InvalidOperationException("Nullable digest depended on symbol source.");
if (
    nullableHintCompilation.GetSpecialType(SpecialType.System_String).GetSafeHintName()
    != "System_String_2c3a55ae.g.cs"
)
    throw new InvalidOperationException(
        "Non-null string digest did not keep the 0.2.x baseline value."
    );

// ForAttributeWithMetadataName normal generator under Roslyn 4.8
var forAttributeSources = new[]
{
    "[ProbeMarker] class Input {} public sealed class ProbeMarkerAttribute : System.Attribute {}",
};
var forAttributeTracked = TestHelper.VerifyIncrementalCaching<ForAttributeTrackingGenerator>(
    forAttributeSources
);
if (
    forAttributeTracked.GeneratedTrees.Length != 1
    || forAttributeTracked.GeneratedTrees[0].ToString().Contains("// Input") is false
)
    throw new InvalidOperationException(
        "Tracked ForAttributeWithMetadataName generator did not produce the expected source."
    );
var forAttributeDirect = TestHelper.VerifyIncrementalCaching<ForAttributeDirectGenerator>(
    forAttributeSources
);
if (
    forAttributeDirect.GeneratedTrees.Length != 1
    || forAttributeDirect.GeneratedTrees[0].ToString().Contains("// Input") is false
)
    throw new InvalidOperationException(
        "Direct ForAttributeWithMetadataName generator did not produce the expected source."
    );

var failure = new InvalidOperationException("Expected generator failure.");
var result = TestHelper.RunGenerator(new ProbeGenerator(failure), sources);
try
{
    result.ThrowIfErrors();
}
catch (GenerateInfoException ex) when (ReferenceEquals(ex.InnerException, failure))
{
    Console.WriteLine(
        "Roslyn 4.8 runtime verification passed (caching, object graph, async, in-host, ref readonly, nullable hints, for-attribute)."
    );
    return;
}
throw new InvalidOperationException("Generator failure was ignored.");

internal sealed class ProbeGenerator : IIncrementalGenerator
{
    private readonly Exception? _failure;

    public ProbeGenerator(Exception? failure = null) => _failure = failure;

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterSourceOutput(context.CompilationProvider, (output, _) =>
        {
            if (_failure is not null)
                throw _failure;
            output.AddSource("Generated.g.cs", "class Generated {}");
        });
    }
}

internal sealed class CleanTrackingGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var names = context
            .SyntaxProvider.CreateSyntaxProvider(
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, _) => ((ClassDeclarationSyntax)ctx.Node).Identifier.Text
            )
            .Where(static name => name == "Input")
            .WithTrackingName("CleanStep");
        context.RegisterSourceOutput(names, static (spc, name) =>
            spc.AddSource(name + ".g.cs", "// " + name)
        );
    }
}

internal sealed class LeakingTrackingGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var models = context
            .SyntaxProvider.CreateSyntaxProvider(
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, _) =>
                    new LeakModel(
                        ((ClassDeclarationSyntax)ctx.Node).Identifier.Text,
                        ctx.Node.GetLocation()
                    )
            )
            .Where(static model => model.Key == "Input")
            .WithTrackingName("LeakingStep");
        context.RegisterSourceOutput(models, static (spc, model) =>
            spc.AddSource(model.Key + ".g.cs", "// " + model.Key)
        );
    }

    private sealed class LeakModel : IEquatable<LeakModel>
    {
        public LeakModel(string key, Location leakedLocation)
        {
            Key = key;
            LeakedLocation = leakedLocation;
        }

        public string Key { get; }

        public Location LeakedLocation { get; }

        public bool Equals(LeakModel? other) => other is not null && Key == other.Key;

        public override bool Equals(object? obj) => obj is LeakModel other && Equals(other);

        public override int GetHashCode() => HashCodeHelper.Combine(Key);
    }
}

internal sealed class ForAttributeTrackingGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var names = context
            .SyntaxProvider.ForAttributeWithMetadataName(
                "ProbeMarkerAttribute",
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, _) => ctx.TargetSymbol.Name
            )
            .WithTrackingName("ForAttributeStep");
        context.RegisterSourceOutput(names, static (spc, name) =>
            spc.AddSource(name + ".ForAttribute.g.cs", "// " + name)
        );
    }
}

internal sealed class ForAttributeDirectGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var names = context.SyntaxProvider.ForAttributeWithMetadataName(
            "ProbeMarkerAttribute",
            predicate: static (node, _) => node is ClassDeclarationSyntax,
            transform: static (ctx, _) => ctx.TargetSymbol.Name
        );
        context.RegisterSourceOutput(names, static (spc, name) =>
            spc.AddSource(name + ".ForAttribute.g.cs", "// " + name)
        );
    }
}
