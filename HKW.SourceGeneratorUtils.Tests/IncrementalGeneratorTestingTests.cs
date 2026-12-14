using HKW.SourceGenerator;
using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace HKW.SourceGeneratorUtilsTest;

[TestClass]
public sealed class IncrementalGeneratorTestingTests
{
    private const string GeneratorInput = """
        using HKW.SourceGenerator;

        namespace SampleApp;

        [SourceGeneratorTest("hello", Ints = new[] { 10, 20, 30 })]
        public partial class DemoTarget
        {
        }
        """;

    [TestMethod]
    public void AttributeArrays_ShouldDistinguishInvalidArgumentsFromInvalidElements()
    {
        var compilation = TestHelper.CreateCompilation(
            "Arrays",
            """
            using HKW.SourceGenerator;
            [SourceGeneratorTest(Ints = Missing)] class Invalid {}
            [SourceGeneratorTest(Ints = new int[] { 10, Missing, 30 })] class Partial {}
            [SourceGeneratorTest(Ints = null)] class NullArray {}
            [SourceGeneratorTest(Ints = new int[] {})] class Empty {}
            """,
            [
                MetadataReference.CreateFromFile(
                    typeof(SourceGeneratorTestAttribute).Assembly.Location
                ),
            ]
        );
        AttributeData Read(string name) =>
            compilation.GetTypeByMetadataName(name)!.GetAttributes().Single();
        var invalid = Read("Invalid");
        Assert.AreEqual(TypedConstantKind.Error, invalid.NamedArguments.Single().Value.Kind);
        Assert.IsFalse(new AttributeParamDictionary(invalid).ContainsKey("Ints"));

        var partial = Read("Partial");
        var array = partial.NamedArguments.Single().Value;
        Assert.AreEqual(TypedConstantKind.Array, array.Kind);
        Assert.AreEqual(TypedConstantKind.Error, array.Values[1].Kind);
        // 跳过错误元素后, 后续元素的索引会前移
        CollectionAssert.AreEqual(
            new[] { 10, 30 },
            new AttributeParamDictionary(partial).GetParams<int>("Ints")
        );
        var nullArray = new AttributeParamDictionary(Read("NullArray"));
        Assert.IsTrue(nullArray["Ints"].IsNullArray);
        Assert.IsNull(nullArray.GetParams<int>("Ints"));
        var empty = new AttributeParamDictionary(Read("Empty"));
        Assert.IsFalse(empty["Ints"].IsNullArray);
        Assert.AreEqual(0, empty.GetParams<int>("Ints")!.Length);
    }

    [TestMethod]
    public void RunGenerator_ShouldAcceptPositionalNullForSourceValidation()
    {
        Assert.Throws<ArgumentNullException>(() => TestHelper.RunGenerator<Generator>(null!));
        Assert.Throws<ArgumentNullException>(() => TestHelper.RunGenerator(new Generator(), null!));
    }

    [TestMethod]
    public void RunGenerator_ShouldPreserveTreesAndAssemblyIdentity()
    {
        var options = new CSharpParseOptions(
            LanguageVersion.CSharp11,
            preprocessorSymbols: ["FLAG"]
        );
        var first = CSharpSyntaxTree.ParseText("#if FLAG\nclass A {}\n#endif", options, "A.cs");
        var second = CSharpSyntaxTree.ParseText(
            "class B : A {}",
            options.WithPreprocessorSymbols("OTHER"),
            "B.cs"
        );
        var compilation = TestHelper.CreateCompilation(
            [first, second],
            "Fixed",
            fixedAssemblyName: true
        );
        var result = TestHelper.RunGeneratorFromCompilation<ConfigReadingGenerator>(compilation);
        result.ThrowIfErrors();
        Assert.AreSame(first, result.OutputCompilation.SyntaxTrees.First());
        Assert.AreSame(second, result.OutputCompilation.SyntaxTrees.ElementAt(1));
        Assert.AreEqual(options, result.GeneratedTrees.Single().Options);
        Assert.AreEqual("Fixed", result.OutputCompilation.AssemblyName);
        Assert.AreEqual(
            compilation.AssemblyName,
            TestHelper.CreateCompilation("Fixed", "", fixedAssemblyName: true).AssemblyName
        );
        Assert.AreNotEqual(
            TestHelper.CreateCompilation("Fixed", "").AssemblyName,
            TestHelper.CreateCompilation("Fixed", []).AssemblyName
        );
    }

