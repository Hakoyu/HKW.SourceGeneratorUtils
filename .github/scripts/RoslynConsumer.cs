using System;
using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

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
    || TestHelper.FieldCompilation<int?>(field, null) is not null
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
if (TestHelper.FieldCompilation<object>(legacy, context) is not "seed")
    throw new InvalidOperationException("The legacy context argument was assigned to the field.");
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

var sources = new[] { "class Input {}" };
var success = TestHelper.RunGeneratorFromCompilation(
    new ProbeGenerator(),
    TestHelper.CreateCompilation("Probe", sources)
);
success.ThrowIfErrors();
if (success.OutputCompilation.GetTypeByMetadataName("Generated") is null)
    throw new InvalidOperationException("Missing generated type.");

var failure = new InvalidOperationException("Expected generator failure.");
var result = TestHelper.RunGenerator(new ProbeGenerator(failure), sources);
try
{
    result.ThrowIfErrors();
}
catch (GenerateInfoException ex) when (ReferenceEquals(ex.InnerException, failure))
{
    Console.WriteLine("Roslyn 4.8 generation and exception propagation passed.");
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
