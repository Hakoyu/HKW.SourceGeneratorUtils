using System.Collections.Immutable;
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
    public void VerifyIncrementalCaching_ShouldCheckObjectGraphByDefaultAndForEmptyTrackedSteps()
    {
        // 默认 (trackedStepNames=null) 也检查自定义跟踪步骤泄漏
        var defaultEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching(
                new LocationLeakingGenerator(),
                ["class A {}"],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(defaultEx.Message, "Location");
        StringAssert.Contains(defaultEx.Message, "LeakingStep");
        StringAssert.Contains(defaultEx.Message, "LeakedLocation");

        // 空集合与 null 同等处理, 同样执行对象图检查
        var emptyEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching(
                new LocationLeakingGenerator(),
                ["class A {}"],
                trackedStepNames: [],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(emptyEx.Message, "Location");

        // checkObjectGraphForRoslynTypes=false 仍可关闭对象图检查
        TestHelper.VerifyIncrementalCaching(
            new LocationLeakingGenerator(),
            ["class A {}"],
            checkObjectGraphForRoslynTypes: false,
            verifySameTreeEdit: false
        );

        // 正常生成器默认通过 (Roslyn 内置跟踪步骤不误报)
        var attrReference = MetadataReference.CreateFromFile(
            typeof(SourceGeneratorTestAttribute).Assembly.Location
        );
        var result = TestHelper.VerifyIncrementalCaching<Generator>(
            [GeneratorInput],
            additionalReferences: [attrReference],
            verifySameTreeEdit: false
        );
        Assert.AreEqual(1, result.GeneratedTrees.Length);

        // 指定正常步骤时仍检查未在 trackedStepNames 中的默认跟踪步骤
        var otherEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching(
                new GoodAndLeakingStepsGenerator(),
                ["class A {}"],
                trackedStepNames: ["GoodStep"],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(otherEx.Message, "Location");
        StringAssert.Contains(otherEx.Message, "LeakingStep");
    }

    [TestMethod]
    public void VerifyIncrementalCaching_ShouldDetectAdditionalRoslynTypesAndOutputInputLeaks()
    {
        // 跟踪模型持有 AdditionalText 子类
        var additionalTextEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching(
                new AdditionalTextHoldingGenerator(),
                ["class A {}"],
                trackedStepNames: ["Model"],
                additionalTexts: [new InMemoryAdditionalText("a.txt", "x")],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(additionalTextEx.Message, "'Model'");
        StringAssert.Contains(additionalTextEx.Message, "AdditionalText");

        // ParseOptions (以及 CompilationOptions/MetadataReference 等) 属于新增禁止类型
        var parseOptionsEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching(
                new ParseOptionsHoldingGenerator(),
                ["class A {}"],
                trackedStepNames: ["Model"],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(parseOptionsEx.Message, "ParseOptions");
        StringAssert.Contains(parseOptionsEx.Message, "'Model'");

        // 输出步骤输入模型泄漏 Location, 且只跟踪了其他命名步骤 (GoodStep)
        var outputInputEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching(
                new UnnamedOutputLeakGenerator(),
                ["class A {}"],
                trackedStepNames: ["GoodStep"],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(outputInputEx.Message, "Location");
        StringAssert.Contains(outputInputEx.Message, "LeakedLocation");

        // 正常输出步骤通过对象图检查
        TestHelper.VerifyIncrementalCaching(
            new CleanOutputGenerator(),
            ["class A {}"],
            trackedStepNames: ["Model"],
            verifySameTreeEdit: false
        );

        // 零输出/空步骤必须抛 GenerateInfoException 并带步骤名
        var zeroEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.AssertStepsCached("Empty", ImmutableArray<IncrementalGeneratorRunStep>.Empty)
        );
        StringAssert.Contains(zeroEx.Message, "'Empty'");
        StringAssert.Contains(zeroEx.Message, "zero-output");
    }

    [TestMethod]
    public void VerifyIncrementalCaching_ShouldReportDefaultImmutableArrayWithStepNameAndPath()
    {
        var ex = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching(
                new DefaultImmutableArrayGenerator(),
                ["class A {}"],
                trackedStepNames: ["Model"],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(ex.Message, "'Model'");
        StringAssert.Contains(ex.Message, "ImmutableArray");
        StringAssert.Contains(ex.Message, "Items");

        // 正常 ImmutableArray 模型通过
        TestHelper.VerifyIncrementalCaching(
            new NormalImmutableArrayGenerator(),
            ["class A {}"],
            trackedStepNames: ["Model"],
            verifySameTreeEdit: false
        );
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

    [TestMethod]
    public void VerifyIncrementalCaching_ShouldSkipBuiltInProviderOutputsButStillCheckUserNodes()
    {
        // 直接输出 Roslyn 内置提供者: 合法管线默认通过
        var optionsResult = TestHelper.VerifyIncrementalCaching(
            new OptionsOutputGenerator(),
            ["class A {}"],
            optionsProvider: new InMemoryOptionsProvider(new Dictionary<string, string>()),
            verifySameTreeEdit: false
        );
        Assert.AreEqual(1, optionsResult.GeneratedTrees.Length);
        StringAssert.Contains(optionsResult.GeneratedTrees.Single().ToString(), "// options");

        var textsResult = TestHelper.VerifyIncrementalCaching(
            new AdditionalTextsOutputGenerator(),
            ["class A {}"],
            additionalTexts: [new InMemoryAdditionalText("a.txt", "x")],
            verifySameTreeEdit: false
        );
        Assert.AreEqual(1, textsResult.GeneratedTrees.Length);
        StringAssert.Contains(textsResult.GeneratedTrees.Single().ToString(), "a.txt");

        var combineResult = TestHelper.VerifyIncrementalCaching(
            new CombineProviderOutputGenerator(),
            ["class A {}"],
            additionalTexts: [new InMemoryAdditionalText("a.txt", "x")],
            optionsProvider: new InMemoryOptionsProvider(new Dictionary<string, string>()),
            verifySameTreeEdit: false
        );
        Assert.AreEqual(1, combineResult.GeneratedTrees.Length);
        StringAssert.Contains(combineResult.GeneratedTrees.Single().ToString(), "a.txt");

        var parseOptionsResult = TestHelper.VerifyIncrementalCaching(
            new ParseOptionsOutputGenerator(),
            ["class A {}"],
            verifySameTreeEdit: false
        );
        Assert.AreEqual(1, parseOptionsResult.GeneratedTrees.Length);

        // 未命名的用户节点泄漏仍必须抛出 (不能按空名称跳过)
        var unnamedLeak = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching(
                new UnnamedUserTransformLeakGenerator(),
                ["class A {}"],
                additionalTexts: [new InMemoryAdditionalText("a.txt", "x")],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(unnamedLeak.Message, "AdditionalText");

        // 仅由内置提供者派生的无名 Collect 节点同样跳过
        TestHelper.VerifyIncrementalCaching(
            new AdditionalTextsCollectOutputGenerator(),
            ["class A {}"],
            additionalTexts: [new InMemoryAdditionalText("a.txt", "x")],
            verifySameTreeEdit: false
        );
        TestHelper.VerifyIncrementalCaching(
            new MetadataReferencesCollectOutputGenerator(),
            ["class A {}"],
            verifySameTreeEdit: false
        );

        // 未命名节点从内置提供者派生用户模型且泄漏时仍必须抛出
        var compilationLeak = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching(
                new UnnamedCompilationTransformLeakGenerator(),
                ["class A {}"],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(compilationLeak.Message, "Compilation");

        // checkObjectGraphForRoslynTypes=false 仍可关闭对象图检查
        TestHelper.VerifyIncrementalCaching(
            new UnnamedUserTransformLeakGenerator(),
            ["class A {}"],
            additionalTexts: [new InMemoryAdditionalText("a.txt", "x")],
            checkObjectGraphForRoslynTypes: false,
            verifySameTreeEdit: false
        );
    }

    [TestMethod]
    public void VerifyIncrementalCaching_ShouldCheckUserStepsWithBuiltInLikeTrackingNames()
    {
        foreach (var trackingName in new[] { "Leak_ForAttribute", "Compilation" })
        {
            // 默认调用也必须检查与内置名称相似的泄漏自定义步骤
            var defaultEx = Assert.Throws<GenerateInfoException>(() =>
                TestHelper.VerifyIncrementalCaching(
                    new NameFilterLeakGenerator(trackingName),
                    ["class A {}"],
                    verifySameTreeEdit: false
                )
            );
            StringAssert.Contains(defaultEx.Message, "Location");
            StringAssert.Contains(defaultEx.Message, trackingName);

            // 显式指定的 trackedStepNames 必须检查
            var explicitEx = Assert.Throws<GenerateInfoException>(() =>
                TestHelper.VerifyIncrementalCaching(
                    new NameFilterLeakGenerator(trackingName),
                    ["class A {}"],
                    trackedStepNames: [trackingName],
                    verifySameTreeEdit: false
                )
            );
            StringAssert.Contains(explicitEx.Message, "Location");
        }

        // 普通自定义名称的泄漏同样抛出
        var customEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.VerifyIncrementalCaching(
                new NameFilterLeakGenerator("CustomStep"),
                ["class A {}"],
                verifySameTreeEdit: false
            )
        );
        StringAssert.Contains(customEx.Message, "Location");
        StringAssert.Contains(customEx.Message, "CustomStep");
    }

    [TestMethod]
    public void VerifyIncrementalCaching_ShouldSupportNormalForAttributePipeline()
    {
        const string source = "[System.Obsolete] class A {}";

        // 带用户跟踪步骤的 ForAttributeWithMetadataName 正常生成器
        var trackedResult = TestHelper.VerifyIncrementalCaching(
            new ForAttributeTrackingGenerator(),
            [source],
            verifySameTreeEdit: false
        );
        Assert.AreEqual(1, trackedResult.GeneratedTrees.Length);
        StringAssert.Contains(trackedResult.GeneratedTrees.Single().ToString(), "A");

        // 输出直接注册到未跟踪的 ForAttributeWithMetadataName 管线
        var directResult = TestHelper.VerifyIncrementalCaching(
            new ForAttributeDirectGenerator(),
            [source],
            verifySameTreeEdit: false
        );
        Assert.AreEqual(1, directResult.GeneratedTrees.Length);
        StringAssert.Contains(directResult.GeneratedTrees.Single().ToString(), "A");
    }

    [TestMethod]
    public void VerifyIncrementalCaching_ShouldPassForZeroOutputGeneratorAndOnlyGuardRecordedSteps()
    {
        // 公开路径: 完全未记录输出步骤的零输出生成器默认通过, 不抛异常
        var result = TestHelper.VerifyIncrementalCaching(
            new ZeroOutputGenerator(),
            ["class A {}"],
            verifySameTreeEdit: false
        );
        var generatorResult = result.Results.Single();
        Assert.IsTrue(result.GeneratedTrees.IsEmpty);
        Assert.IsTrue(generatorResult.GeneratedSources.IsEmpty);
        Assert.IsTrue(generatorResult.TrackedOutputSteps.IsEmpty);

        // 内部守卫仍对已记录但零输出的步骤抛出带步骤名的异常
        var emptyEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.AssertStepsCached("Empty", ImmutableArray<IncrementalGeneratorRunStep>.Empty)
        );
        StringAssert.Contains(emptyEx.Message, "'Empty'");
        StringAssert.Contains(emptyEx.Message, "zero-output");
    }

    private sealed class OptionsOutputGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterSourceOutput(context.AnalyzerConfigOptionsProvider, static (spc, _) =>
                spc.AddSource("Options.g.cs", "// options")
            );
        }
    }

    private sealed class AdditionalTextsOutputGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterSourceOutput(context.AdditionalTextsProvider, static (spc, text) =>
                spc.AddSource("Texts.g.cs", "// " + text.Path)
            );
        }
    }

    private sealed class CombineProviderOutputGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterSourceOutput(
                context.AdditionalTextsProvider.Combine(context.AnalyzerConfigOptionsProvider),
                static (spc, pair) => spc.AddSource("Combine.g.cs", "// " + pair.Left.Path)
            );
        }
    }

    private sealed class ParseOptionsOutputGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterSourceOutput(context.ParseOptionsProvider, static (spc, _) =>
                spc.AddSource("Parse.g.cs", "// parse")
            );
        }
    }

    private sealed class AdditionalTextsCollectOutputGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterSourceOutput(
                context.AdditionalTextsProvider.Collect(),
                static (spc, texts) =>
                    spc.AddSource(
                        "Texts.g.cs",
                        "// " + (texts.Length > 0 ? texts[0].Path : string.Empty)
                    )
            );
        }
    }

    private sealed class MetadataReferencesCollectOutputGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterSourceOutput(
                context.MetadataReferencesProvider.Collect(),
                static (spc, _) => spc.AddSource("Refs.g.cs", "// refs")
            );
        }
    }

    private sealed class UnnamedCompilationTransformLeakGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var model = context.CompilationProvider.Select(
                static (compilation, _) => new CompilationLeakModel(compilation)
            );
            context.RegisterSourceOutput(model, static (spc, _) => spc.AddSource("A.g.cs", "// a"));
        }
    }

    private sealed class CompilationLeakModel : IEquatable<CompilationLeakModel>
    {
        public CompilationLeakModel(Compilation compilation)
        {
            Compilation = compilation;
        }

        public Compilation Compilation { get; }

        public bool Equals(CompilationLeakModel? other) => other is not null;

        public override bool Equals(object? obj) => obj is CompilationLeakModel;

        public override int GetHashCode() => 0;
    }

    private sealed class UnnamedUserTransformLeakGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            // 未命名的用户节点持有 AdditionalText, 不能因名称为空被当作内置提供者跳过
            var model = context.AdditionalTextsProvider.Select(
                static (text, _) => new AdditionalTextModel(text)
            );
            context.RegisterSourceOutput(model, static (spc, m) =>
                spc.AddSource("A.g.cs", "// " + m.Key)
            );
        }
    }

    private sealed class NameFilterLeakGenerator : IIncrementalGenerator
    {
        private readonly string _trackingName;

        public NameFilterLeakGenerator(string trackingName)
        {
            _trackingName = trackingName;
        }

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var leaked = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (ctx, _) =>
                        new LocationLeakModel(
                            ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)ctx.Node)
                                .Identifier
                                .Text,
                            ctx.Node.GetLocation()
                        )
                )
                .Where(static m => m.Key == "A")
                .WithTrackingName(_trackingName);
            var clean = leaked
                .Select(static (m, _) => m.Key)
                .Where(static k => k == "A")
                .WithTrackingName("Clean");
            context.RegisterSourceOutput(clean, static (spc, k) =>
                spc.AddSource("A.g.cs", "// " + k)
            );
        }
    }

    private sealed class ForAttributeTrackingGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var names = context
                .SyntaxProvider.ForAttributeWithMetadataName(
                    "System.ObsoleteAttribute",
                    static (node, _) =>
                        node is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    static (ctx, _) =>
                        (
                            (Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)
                                ctx.TargetNode
                        )
                            .Identifier
                            .Text
                )
                .WithTrackingName("AttrStep");
            context.RegisterSourceOutput(names, static (spc, name) =>
                spc.AddSource("Attr.g.cs", "// " + name)
            );
        }
    }

    private sealed class ForAttributeDirectGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var names = context.SyntaxProvider.ForAttributeWithMetadataName(
                "System.ObsoleteAttribute",
                static (node, _) =>
                    node is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                static (ctx, _) =>
                    ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)ctx.TargetNode)
                        .Identifier
                        .Text
            );
            context.RegisterSourceOutput(names, static (spc, name) =>
                spc.AddSource("Attr.g.cs", "// " + name)
            );
        }
    }

    private sealed class ZeroOutputGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var items = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (_, _) => "NoSuch"
                )
                .Where(static s => s == "Missing")
                .WithTrackingName("ZeroStep");
            context.RegisterSourceOutput(items, static (spc, s) =>
                spc.AddSource("Zero.g.cs", "// " + s)
            );
        }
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

    private sealed class LocationLeakModel : IEquatable<LocationLeakModel>
    {
        public LocationLeakModel(string key, Location location)
        {
            Key = key;
            LeakedLocation = location;
        }

        public string Key { get; }

        public Location LeakedLocation { get; }

        public bool Equals(LocationLeakModel? other) => other is not null && Key == other.Key;

        public override bool Equals(object? obj) => obj is LocationLeakModel other && Equals(other);

        public override int GetHashCode() => HashCodeHelper.Combine(Key);
    }

    private sealed class LocationLeakingGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var models = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (ctx, _) =>
                        new LocationLeakModel(
                            ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)ctx.Node)
                                .Identifier
                                .Text,
                            ctx.Node.GetLocation()
                        )
                )
                .Where(static m => m.Key == "A")
                .WithTrackingName("LeakingStep");
            context.RegisterSourceOutput(models, static (spc, m) =>
                spc.AddSource(m.Key + ".g.cs", "// " + m.Key)
            );
        }
    }

    private sealed class GoodAndLeakingStepsGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var good = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (ctx, _) =>
                        ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)ctx.Node)
                            .Identifier
                            .Text
                )
                .Where(static name => name == "A")
                .WithTrackingName("GoodStep");
            context.RegisterSourceOutput(good, static (spc, name) =>
                spc.AddSource("Good.g.cs", "// " + name)
            );

            var leaking = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (ctx, _) =>
                        new LocationLeakModel(
                            ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)ctx.Node)
                                .Identifier
                                .Text,
                            ctx.Node.GetLocation()
                        )
                )
                .Where(static m => m.Key == "A")
                .WithTrackingName("LeakingStep");
            context.RegisterSourceOutput(leaking, static (spc, m) =>
                spc.AddSource(m.Key + ".g.cs", "// " + m.Key)
            );
        }
    }

    private sealed class UnnamedOutputLeakGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            // GoodStep 被显式跟踪, 泄漏模型所在步骤未跟踪, 只能通过输出步骤输入模型检查发现
            var good = context
                .CompilationProvider.Select(static (_, _) => 1)
                .WithTrackingName("GoodStep");
            context.RegisterSourceOutput(good, static (spc, _) =>
                spc.AddSource("Good.g.cs", "// good")
            );

            var leaking = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (ctx, _) =>
                        new LocationLeakModel(
                            ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)ctx.Node)
                                .Identifier
                                .Text,
                            ctx.Node.GetLocation()
                        )
                )
                .Where(static m => m.Key == "A");
            context.RegisterSourceOutput(leaking, static (spc, m) =>
                spc.AddSource(m.Key + ".g.cs", "// " + m.Key)
            );
        }
    }

    private sealed class CleanModel : IEquatable<CleanModel>
    {
        public CleanModel(string key)
        {
            Key = key;
        }

        public string Key { get; }

        public bool Equals(CleanModel? other) => other is not null && Key == other.Key;

        public override bool Equals(object? obj) => obj is CleanModel other && Equals(other);

        public override int GetHashCode() => HashCodeHelper.Combine(Key);
    }

    private sealed class CleanOutputGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var models = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (ctx, _) =>
                        new CleanModel(
                            ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)ctx.Node)
                                .Identifier
                                .Text
                        )
                )
                .Where(static m => m.Key == "A")
                .WithTrackingName("Model");
            context.RegisterSourceOutput(models, static (spc, m) =>
                spc.AddSource(m.Key + ".g.cs", "// " + m.Key)
            );
        }
    }

    private sealed class AdditionalTextModel : IEquatable<AdditionalTextModel>
    {
        public AdditionalTextModel(AdditionalText text)
        {
            Key = text.Path;
            Text = text;
        }

        public string Key { get; }

        public AdditionalText Text { get; }

        public bool Equals(AdditionalTextModel? other) => other is not null && Key == other.Key;

        public override bool Equals(object? obj) =>
            obj is AdditionalTextModel other && Equals(other);

        public override int GetHashCode() => HashCodeHelper.Combine(Key);
    }

    private sealed class AdditionalTextHoldingGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var model = context
                .AdditionalTextsProvider.Select(static (text, _) => new AdditionalTextModel(text))
                .WithTrackingName("Model");
            context.RegisterSourceOutput(model, static (spc, m) =>
                spc.AddSource("A.g.cs", "// " + m.Key)
            );
        }
    }

    private sealed class ParseOptionsModel : IEquatable<ParseOptionsModel>
    {
        public ParseOptionsModel(ParseOptions options)
        {
            Options = options;
        }

        public ParseOptions Options { get; }

        public bool Equals(ParseOptionsModel? other) => other is not null;

        public override bool Equals(object? obj) => obj is ParseOptionsModel;

        public override int GetHashCode() => 0;
    }

    private sealed class ParseOptionsHoldingGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var model = context
                .ParseOptionsProvider.Select(static (options, _) => new ParseOptionsModel(options))
                .WithTrackingName("Model");
            context.RegisterSourceOutput(model, static (spc, _) => spc.AddSource("A.g.cs", "// x"));
        }
    }

    private readonly struct DefaultImmutableArrayModel : IEquatable<DefaultImmutableArrayModel>
    {
        public DefaultImmutableArrayModel(string key)
        {
            Key = key;
            Items = default;
        }

        public string Key { get; }

        public readonly ImmutableArray<int> Items;

        public bool Equals(DefaultImmutableArrayModel other) => Key == other.Key;

        public override bool Equals(object? obj) =>
            obj is DefaultImmutableArrayModel other && Equals(other);

        public override int GetHashCode() => HashCodeHelper.Combine(Key);
    }

    private readonly struct NormalImmutableArrayModel : IEquatable<NormalImmutableArrayModel>
    {
        public NormalImmutableArrayModel(string key)
        {
            Key = key;
            Items = ImmutableArray.Create(1, 2);
        }

        public string Key { get; }

        public readonly ImmutableArray<int> Items;

        public bool Equals(NormalImmutableArrayModel other) => Key == other.Key;

        public override bool Equals(object? obj) =>
            obj is NormalImmutableArrayModel other && Equals(other);

        public override int GetHashCode() => HashCodeHelper.Combine(Key);
    }

    private sealed class DefaultImmutableArrayGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var models = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (ctx, _) =>
                        new DefaultImmutableArrayModel(
                            ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)ctx.Node)
                                .Identifier
                                .Text
                        )
                )
                .Where(static m => m.Key == "A")
                .WithTrackingName("Model");
            context.RegisterSourceOutput(models, static (spc, m) =>
                spc.AddSource(m.Key + ".g.cs", "// " + m.Key)
            );
        }
    }

    private sealed class NormalImmutableArrayGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var models = context
                .SyntaxProvider.CreateSyntaxProvider(
                    predicate: static (n, _) =>
                        n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                    transform: static (ctx, _) =>
                        new NormalImmutableArrayModel(
                            ((Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)ctx.Node)
                                .Identifier
                                .Text
                        )
                )
                .Where(static m => m.Key == "A")
                .WithTrackingName("Model");
            context.RegisterSourceOutput(models, static (spc, m) =>
                spc.AddSource(m.Key + ".g.cs", "// " + m.Key)
            );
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