    [TestMethod]
    public void CreateCompilation_ShouldReplaceReferencesBeforeAppendingExtras()
    {
        var missing = TestHelper.CreateCompilation("Probe", ["class A {}"], references: []);
        Assert.IsFalse(missing.References.Any());
        Assert.IsTrue(
            TestHelper
                .RunGeneratorFromCompilation(new Generator(), missing)
                .OutputCompilation.GetDiagnostics()
                .Any(d => d.Id == "CS0518")
        );
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var extra = MetadataReference.CreateFromFile(typeof(Generator).Assembly.Location);
        var exact = TestHelper.CreateCompilation(
            "Probe",
            "class A {}",
            additionalReferences: [extra],
            references: [core]
        );
        CollectionAssert.AreEqual(new[] { core, extra }, exact.References.ToArray());
        DiagnosticException.ThrowIfErrors(exact.GetDiagnostics());
    }

    [TestMethod]
    public void VerifyIncrementalCaching_ShouldReadInputsOnceAcrossIndependentScenarios()
    {
        static IEnumerable<T> Once<T>(T item)
        {
            var seen = false;
            return Enumerate();
            IEnumerable<T> Enumerate()
            {
                Assert.IsFalse(seen);
                seen = true;
                yield return item;
            }
        }
        var probe = new EnumerationProbe();
        var result = TestHelper.VerifyIncrementalCaching(
            probe,
            Once("class A {}"),
            Once("Model"),
            additionalReferences: Once(
                MetadataReference.CreateFromFile(typeof(Generator).Assembly.Location)
            ),
            additionalTexts: Once(new InMemoryAdditionalText("test.txt", "value")),
            requireCachedOutputs: true
        );
        Assert.AreEqual(2, probe.Initializations);
        Assert.AreEqual(2, probe.Model.Enumerations);
        StringAssert.Contains(result.GeneratedTrees.Single().ToString(), "value");
    }

    private sealed class EnumerationProbe : IIncrementalGenerator
    {
        public int Initializations { get; private set; }
        public CountingModel Model { get; } = new();

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            Initializations++;
            var models = context
                .AdditionalTextsProvider.Select(
                    (text, ct) => (Value: text.GetText(ct)!.ToString(), First: Model, Second: Model)
                )
                .WithTrackingName("Model");
            context.RegisterSourceOutput(models, static (ctx, item) =>
                ctx.AddSource("Output.g.cs", $"// {item.Value}")
            );
        }

        public sealed class CountingModel : System.Collections.IEnumerable
        {
            public int Enumerations { get; private set; }

