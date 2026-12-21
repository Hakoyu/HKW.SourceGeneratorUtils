using System.CodeDom.Compiler;
using System.IO;
using System.Linq;
using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace HKW.SourceGeneratorUtilsTest;

[TestClass]
public sealed class ReusableGeneratorUtilsTests
{
#pragma warning disable RS2008
    private static readonly DiagnosticDescriptor WarnDescriptor = new(
        "TEST001",
        "Test warning",
        "Problem on '{0}'",
        "Testing",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    private static readonly DiagnosticDescriptor ErrorDescriptor = new(
        "TEST002",
        "Test error",
        "Fatal on '{0}'",
        "Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );
#pragma warning restore RS2008

    [TestMethod]
    public void DiagnosticInfo_ShouldRespectActivePragmaDisableAndIgnoreInactiveBranch()
    {
        const string source = """
            namespace Demo;

            public class Host
            {
            #pragma warning disable TEST001
                public int Suppressed;
            #pragma warning restore TEST001
                public int ActiveAfterRestore;
            #if false
            #pragma warning disable TEST001
            #endif
                public int ActiveAfterInactivePragma;
            }
            """;

        var tree = CSharpSyntaxTree.ParseText(source, path: "Host.cs");
        var compilation = TestHelper.CreateCompilation([tree], "PragmaTest");
        var host = compilation.GetTypeByMetadataName("Demo.Host")!;

        var suppressedField = host.FindMember<IFieldSymbol>("Suppressed")!;
        var activeAfterRestore = host.FindMember<IFieldSymbol>("ActiveAfterRestore")!;
        var activeAfterInactive = host.FindMember<IFieldSymbol>("ActiveAfterInactivePragma")!;

        var dSuppressed = DiagnosticInfo.Create(
            WarnDescriptor,
            suppressedField.GetSafeLocation(),
            "Suppressed"
        );
        var dRestored = DiagnosticInfo.Create(
            WarnDescriptor,
            activeAfterRestore.GetSafeLocation(),
            "ActiveAfterRestore"
        );
        var dInactiveBranch = DiagnosticInfo.Create(
            WarnDescriptor,
            activeAfterInactive.GetSafeLocation(),
            "ActiveAfterInactivePragma"
        );

        Assert.IsTrue(dSuppressed.IsSuppressed);
        Assert.IsNull(dSuppressed.ToDiagnostic());

        Assert.IsFalse(dRestored.IsSuppressed);
        var restoredDiag = dRestored.ToDiagnostic();
        Assert.IsNotNull(restoredDiag);
        Assert.AreEqual("TEST001", restoredDiag.Id);
        Assert.AreEqual("Host.cs", restoredDiag.Location.GetLineSpan().Path);
        StringAssert.Contains(restoredDiag.GetMessage(), "ActiveAfterRestore");

        // #if false 分支内的 #pragma warning disable 为非活动指令, 不得误抑制后续诊断
        Assert.IsFalse(dInactiveBranch.IsSuppressed);
        Assert.IsNotNull(dInactiveBranch.ToDiagnostic());

        // 值相等与 DiagnosticBag
        var dRestoredCopy = DiagnosticInfo.Create(
            WarnDescriptor,
            activeAfterRestore.GetSafeLocation(),
            "ActiveAfterRestore"
        );
        Assert.AreEqual(dRestored, dRestoredCopy);
        Assert.AreEqual(dRestored.GetHashCode(), dRestoredCopy.GetHashCode());

        var bag = new DiagnosticBag();
        Assert.IsTrue(bag.IsEmpty);
        bag.Report(WarnDescriptor, Location.None, "none");
        bag.Add(dRestored);
        Assert.AreEqual(2, bag.Count);
        var array = bag.ToEquatableArray();
        Assert.AreEqual(2, array.Count);
        Assert.IsFalse(array[0].HasLocation);
    }

    [TestMethod]
    public void DiagnosticLocationInfo_ShouldTrackMultipleIdsAndPreserveSuppression()
    {
        const string source = """
            namespace Demo;

            public class Host
            {
            #pragma warning disable TEST001
                public int Target;
            #pragma warning restore TEST001
            }
            """;

        var tree = CSharpSyntaxTree.ParseText(source, path: "Target.cs");
        var compilation = TestHelper.CreateCompilation([tree], "AnchorTest");
        var field = compilation
            .GetTypeByMetadataName("Demo.Host")!
            .FindMember<IFieldSymbol>("Target")!;

        var anchor = DiagnosticLocationInfo.Create(
            field.GetSafeLocation(),
            WarnDescriptor.Id,
            ErrorDescriptor.Id
        );
        var anchorCopy = DiagnosticLocationInfo.Create(
            field.GetSafeLocation(),
            WarnDescriptor.Id,
            ErrorDescriptor.Id
        );

        Assert.AreEqual(anchor, anchorCopy);
        Assert.IsTrue(anchor.IsSuppressed(WarnDescriptor.Id));
        Assert.IsFalse(anchor.IsSuppressed(ErrorDescriptor.Id));
        Assert.IsNull(anchor.CreateDiagnostic(WarnDescriptor, "Target").ToDiagnostic());

        var errorDiag = anchor.CreateDiagnostic(ErrorDescriptor, "Target").ToDiagnostic();
        Assert.IsNotNull(errorDiag);
        Assert.AreEqual(ErrorDescriptor.Id, errorDiag.Id);
        Assert.AreEqual("Target.cs", errorDiag.Location.GetLineSpan().Path);
    }

    [TestMethod]
    public void StringExtensions_EscapeAndSanitize_ShouldHandleKeywordsPathsAndNumbers()
    {
        Assert.AreEqual("@class", "class".EscapeIdentifier());
        Assert.AreEqual("async", "async".EscapeIdentifier());
        Assert.AreEqual("@async", "async".EscapeIdentifier(includeContextualKeywords: true));
        Assert.AreEqual("Name", "Name".EscapeIdentifier());

        Assert.AreEqual("User.@class!.@event", "User.class!.event".EscapeAccessPath());
        Assert.AreEqual("@namespace.async", "namespace.async".EscapeAccessPath());

        Assert.AreEqual("My_App_Core", "My.App-Core".SanitizeIdentifier());
        Assert.AreEqual("_123App", "123App".SanitizeIdentifier());
        Assert.AreEqual("_Fallback", ((string?)null).SanitizeIdentifier("_Fallback"));
    }

    [TestMethod]
    public void GeneratedSourceFileAndSafeHintName_ShouldBeEquatableAndBounded()
    {
        var file1 = new GeneratedSourceFile("Test.g.cs", "class A {}");
        var file2 = new GeneratedSourceFile("Test.g.cs", "class A {}");
        var file3 = new GeneratedSourceFile("Test.g.cs", "class B {}");

        Assert.AreEqual(file1, file2);
        Assert.AreEqual(file1.GetHashCode(), file2.GetHashCode());
        Assert.AreNotEqual(file1, file3);

        var hintA = GeneratorHelper.CreateSafeHintName(
            "Container<T>/VeryLongPrefix_" + new string('X', 150),
            "Container|SourceA",
            "MapExtensions.g.cs",
            maxLength: 80
        );
        var hintB = GeneratorHelper.CreateSafeHintName(
            "Container<T>/VeryLongPrefix_" + new string('X', 150),
            "Container|SourceB",
            "MapExtensions.g.cs",
            maxLength: 80
        );

        Assert.IsLessThanOrEqualTo(80, hintA.Length);
        StringAssert.EndsWith(hintA, "MapExtensions.g.cs");
        Assert.IsFalse(hintA.Contains('<'));
        Assert.IsFalse(hintA.Contains('/'));
        Assert.AreNotEqual(hintA, hintB);
    }

    [TestMethod]
    public void SymbolExtensions_SafeLocationAttributesAndAccessibility_ShouldWork()
    {
        const string source = """
            using System;

            namespace Demo;

            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public sealed class TagAttribute(string name) : Attribute
            {
                public string Name { get; } = name;
            }

            [Tag("A")]
            [Tag("B")]
            public class PublicHost
            {
                private class PrivateNested { }
                internal class InternalNested { }
            }

            public abstract class AbstractType { }

            public class PrivateCtorType
            {
                private PrivateCtorType() { }
            }
            """;

        var compilation = TestHelper.CreateCompilation("SymExtTest", source);
        var host = compilation.GetTypeByMetadataName("Demo.PublicHost")!;
        var tagAttrSymbol = compilation.GetTypeByMetadataName("Demo.TagAttribute")!;

        var byName = host.GetAttributes("Demo.TagAttribute").ToArray();
        var bySymbol = host.GetAttributes(tagAttrSymbol).ToArray();
        Assert.HasCount(2, byName);
        Assert.HasCount(2, bySymbol);
        Assert.IsTrue(byName[0].GetSafeLocation().IsInSource);
        Assert.AreEqual(Location.None, ((AttributeData?)null).GetSafeLocation());
        Assert.IsTrue(host.GetSafeLocation().IsInSource);

        var privateNested = compilation.GetTypeByMetadataName("Demo.PublicHost+PrivateNested")!;
        var internalNested = compilation.GetTypeByMetadataName("Demo.PublicHost+InternalNested")!;
        var abstractType = compilation.GetTypeByMetadataName("Demo.AbstractType")!;
        var privateCtorType = compilation.GetTypeByMetadataName("Demo.PrivateCtorType")!;

        Assert.IsTrue(host.IsAccessibleFromAssembly(compilation));
        Assert.IsTrue(internalNested.IsAccessibleFromAssembly(compilation));
        Assert.IsFalse(privateNested.IsAccessibleFromAssembly(compilation));

        Assert.IsTrue(host.HasAccessibleParameterlessConstructor(compilation));
        Assert.IsTrue(internalNested.HasAccessibleParameterlessConstructor(compilation));
        Assert.IsFalse(abstractType.HasAccessibleParameterlessConstructor(compilation));
        Assert.IsFalse(privateCtorType.HasAccessibleParameterlessConstructor(compilation));
    }

    [TestMethod]
    public void PartialAndContainingTypeHelpers_ShouldInspectDeclarationsAndGenerateWrapper()
    {
        const string partA = """
            using System;

            namespace Demo.Nested;

            public partial class Outer<TOuter> where TOuter : class
            {
                public partial class Inner<TInner> where TInner : struct
                {
                    public int First { get; set; }
                }
            }
            """;

        const string partB = """
            using System;
            using System.Collections.Generic;

            namespace Demo.Nested;

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class MarkerAttribute : Attribute { }

            public partial class Outer<TOuter>
            {
                [Marker]
                public partial class Inner<TInner>
                {
                    public int Second { get; set; }
                }
            }

            public class NonPartialOuter
            {
                public partial class Child { }
            }
            """;

        var treeA = CSharpSyntaxTree.ParseText(partA, path: "A.cs");
        var treeB = CSharpSyntaxTree.ParseText(partB, path: "B.cs");
        var compilation = TestHelper.CreateCompilation([treeA, treeB], "PartialTest");

        var inner = compilation.GetTypeByMetadataName("Demo.Nested.Outer`1+Inner`1")!;
        var declA = treeA
            .GetRoot()
            .DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.ValueText == "Inner");
        var declB = treeB
            .GetRoot()
            .DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.ValueText == "Inner");

        Assert.IsTrue(inner.IsFirstDeclaration(declA));
        Assert.IsFalse(inner.IsFirstDeclaration(declB));

        var markerAttrs = inner.GetAttributes("Demo.Nested.MarkerAttribute").ToArray();
        Assert.IsFalse(inner.IsPrimaryAttributeDeclaration(declA, markerAttrs));
        Assert.IsTrue(inner.IsPrimaryAttributeDeclaration(declB, markerAttrs));

        Assert.IsTrue(inner.IsAllPartial());
        Assert.IsNull(inner.FindNonPartialDeclarationLocation());

        var child = compilation.GetTypeByMetadataName("Demo.Nested.NonPartialOuter+Child")!;
        Assert.IsTrue(child.IsAllPartial(includeContainingTypes: false));
        Assert.IsFalse(child.IsAllPartial(includeContainingTypes: true));
        Assert.IsNotNull(child.FindNonPartialDeclarationLocation(includeContainingTypes: true));

        var usings = inner.GetAllUsings();
        CollectionAssert.AreEqual(
            new[] { "using System;", "using System.Collections.Generic;" },
            usings.ToArray()
        );
        Assert.AreEqual("where TInner : struct", inner.GetAllConstraintClauses());

        var containing = ContainingTypeInfo.FromSymbol(inner);
        Assert.AreEqual(1, containing.Count);
        Assert.AreEqual("public partial class Outer<TOuter>", containing[0].DeclarationHeader);
        Assert.AreEqual("where TOuter : class", containing[0].ConstraintClauses);

        // 结合 IndentedTextWriter 脚手架输出可编译代码
        using var sw = new StringWriter();
        using var writer = new IndentedTextWriter(sw);
        writer.WriteAutoGeneratedHeader(nullableEnable: true, "CS1591");
        using (writer.BeginNamespace(inner.GetNamespaceOrNull()))
        using (writer.BeginContainingTypes(containing))
        using (writer.BeginBlock("public partial class Inner<TInner>"))
        {
            writer.WriteLine("public int Generated => 42;");
        }

        var generated = sw.ToString();
        StringAssert.Contains(generated, "// <auto-generated/>");
        StringAssert.Contains(generated, "#pragma warning disable CS1591");
        StringAssert.Contains(generated, "namespace Demo.Nested");
        StringAssert.Contains(generated, "public partial class Outer<TOuter>");
        StringAssert.Contains(generated, "where TOuter : class");

        var roundTrip = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(generated));
        DiagnosticException.ThrowIfErrors(roundTrip.GetDiagnostics());
    }

    [TestMethod]
    public void TypePropertyMethodParameterAndSyntaxExtensions_ShouldCoverEdgeCases()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Generic;

            public class GlobalClass { }

            namespace Demo
            {
                public enum SampleMode { None = 0, Fast = 2 }

                public class BaseGeneric<TLeft, TRight>
                {
                    public virtual void Run() { }
                }

                public class DerivedGeneric : BaseGeneric<int, string>, IReadOnlyDictionary<string, int>
                {
                    public override void Run() { }
                    public int AutoProp { get; set; }
                    public int InitAutoProp { get; init; }
                    public int ComputedProp => 1;
                    public int BackedProp { get { return 1; } set { } }
                    public int this[int i] => i;

                    public string? NullableRef { get; set; }
                    public int? NullableVal { get; set; }
                    public int PlainVal { get; set; }

                    public void WithDefaults(
                        int a = 10,
                        string? s = "hi",
                        SampleMode mode = SampleMode.Fast,
                        float f = 1.5f,
                        decimal m = 2.5m,
                        long l = 3L,
                        ulong ul = 4UL,
                        uint u = 5U,
                        Guid g = default,
                        int? n = null,
                        in int @class = 1,
                        params string[] rest
                    ) { }

                    public string[] CollectionExpr { get; } = ["a", "b"];
                    public string[] ImplicitArray { get; } = new[] { "c", "d" };
                    public string[] ExplicitArray { get; } = new string[] { "e" };
                    public string[] SpreadExpr { get; } = [.. new[] { "x" }];
                    public object ImplicitNew { get; } = new();
                    public object ExplicitNew { get; } = new object();

                    // IReadOnlyDictionary 最小实现
                    public int this[string key] => 0;
                    public IEnumerable<string> Keys => Array.Empty<string>();
                    public IEnumerable<int> Values => Array.Empty<int>();
                    public int Count => 0;
                    public bool ContainsKey(string key) => false;
                    public bool TryGetValue(string key, out int value) { value = 0; return false; }
                    public IEnumerator<KeyValuePair<string, int>> GetEnumerator() => throw new NotImplementedException();
                    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
                }
            }
            """;

        var compilation = TestHelper.CreateCompilation("DetailExtTest", source);
        var globalClass = compilation.GetTypeByMetadataName("GlobalClass")!;
        Assert.IsNull(globalClass.GetNamespaceOrNull());

        var derived = compilation.GetTypeByMetadataName("Demo.DerivedGeneric")!;
        var baseOpen = compilation.GetTypeByMetadataName("Demo.BaseGeneric`2")!;
        Assert.AreEqual("Demo", derived.GetNamespaceOrNull());

        // GetBaseType & TryGetGenericTypeArguments
        var closedBaseByName = derived.GetBaseType("Demo.BaseGeneric<TLeft, TRight>");
        var closedBaseBySymbol = derived.GetBaseType(baseOpen);
        Assert.IsNotNull(closedBaseByName);
        Assert.IsNotNull(closedBaseBySymbol);
        Assert.AreEqual(SpecialType.System_Int32, closedBaseByName.TypeArguments[0].SpecialType);
        Assert.AreEqual(SpecialType.System_String, closedBaseBySymbol.TypeArguments[1].SpecialType);

        Assert.IsTrue(
            derived.TryGetGenericTypeArguments(
                "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>",
                out var dictArgs
            )
        );
        Assert.AreEqual(2, dictArgs.Length);
        Assert.AreEqual(SpecialType.System_String, dictArgs[0].SpecialType);
        Assert.AreEqual(SpecialType.System_Int32, dictArgs[1].SpecialType);

        // Nullable helpers
        var nullableRef = derived.FindMember<IPropertySymbol>("NullableRef")!.Type;
        var nullableVal = derived.FindMember<IPropertySymbol>("NullableVal")!.Type;
        var plainVal = derived.FindMember<IPropertySymbol>("PlainVal")!.Type;

        Assert.IsFalse(nullableRef.IsNullableValueType());
        Assert.IsTrue(nullableRef.IsNullableType());
        Assert.AreEqual(
            NullableAnnotation.NotAnnotated,
            nullableRef.UnwrapNullable(removeNullableAnnotation: true).NullableAnnotation
        );

        Assert.IsTrue(nullableVal.IsNullableValueType());
        Assert.IsTrue(nullableVal.IsNullableType());
        Assert.AreEqual(SpecialType.System_Int32, nullableVal.UnwrapNullable().SpecialType);

        Assert.IsFalse(plainVal.IsNullableType());

        // IsAutoProperty
        Assert.IsTrue(derived.FindMember<IPropertySymbol>("AutoProp")!.IsAutoProperty());
        Assert.IsTrue(derived.FindMember<IPropertySymbol>("InitAutoProp")!.IsAutoProperty());
        Assert.IsFalse(derived.FindMember<IPropertySymbol>("ComputedProp")!.IsAutoProperty());
        Assert.IsFalse(derived.FindMember<IPropertySymbol>("BackedProp")!.IsAutoProperty());

        // GetBaseDefinition
        var derivedRun = derived.FindMember<IMethodSymbol>("Run")!;
        var baseRun = baseOpen.FindMember<IMethodSymbol>("Run")!;
        Assert.IsTrue(derivedRun.GetBaseDefinition().SymbolEquals(baseRun));

        // IParameterSymbol.FormatDefaultValue & ToGenerateInfo
        var withDefaults = derived.FindMember<IMethodSymbol>("WithDefaults")!;
        var generatedParams = withDefaults.Parameters.Select(p => p.ToGenerateInfo()).ToList();
        var methodInfo = new MethodGenerateInfo("void", "Forward") { Params = generatedParams };
        var compiledHost = TestHelper.CreateCompilation(
            "ParamCompile",
            source + $"\nnamespace Demo {{ public class Forwarder {{ {methodInfo} }} }}"
        );
        DiagnosticException.ThrowIfErrors(compiledHost.GetDiagnostics());

        // ExpressionSyntax helpers
        var root = compilation.SyntaxTrees.Single().GetRoot();
        ExpressionSyntax GetInitializer(string propName) =>
            root.DescendantNodes()
                .OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == propName)
                .Initializer!.Value;

        Assert.AreEqual(2, GetInitializer("CollectionExpr").GetInlineArrayExpressions()!.Count);
        Assert.AreEqual(2, GetInitializer("ImplicitArray").GetInlineArrayExpressions()!.Count);
        Assert.AreEqual(1, GetInitializer("ExplicitArray").GetInlineArrayExpressions()!.Count);
        Assert.IsNull(GetInitializer("SpreadExpr").GetInlineArrayExpressions());
        Assert.IsNotNull(GetInitializer("ImplicitNew").GetObjectCreationArgumentList());
        Assert.IsNotNull(GetInitializer("ExplicitNew").GetObjectCreationArgumentList());
        Assert.IsNull(GetInitializer("CollectionExpr").GetObjectCreationArgumentList());
    }

    [TestMethod]
    public void TestingEnhancements_RunAgainAndDiagnosticAssertions_ShouldWork()
    {
        const string initialModel = """
            namespace App;

            public class GoodModel { public int Id { get; set; } }
            public class BadModel { }
            """;
        const string unrelatedInitial =
            "namespace App; public class Extra { public int A { get; set; } }";
        const string unrelatedUpdated =
            "namespace App; public class Extra { public int B { get; set; } }";

        var modelTree = CSharpSyntaxTree.ParseText(initialModel, path: "Model.cs");
        var extraTree = CSharpSyntaxTree.ParseText(unrelatedInitial, path: "Extra.cs");
        var compilation = TestHelper.CreateCompilation(
            [modelTree, extraTree],
            "IncrementalHelpersTest",
            fixedAssemblyName: true
        );

        var firstRun = TestHelper.RunGeneratorFromCompilation<DiagnosticProbeGenerator>(
            compilation
        );
        firstRun.AssertHasDiagnostic(
            "TEST001",
            DiagnosticSeverity.Warning,
            expectedSpanText: "BadModel",
            "BadModel"
        );
        firstRun.AssertNoDiagnostic("TEST002");
        Assert.Throws<GenerateInfoException>(() => firstRun.AssertNoDiagnostic("TEST001"));
        Assert.Throws<GenerateInfoException>(() => firstRun.AssertHasDiagnostic("TEST002"));

        // 编辑无关文件并增量重跑, 验证 Cached 与断言 API
        var updatedTree = CSharpSyntaxTree.ParseText(unrelatedUpdated, path: "Extra.cs");
        var secondRun = firstRun.RunAgain(compilation.ReplaceSyntaxTree(extraTree, updatedTree));
        secondRun.AssertStepReasons(
            "ProbeModels",
            IncrementalStepRunReason.Cached,
            IncrementalStepRunReason.Unchanged
        );
        secondRun.AssertHasDiagnostic("TEST001", DiagnosticSeverity.Warning, "BadModel");

        Assert.Throws<GenerateInfoException>(() =>
            secondRun.AssertStepReasons("MissingStep", IncrementalStepRunReason.Cached)
        );
        Assert.Throws<GenerateInfoException>(() =>
            secondRun.AssertStepReasons("ProbeModels", IncrementalStepRunReason.New)
        );
    }

    private sealed class DiagnosticProbeGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var models = context
                .SyntaxProvider.CreateSyntaxProvider(
                    static (node, _) => node is ClassDeclarationSyntax,
                    static (ctx, _) =>
                    {
                        var decl = (ClassDeclarationSyntax)ctx.Node;
                        var name = decl.Identifier.ValueText;
                        if (name == "BadModel")
                        {
                            return (
                                HasDiag: true,
                                Diag: DiagnosticInfo.Create(
                                    WarnDescriptor,
                                    decl.Identifier.GetLocation(),
                                    name
                                )
                            );
                        }
                        return (HasDiag: false, Diag: default(DiagnosticInfo));
                    }
                )
                .Where(static item => item.HasDiag)
                .WithTrackingName("ProbeModels");

            context.RegisterSourceOutput(models, static (spc, item) => item.Diag.ReportTo(spc));
        }
    }

    [TestMethod]
    public void ReviewRegression_ContainingTypesConstraintsUsingsAndPragmaError_ShouldWork()
    {
        const string fileA = """
            global using System.IO;
            using System;

            namespace Demo.Review
            {
                using System.Text;

                public partial interface IVarianceOuter<in TIn, [AttributeUsage(AttributeTargets.All)] out TOut>
                    where TIn : class
                {
                    public unsafe partial class UnsafeMiddle<TItem>
                        where TItem : class
                    {
                        public partial class Leaf { }
                    }
                }

                file partial class FileOuter
                {
                    public partial class FileLeaf { }
                }

                public enum PlainEnum { A }

                public abstract class AbstractAndInterfaceProps
                {
                    public abstract int AbstractProp { get; set; }
                }

                public interface IPropContract
                {
                    int InterfaceProp { get; set; }
                }

                        public partial class PartialPropHost
                        {
                            public partial int UnimplementedPartialProp { get; set; }
                            public partial int ImplementedBodyPartialProp { get; set; }
                        }

                public partial class PartialPropHost
                {
                    private int _backing;
                    public partial int ImplementedBodyPartialProp
                    {
                        get => _backing;
                        set => _backing = value;
                    }
                }

                public static class SpecialDefaultParams
                {
                    public static void Ext(
                        this string receiver,
                        long minLong = long.MinValue,
                        nint ptr = 0,
                        nuint uptr = 0,
                        float f = 0.1f,
                        double d = 0.2d
                    ) { }
                }

                public class PragmaErrorHost
                {
            #pragma warning disable TEST002
                    public int CannotSuppressError;
            #pragma warning restore TEST002
                }
            }
            """;

        const string fileB = """
            using System;

            namespace Demo.Review
            {
                public partial interface IVarianceOuter<in TIn, out TOut>
                    where TIn : class
                    where TOut : struct
                {
                    public partial class UnsafeMiddle<TItem>
                        where TItem : IDisposable
                    {
                        public partial class Leaf { }
                    }
                }
            }
            """;

        var treeA = CSharpSyntaxTree.ParseText(fileA, path: "ReviewA.cs");
        var treeB = CSharpSyntaxTree.ParseText(fileB, path: "ReviewB.cs");
        var compilation = TestHelper.CreateCompilation(
            [treeA, treeB],
            "ReviewRegression",
            compilationOptions: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: true
            )
        );

        // 1. ContainingTypeInfo: 剥离类型参数特性, 保留 in/out 变体, 保留 unsafe, 合并并去重重复约束
        var leaf = compilation.GetTypeByMetadataName(
            "Demo.Review.IVarianceOuter`2+UnsafeMiddle`1+Leaf"
        )!;
        var containing = ContainingTypeInfo.FromSymbol(leaf);
        Assert.AreEqual(2, containing.Count);
        Assert.AreEqual(
            "public partial interface IVarianceOuter<in TIn, out TOut>",
            containing[0].DeclarationHeader
        );
        Assert.AreEqual("where TIn : class where TOut : struct", containing[0].ConstraintClauses);
        Assert.AreEqual(
            "public unsafe partial class UnsafeMiddle<TItem>",
            containing[1].DeclarationHeader
        );
        Assert.AreEqual("where TItem : class, IDisposable", containing[1].ConstraintClauses);

        // 生成嵌套 partial 代码应可直接通过编译 (无 CS0267/CS0409/CS1062/CS8751)
        using var sw = new StringWriter();
        using var writer = new IndentedTextWriter(sw);
        foreach (var u in leaf.GetAllUsings())
            writer.WriteLine(u);
        using (writer.BeginNamespace(leaf.GetNamespaceOrNull()))
        using (writer.BeginContainingTypes(containing))
        using (writer.BeginBlock("public partial class Leaf"))
        {
            writer.WriteLine("public StringBuilder? Builder => null;");
        }
        var generatedText = sw.ToString();
        Assert.IsFalse(generatedText.Contains("global using"));
        StringAssert.Contains(generatedText, "using System.Text;");

        var mergedCompilation = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(generatedText, path: "Leaf.g.cs")
        );
        // 仅允许 UnimplementedPartialProp 没有实现的预期诊断或检查 Leaf.g.cs 自身零错误
        var generatedTreeDiag = mergedCompilation
            .GetDiagnostics()
            .Where(d =>
                d.Severity == DiagnosticSeverity.Error
                && d.Location.SourceTree?.FilePath == "Leaf.g.cs"
            )
            .ToArray();
        Assert.AreEqual(0, generatedTreeDiag.Length);

        // 2. file 外层类型拒绝跨文件生成 partial 壳
        var fileLeaf = treeA
            .GetRoot()
            .DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.ValueText == "FileLeaf");
        var fileLeafSymbol = compilation.GetSemanticModel(treeA).GetDeclaredSymbol(fileLeaf)!;
        Assert.Throws<InvalidOperationException>(() =>
            ContainingTypeInfo.FromSymbol(fileLeafSymbol)
        );

        // 3. IsAllPartial: enum 与元数据符号必须返回 false
        var plainEnum = compilation.GetTypeByMetadataName("Demo.Review.PlainEnum")!;
        Assert.IsFalse(plainEnum.IsAllPartial());
        var systemString = compilation.GetSpecialType(SpecialType.System_String);
        Assert.IsFalse(systemString.IsAllPartial());

        // 4. IsAutoProperty: abstract / interface / 分部属性边界
        var abstractHost = compilation.GetTypeByMetadataName(
            "Demo.Review.AbstractAndInterfaceProps"
        )!;
        var ifaceHost = compilation.GetTypeByMetadataName("Demo.Review.IPropContract")!;
        var partialHost = compilation.GetTypeByMetadataName("Demo.Review.PartialPropHost")!;
        Assert.IsFalse(abstractHost.FindMember<IPropertySymbol>("AbstractProp")!.IsAutoProperty());
        Assert.IsFalse(ifaceHost.FindMember<IPropertySymbol>("InterfaceProp")!.IsAutoProperty());
        Assert.IsFalse(
            partialHost.FindMember<IPropertySymbol>("UnimplementedPartialProp")!.IsAutoProperty()
        );
        Assert.IsFalse(
            partialHost.FindMember<IPropertySymbol>("ImplementedBodyPartialProp")!.IsAutoProperty()
        );

        // 5. IParameterSymbol: long.MinValue, nint/nuint, G9/G17 与 preserveExtensionThis
        var extMethod = compilation
            .GetTypeByMetadataName("Demo.Review.SpecialDefaultParams")!
            .FindMember<IMethodSymbol>("Ext")!;
        var nonExtParams = extMethod.Parameters.Select(p => p.ToGenerateInfo()).ToList();
        Assert.AreEqual(ParameterGenerateType.None, nonExtParams[0].GenerateType);
        var extParams = extMethod
            .Parameters.Select(p => p.ToGenerateInfo(preserveExtensionThis: true))
            .ToList();
        Assert.AreEqual(ParameterGenerateType.This, extParams[0].GenerateType);
        Assert.AreEqual("long.MinValue", extParams[1].Default);
        Assert.AreEqual("(nint)(0)", extParams[2].Default);
        Assert.AreEqual("(nuint)(0)", extParams[3].Default);

        var wrapperClass = new ObjectGenerateInfo("ExtWrapper", ObjectGenerateType.StaticClass)
        {
            Accessibility = Accessibility.Public,
        };
        wrapperClass.Members.Add(
            new MethodGenerateInfo("void", "Forwarded")
            {
                Accessibility = Accessibility.Public,
                IsStatic = true,
                Params = extParams,
            }
        );
        var paramCheckComp = TestHelper.CreateCompilation(
            "ExtParamCompile",
            wrapperClass.ToString()
        );
        DiagnosticException.ThrowIfErrors(paramCheckComp.GetDiagnostics());

        // 6. DiagnosticInfo: Error 级别诊断不受 #pragma warning disable 抑制
        var errorField = compilation
            .GetTypeByMetadataName("Demo.Review.PragmaErrorHost")!
            .FindMember<IFieldSymbol>("CannotSuppressError")!;
        var errInfo = DiagnosticInfo.Create(
            ErrorDescriptor,
            errorField.GetSafeLocation(),
            "CannotSuppressError"
        );
        Assert.IsFalse(errInfo.IsSuppressed);
        Assert.IsNotNull(errInfo.ToDiagnostic());

        var errAnchor = DiagnosticLocationInfo.Create(
            errorField.GetSafeLocation(),
            ErrorDescriptor.Id
        );
        Assert.IsNotNull(
            errAnchor.CreateDiagnostic(ErrorDescriptor, "CannotSuppressError").ToDiagnostic()
        );

        // 7. EscapeIdentifier 幂等 & EscapeAccessPath 支持 ?.
        Assert.AreEqual("@class", "@class".EscapeIdentifier());
        Assert.AreEqual("User?.@class!.@event?", "User?.class!.event?".EscapeAccessPath());

        // 8. RunGenerator 无文件路径输入树时 AssertHasDiagnostic(expectedSpanText) 与 SourceOutput 步骤校验
        var memoryRun = TestHelper.RunGenerator<DiagnosticProbeGenerator>([
            "namespace App; public class BadModel { }",
        ]);
        memoryRun.AssertHasDiagnostic(
            "TEST001",
            DiagnosticSeverity.Warning,
            expectedSpanText: "BadModel"
        );
        memoryRun.AssertStepReasons("SourceOutput", IncrementalStepRunReason.New);
    }
}