            public System.Collections.IEnumerator GetEnumerator()
            {
                Enumerations++;
                yield return this;
            }
        }
    }

    private sealed class FailureProbe(int failAt) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterSourceOutput(context.CompilationProvider, (_, compilation) =>
            {
                if (compilation.SyntaxTrees.Count() == failAt)
                    throw new InvalidOperationException("Probe failed");
            });
        }
    }

    [TestMethod]
    public void GeneratorFailures_ShouldPreserveCauseAndRound()
    {
        var result = TestHelper.RunGenerator(new FailureProbe(1), ["class A {}"]);
        var error = Assert.Throws<GenerateInfoException>(result.ThrowIfErrors);
        Assert.AreSame(result.RunResult.Results[0].Exception, error.InnerException);
        StringAssert.Contains(error.Message, nameof(FailureProbe));
        StringAssert.Contains(error.Message, "CS8785");
        foreach (var round in new[] { 1, 2 })
        {
            var failure = Assert.Throws<GenerateInfoException>(() =>
                TestHelper.VerifyIncrementalCaching(new FailureProbe(round), ["class A {}"])
            );
            StringAssert.Contains(failure.Message, $"run {round}");
            Assert.IsInstanceOfType<InvalidOperationException>(failure.InnerException);
        }
    }

    [TestMethod]
    public void VerifyIncrementalCaching_ShouldDistinguishNoTargetsFromMissingStepsAndRecomputedOutputs()
    {
        var empty = TestHelper.VerifyIncrementalCaching<Generator>(
            ["class A {}"],
            requireCachedOutputs: true
        );
        Assert.IsTrue(empty.GeneratedTrees.IsEmpty);
        var recomputed = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching(
                new FailureProbe(99),
                ["class A {}"],
                requireCachedOutputs: true
            )
        );
        StringAssert.Contains(recomputed.Message, "expected Cached,");
        var missing = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching<Generator>(
                ["class A {}"],
                trackedStepNames: ["Missing"]
            )
        );
        StringAssert.Contains(missing.Message, "'Missing' was not recorded");
    }

    [TestMethod]
    public void DiagnosticAssertions_ShouldAgreeOnSeverity()
    {
        DiagnosticException.ThrowIfError(null);
        foreach (var severity in Enum.GetValues<DiagnosticSeverity>())
        {
            var diagnostic = Diagnostic.Create(
                new DiagnosticDescriptor("TEST001", "Probe", "Probe", "Testing", severity, true),
                Location.None
            );
            if (severity == DiagnosticSeverity.Error)
            {
                Assert.Throws<DiagnosticException>(() =>
                    DiagnosticException.ThrowIfError(diagnostic)
                );
                Assert.Throws<DiagnosticException>(() =>
                    DiagnosticException.ThrowIfErrors([diagnostic])
                );
            }
            else
            {
                DiagnosticException.ThrowIfError(diagnostic);
                DiagnosticException.ThrowIfErrors([diagnostic]);
            }
        }
    }

    [TestMethod]
    public void Generator_ShouldUpdateOnlyChangedTargetAndRemoveStaleSource()
    {
        var reference = MetadataReference.CreateFromFile(
            typeof(SourceGeneratorTestAttribute).Assembly.Location
        );
        var other = GeneratorInput.Replace("DemoTarget", "OtherTarget");
        var sources = new[] { other, GeneratorInput };
        TestHelper.VerifyIncrementalCaching(
            new Generator(),
            sources,
            modifyCompilation: c =>
            {
                var tree = c.SyntaxTrees.Last();
                return c.ReplaceSyntaxTree(
                    tree,
                    tree.WithChangedText(
                        Microsoft.CodeAnalysis.Text.SourceText.From(GeneratorInput + "\n// 编辑")
                    )
                );
            },
            trackedStepNames: ["SourceGeneratorTestTargets"],
            additionalReferences: [reference],
            requireCachedOutputs: true
        );
        var result = TestHelper.RunGenerator<Generator>(sources, additionalReferences: [reference]);
        result.ThrowIfErrors();
        var original = result.GetGeneratedSources();
        var changed = original.Single(p => p.Value.Contains("class DemoTarget")).Key;
        var stable = original.Single(p => p.Value.Contains("class OtherTarget"));
        var compilation = result.OutputCompilation.RemoveSyntaxTrees(result.GeneratedTrees);
        GeneratorDriver driver = result.Driver;
        Dictionary<string, string> Edit(string source, IncrementalStepRunReason expected)
        {
            var target = compilation.SyntaxTrees.Last();
            compilation = compilation.ReplaceSyntaxTree(
                target,
                target.WithChangedText(SourceText.From(source))
            );
            driver = driver.RunGenerators(compilation);
            var run = driver.GetRunResult().Results.Single();
            Assert.IsNull(run.Exception);
            var reasons = run.TrackedSteps["SourceGeneratorTestTargets"]
                .SelectMany(step => step.Outputs)
                .Select(output => output.Reason)
                .ToArray();
            CollectionAssert.AreEqual(new[] { IncrementalStepRunReason.Cached, expected }, reasons);
            var generated = run.GeneratedSources.ToDictionary(
                s => s.HintName,
                s => s.SourceText.ToString()
            );
            Assert.AreEqual(stable.Value, generated[stable.Key]);
            return generated;
        }
        var replaced = Edit(GeneratorInput.Replace("20", "21"), IncrementalStepRunReason.Modified);
        Assert.AreEqual(original[changed], replaced[changed]);
        var longer = Edit(
            GeneratorInput.Replace("20", "21, 22"),
            IncrementalStepRunReason.Modified
        );
        StringAssert.Contains(longer[changed], "hello:4");
        var renamed = Edit(
            GeneratorInput.Replace("20", "21, 22").Replace("hello", "world"),
            IncrementalStepRunReason.Modified
        );
        StringAssert.Contains(renamed[changed], "world:4");
        var remaining = Edit(
            "namespace SampleApp; public partial class DemoTarget {}",
            IncrementalStepRunReason.Removed
        );
        Assert.AreEqual(stable.Key, remaining.Single().Key);
    }

    [TestMethod]
    public void RunGenerator_ShouldEmitExpectedCodeWithoutDiagnostics()
    {
        var attrReference = MetadataReference.CreateFromFile(
            typeof(SourceGeneratorTestAttribute).Assembly.Location
        );

        var result = TestHelper.RunGenerator<Generator>(
            [GeneratorInput],
            additionalReferences: [attrReference]
        );

        result.ThrowIfErrors();
        var sources = result.GetGeneratedSources();
        Assert.AreEqual(1, sources.Count);

        var generated = sources["SampleApp_DemoTarget_73365198.g.cs"];
        StringAssert.Contains(generated, "public partial class DemoTarget");
        StringAssert.Contains(generated, "public string GeneratedSummary => \"hello:3\";");
        StringAssert.Contains(generated, "GeneratedCode(\"HKW.SourceGenerator\"");
    }

    [TestMethod]
    public void VerifyIncrementalCaching_ShouldHitCacheOnUnrelatedEdit()
    {
        var attrReference = MetadataReference.CreateFromFile(
            typeof(SourceGeneratorTestAttribute).Assembly.Location
        );

        var secondRun = TestHelper.VerifyIncrementalCaching<Generator>(
            [GeneratorInput],
            trackedStepNames: ["SourceGeneratorTestTargets"],
            additionalReferences: [attrReference]
        );

        Assert.AreEqual(1, secondRun.GeneratedTrees.Length);
    }

    [TestMethod]
    public void VerifyIncrementalCaching_ShouldFailOnBannedRoslynObjectAndUncachedModel()
    {
        // 故意在跟踪模型中持有 ISymbol 导致缓存失效与对象图违规
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching<BadSymbolLeakingGenerator>(
                [GeneratorInput],
                trackedStepNames: ["LeakingStep"]
            )
        );

        // 即使缓存命中(假相等), 基类私有字段或自定义 IEnumerable 字段持有 Location 也必须被对象图扫描捕获并输出路径
        var baseEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching<DerivedPrivateFieldLeakingGenerator>(
                [GeneratorInput],
                trackedStepNames: ["DerivedLeakingStep"],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(baseEx.Message, "Location");
        StringAssert.Contains(baseEx.Message, "_leakedLocation");

        var enumEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching<EnumerableFieldLeakingGenerator>(
                [GeneratorInput],
                trackedStepNames: ["EnumerableLeakingStep"],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(enumEx.Message, "SyntaxReference");
        StringAssert.Contains(enumEx.Message, "_leakedRef");
    }

    [TestMethod]
    public void RunGenerator_ShouldSupportAdditionalTextsAndAnalyzerConfigOptions()
    {
        var additional = new InMemoryAdditionalText("config.txt", "hello-additional");
        var options = new InMemoryOptionsProvider(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.MyCustomFlag"] = "enabled",
            }
        );

        var result = TestHelper.RunGenerator<ConfigReadingGenerator>(
            ["namespace App; public class Dummy { }"],
            additionalTexts: [additional],
            optionsProvider: options
        );
        result.ThrowIfErrors();

        var generated = result.GetGeneratedSources()["ConfigInfo.g.cs"];
        StringAssert.Contains(generated, "hello-additional|enabled");
    }

    [TestMethod]
    public void DiagnosticException_AndGenerateInfoCheckFailure_ShouldReportExpectedErrors()
    {
        // 多个编译错误应全部汇总到 DiagnosticException.Diagnostics
        var ex = Assert.Throws<DiagnosticException>(() =>
            TestHelper.CompileAndLoad(
                "MultiError",
                "public class Broken { public UnknownTypeA A; public UnknownTypeB B; }"
            )
        );
        Assert.IsGreaterThanOrEqualTo(2, ex.Diagnostics.Length);
        StringAssert.Contains(ex.Message, "Found 2 compilation error(s):");

        // GenerateInfoCheck 检测到签名不匹配时应抛出 GenerateInfoException
        using var scope = TestHelper.CompileAndLoadCollectible(
            "MismatchCheck",
            "public class Sample { public int Value { get; } public void Foo(int x) { } }"
        );
        var sampleType = scope.Assembly.GetType("Sample")!;
        var wrongMethodInfo = new MethodGenerateInfo("string", "Foo")
        {
            Accessibility = Accessibility.Public,
            Params = [new ParameterGenerateInfo("int", "x")],
        };
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(wrongMethodInfo, sampleType.GetMethod("Foo")!)
        );

        var wrongPropInfo = new PropertyGenerateInfo("string", "Value", new(";"))
        {
            Accessibility = Accessibility.Public,
        };
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(wrongPropInfo, sampleType.GetProperty("Value")!)
        );
    }

    private sealed class BadSymbolLeakingGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var leaking = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (ctx, _) =>
                        new BadModel(ctx.SemanticModel.GetDeclaredSymbol(ctx.Node)!)
                )
                .WithTrackingName("LeakingStep");

            context.RegisterSourceOutput(leaking, static (spc, m) =>
                spc.AddSource($"{m.Symbol.Name}.g.cs", $"// {m.Symbol.Name}")
            );
        }

        private sealed class BadModel
        {
            public BadModel(ISymbol symbol)
            {
                Symbol = symbol;
            }

            public ISymbol Symbol { get; }
        }
    }

    private sealed class DerivedPrivateFieldLeakingGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var leaking = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (ctx, _) =>
                        new DerivedModel(
                            ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)ctx.Node)
                                .Identifier
                                .Text,
                            ctx.Node.GetLocation()
                        )
                )
                .Where(static m => m.Key == "DemoTarget")
                .WithTrackingName("DerivedLeakingStep");

            context.RegisterSourceOutput(leaking, static (spc, m) =>
                spc.AddSource($"{m.Key}.g.cs", $"// {m.Key}")
            );
        }

        private abstract class BaseModel : IEquatable<BaseModel>
        {
            private readonly Location _leakedLocation;

            protected BaseModel(string key, Location location)
            {
                Key = key;
                _leakedLocation = location;
            }

            public string Key { get; }

            public bool Equals(BaseModel? other) => other is not null && Key == other.Key;

            public override bool Equals(object? obj) => obj is BaseModel other && Equals(other);

            public override int GetHashCode() =>
                HashCodeHelper.Combine(Key) ^ (_leakedLocation is null ? 0 : 0);
        }

        private sealed class DerivedModel : BaseModel
        {
            public DerivedModel(string key, Location location)
                : base(key, location) { }
        }
    }

    private sealed class EnumerableFieldLeakingGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var leaking = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (ctx, _) =>
                        new CustomEnumerableModel(
                            ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)ctx.Node)
                                .Identifier
                                .Text,
                            ctx.Node.GetReference()
                        )
                )
                .Where(static m => m.Key == "DemoTarget")
                .WithTrackingName("EnumerableLeakingStep");

            context.RegisterSourceOutput(leaking, static (spc, m) =>
                spc.AddSource($"{m.Key}.g.cs", $"// {m.Key}")
            );
        }

        private sealed class CustomEnumerableModel
            : IEnumerable<string>,
                IEquatable<CustomEnumerableModel>
        {
            private readonly SyntaxReference _leakedRef;

            public CustomEnumerableModel(string key, SyntaxReference syntaxRef)
            {
                Key = key;
                _leakedRef = syntaxRef;
            }

            public string Key { get; }

            public IEnumerator<string> GetEnumerator()
            {
                yield return Key;
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
                GetEnumerator();

            public bool Equals(CustomEnumerableModel? other) =>
                other is not null && Key == other.Key;

            public override bool Equals(object? obj) =>
                obj is CustomEnumerableModel other && Equals(other);

            public override int GetHashCode() =>
                HashCodeHelper.Combine(Key) ^ (_leakedRef is null ? 0 : 0);
        }
    }

    private sealed class ConfigReadingGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var textProvider = context
                .AdditionalTextsProvider.Select(static (t, ct) => t.GetText(ct)?.ToString() ?? "")
                .Collect();
            var flagProvider = context.AnalyzerConfigOptionsProvider.Select(
                static (opts, _) =>
                    opts.GlobalOptions.TryGetValue("build_property.MyCustomFlag", out var value)
                        ? value
                        : ""
            );

            context.RegisterSourceOutput(textProvider.Combine(flagProvider), static (spc, pair) =>
            {
                var text = pair.Left.Length > 0 ? pair.Left[0] : "";
                spc.AddSource(
                    "ConfigInfo.g.cs",
                    $"namespace Generated; internal static class Info {{ public const string Value = \"{text}|{pair.Right}\"; }}"
                );
            });
        }
    }

    private sealed class InMemoryAdditionalText : AdditionalText
    {
        private readonly Microsoft.CodeAnalysis.Text.SourceText _text;

        public InMemoryAdditionalText(string path, string content)
        {
            Path = path;
            _text = Microsoft.CodeAnalysis.Text.SourceText.From(content);
        }

        public override string Path { get; }

        public override Microsoft.CodeAnalysis.Text.SourceText? GetText(
            CancellationToken cancellationToken = default
        ) => _text;
    }

    private sealed class InMemoryOptionsProvider
        : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider
    {
        private readonly InMemoryOptions _global;

        public InMemoryOptionsProvider(Dictionary<string, string> globalValues)
        {
            _global = new InMemoryOptions(globalValues);
        }

        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GlobalOptions =>
            _global;

        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(
            SyntaxTree tree
        ) => _global;

        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(
            AdditionalText textFile
        ) => _global;

        private sealed class InMemoryOptions
            : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions
        {
            private readonly Dictionary<string, string> _values;

            public InMemoryOptions(Dictionary<string, string> values)
            {
                _values = values;
            }

            public override bool TryGetValue(string key, out string value) =>
                _values.TryGetValue(key, out value!);
        }
    }
}
