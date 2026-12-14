using System.CodeDom.Compiler;
using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace HKW.SourceGeneratorUtilsTest;

[TestClass]
public sealed class ExtensionsTests
{
    private const string SampleSource = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;

        namespace Demo.Sub;

        public interface IBase<T> { }

        public class BaseClass : IBase<int>
        {
            public const string Tag = "base-tag";
            protected int BaseField;
        }

        public class Outer<TOuter>
        {
            public class Inner<TInner> : BaseClass
            {
                public string? NullableName { get; set; }
                public Task PlainTask() => Task.CompletedTask;
                public Task<int[]> ArrayTask() => Task.FromResult(Array.Empty<int>());
                public ValueTask<string> ValueTaskMethod(int x, string y) => ValueTask.FromResult(y);
                public void SyncNoArgs() { }
                public int SyncWithArgs(int a, int b) => a + b;
            }
        }

        public partial class PropertyHost
        {
            private readonly Func<int, int> _fn = x => x + 1;
            public Func<int, int> LambdaExpr => x => x + 1;
            public int BlockWithComment
            {
                // comment with { and =>
                get
                {
                    var v = 1;
                    return v + 2;
                } // trailing comment
            }
            public partial int PartialProp { get; }
        }

        public partial class PropertyHost
        {
            public partial int PartialProp => 77;
        }
        """;

    [TestMethod]
    public void ITypeSymbolExtensions_NullabilityTaskAndUnderlineName_ShouldWork()
    {
        var compilation = TestHelper.CreateCompilation("ExtTypeTest", SampleSource);
        var outer = compilation.GetTypeByMetadataName("Demo.Sub.Outer`1")!;
        var intType = compilation.GetSpecialType(SpecialType.System_Int32);
        var stringType = compilation.GetSpecialType(SpecialType.System_String);
        var closedOuter1 = outer.Construct(intType);
        var closedInner = closedOuter1.GetTypeMembers("Inner", 1).First().Construct(stringType);
        var closedInner2 = outer
            .Construct(stringType)
            .GetTypeMembers("Inner", 1)
            .First()
            .Construct(intType);
        var inner = compilation.GetTypeByMetadataName("Demo.Sub.Outer`1+Inner`1")!;

        Assert.IsTrue(closedInner.HasInterface("Demo.Sub.IBase<T>"));
        Assert.IsTrue(closedInner.HasInterface("global::Demo.Sub.IBase<int>"));
        Assert.IsNotNull(closedInner.GetInterface("Demo.Sub.IBase`1"));
        Assert.IsTrue(closedInner.InheritedFrom("Demo.Sub.BaseClass"));
        Assert.IsTrue(closedInner.InheritedFrom("global::Demo.Sub.BaseClass"));
        Assert.IsTrue(closedInner.IsName("Inner"));
        Assert.IsTrue(intType.IsSpecialType(SpecialType.System_Int32));

        // 嵌套泛型类的 UnderlineFullName 必须包含外层类与泛型参数以防冲突
        var underline1 = closedInner.GetUnderlineFullName();
        var underline2 = closedInner2.GetUnderlineFullName();
        Assert.AreNotEqual(underline1, underline2);
        StringAssert.Contains(underline1, "Demo_Sub_Outer_Of_System_Int32_Inner_Of_System_String");

        // 可空引用类型注解保留
        var nullableProp = inner.FindMember<IPropertySymbol>("NullableName")!;
        Assert.AreEqual("string?", nullableProp.Type.GetGlobalFullName());
        Assert.AreEqual("string", nullableProp.Type.GetGlobalFullName(includeNullability: false));

        // Task<int[]> 与 ValueTask<string>
        var arrayTask = inner.FindMember<IMethodSymbol>("ArrayTask")!;
        var arrayResult = arrayTask.ReturnType.GetTaskResult();
        Assert.IsInstanceOfType<IArrayTypeSymbol>(arrayResult);

        var valueTask = inner.FindMember<IMethodSymbol>("ValueTaskMethod")!;
        Assert.IsTrue(valueTask.ReturnType.IsTaskLike());
        Assert.AreEqual(
            SpecialType.System_String,
            valueTask.ReturnType.GetTaskResult()!.SpecialType
        );
        Assert.IsNull(valueTask.ReturnType.GetTaskResult(includeValueTask: false));

        var plainTask = inner.FindMember<IMethodSymbol>("PlainTask")!;
        Assert.IsTrue(plainTask.ReturnType.IsTaskLike());
        Assert.IsNull(plainTask.ReturnType.GetTaskResult());
    }

    [TestMethod]
    public void SafeHintName_ShouldGenerateBothTargetsRegardlessOfInputOrder()
    {
        VerifyPair("A_B.C", "A.B_C", "A_B_C_3715b31d.g.cs", "A_B_C_bae6ca2d.g.cs");
        VerifyPair("Demo.Item", "Demo.item", "Demo_Item_215dc2f6.g.cs", "Demo_item_910c63d1.g.cs");
        var longName = "Demo." + new string('L', 140);
        var prefix = "Demo_" + new string('L', 101);
        VerifyPair(
            longName + "X",
            longName + "Y",
            prefix + "_2fa6595b.g.cs",
            prefix + "_d07653c4.g.cs"
        );

        static string Input(string name)
        {
            var split = name.LastIndexOf('.');
            return $$"""
                using HKW.SourceGenerator;
                namespace {{name[..split]}};
                [SourceGeneratorTest("{{name}}")]
                public partial class {{name[(split + 1)..]}} { }
                """;
        }

        static void VerifyPair(string first, string second, string firstHint, string secondHint)
        {
            var reference = MetadataReference.CreateFromFile(
                typeof(HKW.SourceGenerator.SourceGeneratorTestAttribute).Assembly.Location
            );
            var inputs = new[] { Input(first), Input(second) };
            foreach (var order in new[] { inputs, inputs.Reverse().ToArray() })
            {
                var result = TestHelper.RunGenerator<HKW.SourceGenerator.Generator>(
                    order,
                    additionalReferences: [reference]
                );
                result.ThrowIfErrors();
                Assert.AreEqual(2, result.GeneratedTrees.Length);
                var sources = result.GetGeneratedSources();
                StringAssert.Contains(sources[firstHint], first + ":");
                StringAssert.Contains(sources[secondHint], second + ":");
            }
        }
    }

    [TestMethod]
    public void SafeHintName_ShouldIncludeGenericParameterOwner()
    {
        const string source = """
            namespace Demo;
            class A<T> { public void M<U>(U value) {} public void M<U>(U[] values) {} }
            class B<T> { public void M<U>(U value) {} }
            """;
        var compilation = TestHelper.CreateCompilation("Owners", source);
        var a = compilation.GetTypeByMetadataName("Demo.A`1")!;
        var b = compilation.GetTypeByMetadataName("Demo.B`1")!;
        var parameters = new[] { a, b }
            .SelectMany(type =>
                type.TypeParameters.Concat(
                    type.GetMembers("M")
                        .OfType<IMethodSymbol>()
                        .SelectMany(method => method.TypeParameters)
                )
            )
            .ToArray();
        var names = parameters.Select(p => p.GetSafeHintName()).ToArray();
        Assert.AreEqual(
            parameters.Length,
            names.Distinct(StringComparer.OrdinalIgnoreCase).Count()
        );
        Assert.AreNotEqual(a.GetSafeHintName(), a.Construct(b.TypeParameters[0]).GetSafeHintName());
    }

    [TestMethod]
    public void SafeHintName_ShouldDistinguishTypeBoundariesAndShapes()
    {
        var compilation = TestHelper.CreateCompilation(
            "Hints",
            """
            namespace Demo
            {
                class Outer { public class Inner { } }
                class Outer_Inner { }
                class Box<T> { }
                class Box_Of_System_Int32 { }
                unsafe class Fields
                {
                    public delegate*<ref int, void> ByRef;
                    public delegate*<int, void> ByValue;
                }
            }
            """
        );
        var box = compilation.GetTypeByMetadataName("Demo.Box`1")!;
        var number = compilation.GetSpecialType(SpecialType.System_Int32);
        var fields = compilation.GetTypeByMetadataName("Demo.Fields")!;
        var nested = compilation.GetTypeByMetadataName("Demo.Outer+Inner")!;
        var constructed = box.Construct(number);
        Assert.AreEqual("Demo_Outer_Inner_1b5879e3.g.cs", nested.GetSafeHintName());
        Assert.AreEqual("Demo_Box_Of_System_Int32_c8c07923.g.cs", constructed.GetSafeHintName());
        Check(nested, compilation.GetTypeByMetadataName("Demo.Outer_Inner")!);
        Check(constructed, compilation.GetTypeByMetadataName("Demo.Box_Of_System_Int32")!);
        Check(
            box.Construct(compilation.CreateArrayTypeSymbol(number)),
            box.Construct(compilation.CreateArrayTypeSymbol(number, 2))
        );
        Check(
            fields.FindMember<IFieldSymbol>("ByRef")!.Type,
            fields.FindMember<IFieldSymbol>("ByValue")!.Type
        );

        static void Check(ITypeSymbol left, ITypeSymbol right)
        {
            var first = left.GetSafeHintName(".custom.cs", 26);
            var second = right.GetSafeHintName(".custom.cs", 26);
            Assert.AreEqual(26, first.Length);
            StringAssert.EndsWith(first, ".custom.cs");
            Assert.IsFalse(StringComparer.OrdinalIgnoreCase.Equals(first, second));
        }
    }

    [TestMethod]
    public void IMethodSymbolExtensions_BuildInvocationStatement_ShouldSupportSyncTaskAndValueTask()
    {
        var compilation = TestHelper.CreateCompilation("ExtMethodTest", SampleSource);
        var inner = compilation.GetTypeByMetadataName("Demo.Sub.Outer`1+Inner`1")!;

        var syncNoArgs = inner.FindMember<IMethodSymbol>("SyncNoArgs")!;
        Assert.AreEqual("SyncNoArgs();", syncNoArgs.BuildInvocationStatement());
        Assert.AreEqual("target.SyncNoArgs();", syncNoArgs.BuildInvocationStatement("target"));

        var syncWithArgs = inner.FindMember<IMethodSymbol>("SyncWithArgs")!;
        Assert.AreEqual(
            "this.SyncWithArgs(1, 2);",
            syncWithArgs.BuildInvocationStatement("this", "1", "2")
        );
        Assert.Throws<ArgumentException>(() => syncWithArgs.BuildInvocationStatement());

        var valueTask = inner.FindMember<IMethodSymbol>("ValueTaskMethod")!;
        Assert.AreEqual(
            "await svc.ValueTaskMethod(1, \"x\");",
            valueTask.BuildInvocationStatement("svc", "1", "\"x\"")
        );

        var plainTask = inner.FindMember<IMethodSymbol>("PlainTask")!;
        Assert.AreEqual("await PlainTask();", plainTask.BuildInvocationStatement());
    }

    [TestMethod]
    public void IPropertySymbolExtensions_SyntaxNodeExtraction_ShouldHandleCommentsLambdasAndPartial()
    {
        var compilation = TestHelper.CreateCompilation("ExtPropTest", SampleSource);
        var host = compilation.GetTypeByMetadataName("Demo.Sub.PropertyHost")!;

        var lambdaProp = host.FindMember<IPropertySymbol>("LambdaExpr")!;
        Assert.AreEqual("return x => x + 1;", lambdaProp.GetGetMethodContent());

        var blockProp = host.FindMember<IPropertySymbol>("BlockWithComment")!;
        var blockContent = blockProp.GetGetMethodContent();
        Assert.IsNotNull(blockContent);
        StringAssert.Contains(blockContent, "var v = 1;");
        StringAssert.Contains(blockContent, "return v + 2;");

        var partialProp = host.FindMember<IPropertySymbol>("PartialProp")!;
        Assert.AreEqual("return 77;", partialProp.GetGetMethodContent());
    }

    [TestMethod]
    public void ExtractedGetters_ShouldCompileWithRootAndNestedThrowsAndRefReturns()
    {
        const string source = """
            partial class Host
            {
                int _value;
                string? text;
                int Arrow => throw new System.Exception();
                int Accessor { get => throw new System.Exception(); }
                int this[int i] => throw new System.Exception(i.ToString());
                public partial int Partial { get; }
                string Nested => text ?? throw new System.Exception();
                ref int Reference => ref _value;
                System.Func<int> Lambda => () => throw new System.Exception();
            }
            partial class Host { public partial int Partial => throw new System.Exception(); }
            """;
        var host = TestHelper
            .CreateCompilation("GetterSource", source)
            .GetTypeByMetadataName("Host")!;
        string Body(string name)
        {
            var property = host.GetMembers()
                .OfType<IPropertySymbol>()
                .Single(p => p.MetadataName == name);
            return property.GetGetMethodContent() ?? throw new InvalidOperationException(name);
        }

        TestHelper.CompileAndLoad(
            "GetterRoundTrip",
            $$"""
            class Copy
            {
                int _value;
                string? text;
                int Arrow { get { {{Body("Arrow")}} } }
                int Accessor { get { {{Body("Accessor")}} } }
                int this[int i] { get { {{Body("Item")}} } }
                int Partial { get { {{Body("Partial")}} } }
                string Nested { get { {{Body("Nested")}} } }
                ref int Reference { get { {{Body("Reference")}} } }
                System.Func<int> Lambda { get { {{Body("Lambda")}} } }
            }
            """
        );
    }

    [TestMethod]
    public void AccessibilityAndSyntaxTokenListExtensions_ShouldHandleCompoundAccessibilities()
    {
        const string source = """
            public class A
            {
                protected internal class B
                {
                    private protected class C { }
                }
                internal class D { }
                protected class E { }
            }
            file class F { }
            """;

        var compilation = TestHelper.CreateCompilation("ExtAccessTest", source);
        var a = compilation.GetTypeByMetadataName("A")!;
        var b = compilation.GetTypeByMetadataName("A+B")!;
        var c = compilation.GetTypeByMetadataName("A+B+C")!;
        var d = compilation.GetTypeByMetadataName("A+D")!;
        var e = compilation.GetTypeByMetadataName("A+E")!;

        // Protected + Internal 交集为 ProtectedAndInternal (private protected)
        Assert.AreEqual(Accessibility.ProtectedAndInternal, d.GetLowestAccessibility(e));
        Assert.AreEqual(Accessibility.ProtectedAndInternal, c.GetEffectiveAccessibility());
        Assert.AreEqual(Accessibility.ProtectedOrInternal, b.GetEffectiveAccessibility());
        Assert.AreEqual(Accessibility.Public, a.GetLowestAccessibility());

        var root = compilation.SyntaxTrees.First().GetRoot();
        var classes = root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .ToDictionary(x => x.Identifier.Text);
        Assert.AreEqual(Accessibility.Public, classes["A"].Modifiers.GetAccessibility());
        Assert.AreEqual(
            Accessibility.ProtectedOrInternal,
            classes["B"].Modifiers.GetAccessibility()
        );
        Assert.AreEqual(
            Accessibility.ProtectedAndInternal,
            classes["C"].Modifiers.GetAccessibility()
        );
        Assert.AreEqual(Accessibility.Internal, classes["D"].Modifiers.GetAccessibility());
        Assert.AreEqual(Accessibility.Protected, classes["E"].Modifiers.GetAccessibility());
        Assert.IsTrue(classes["F"].Modifiers.HasFileModifier());
    }

    [TestMethod]
    public void SourceGeneratorAndStringAndWriterExtensions_ShouldWork()
    {
        var compilation = TestHelper.CreateCompilation("ExtMiscTest", SampleSource);
        var inner = compilation.GetTypeByMetadataName("Demo.Sub.Outer`1+Inner`1")!;
        Assert.IsNotNull(inner.FindMemberIncludingBaseTypes<IFieldSymbol>("BaseField"));

        var root = compilation.SyntaxTrees.First().GetRoot();
        var semanticModel = compilation.GetSemanticModel(compilation.SyntaxTrees.First());
        var literal = root.DescendantNodes()
            .OfType<LiteralExpressionSyntax>()
            .First(x => x.Token.ValueText == "base-tag");
        Assert.AreEqual("base-tag", literal.GetConstantString(semanticModel));

        Assert.IsTrue("global::System.Int32".IsGlobalName());
        Assert.IsFalse("System.Int32".IsGlobalName());
        Assert.AreEqual("camelCase", "CamelCase".FirstLetterToLower());
        Assert.AreEqual("{T}", "<T>".ReplaceBraces());
        Assert.AreEqual("A_B_C", "A.B.C".ReplaceDotToUnderline());
        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, "a\r\nb\nc".SplitLine());
        Assert.AreEqual(0, ((string?)null).SplitLine().Length);

        using var sw = new StringWriter();
        using var writer = new IndentedTextWriter(sw);
        writer.WriteIf((string?)null, "!", StringEmptyCheckMode.IsNotNull);
        writer.WriteIf(string.Empty, "X", StringEmptyCheckMode.IsNotNull);
        writer.WriteIf(" ", "Y", StringEmptyCheckMode.IsNotNullOrEmpty);
        writer.WriteCollection(new[] { 1, 2, 3 }, ",");
        Assert.AreEqual("X Y1,2,3", sw.ToString());
    }

    [TestMethod]
    public void TypeExtensions_ShouldHandleNestedGenericArraysAndPointers()
    {
        Assert.AreEqual("System.Int32", typeof(int).GetFullName());
        Assert.AreEqual("System.Int32?", typeof(int?).GetFullName());
        Assert.AreEqual("System.Int32[,]", typeof(int[,]).GetFullName());
        Assert.AreEqual(
            "System.Collections.Generic.List<System.Int32>[]",
            typeof(List<int>[]).GetFullName()
        );
        Assert.AreEqual(
            "global::System.Collections.Generic.Dictionary<global::System.String, global::System.Int32>",
            typeof(Dictionary<string, int>).GetGlobalFullName()
        );
        Assert.AreEqual(
            "HKW.SourceGeneratorUtilsTest.ExtensionsTests.NestedOuter<System.Int32>.NestedInner<System.String>",
            typeof(NestedOuter<int>.NestedInner<string>).GetFullName()
        );
        // 锯齿数组维度顺序应保持外 -> 内
        Assert.AreEqual("System.Int32[][,]", typeof(int[][,]).GetFullName());
        Assert.AreEqual("System.Int32[,][]", typeof(int[,][]).GetFullName());
        Assert.AreEqual("global::System.String[][][,]", typeof(string[][][,]).GetGlobalFullName());
    }

    [TestMethod]
    public void ITypeSymbolAndISymbolExtensions_ShouldHandleSpecialTypesSafeHintNameAndSymbolOverloads()
    {
        const string source = """
            using System;
            using System.Collections.Generic;

            namespace Demo.Special;

            public interface IMarker<T> { }
            public class GenericBase<T> { }
            [AttributeUsage(AttributeTargets.Class)]
            public sealed class TagAttribute : Attribute { }

            [Tag]
            public unsafe class SpecialHolder : GenericBase<int>, IMarker<string>
            {
                public int* PtrField;
                public dynamic? DynamicProp { get; set; }
                public Dictionary<string, Dictionary<string, Dictionary<string, List<KeyValuePair<int, string>>>>>? VeryLongType { get; set; }
            }

            file class FileLocalType { }
            """;

        var compilation = TestHelper.CreateCompilation("SpecialTypeTest", source);
        var holder = compilation.GetTypeByMetadataName("Demo.Special.SpecialHolder")!;
        var tagAttr = compilation.GetTypeByMetadataName("Demo.Special.TagAttribute")!;
        var markerOpen = compilation.GetTypeByMetadataName("Demo.Special.IMarker`1")!;
        var baseOpen = compilation.GetTypeByMetadataName("Demo.Special.GenericBase`1")!;

        // 符号重载 (热路径无字符串分配)
        Assert.IsTrue(holder.HasAttribute(tagAttr));
        Assert.IsTrue(holder.TryGetFirstAttribute(tagAttr, out var attrData));
        Assert.IsNotNull(attrData);
        Assert.IsTrue(holder.HasInterface(markerOpen));
        Assert.IsNotNull(holder.GetInterface(markerOpen));
        Assert.IsTrue(holder.InheritedFrom(baseOpen));

        // 指针与 dynamic 的 UnderlineFullName
        var ptrField = holder.FindMember<IFieldSymbol>("PtrField")!;
        Assert.AreEqual("System_Int32_Ptr", ptrField.Type.GetUnderlineFullName());

        var dynProp = holder.FindMember<IPropertySymbol>("DynamicProp")!;
        Assert.AreEqual("dynamic", dynProp.Type.GetUnderlineFullName());

        // 超长类型的 SafeHintName 确定性截断且不含非法字符
        var longProp = holder.FindMember<IPropertySymbol>("VeryLongType")!;
        var hint1 = longProp.Type.GetSafeHintName(".g.cs", maxLength: 60);
        var hint2 = longProp.Type.GetSafeHintName(".g.cs", maxLength: 60);
        Assert.AreEqual(hint1, hint2);
        Assert.IsLessThanOrEqualTo(60, hint1.Length);
        StringAssert.EndsWith(hint1, ".g.cs");

        // file 局部类型不含 '<' 或 '>' 非法文件名字符
        var root = compilation.SyntaxTrees.First().GetRoot();
        var model = compilation.GetSemanticModel(compilation.SyntaxTrees.First());
        var fileDecl = root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .First(c => c.Identifier.Text == "FileLocalType");
        var fileSymbol = (INamedTypeSymbol)model.GetDeclaredSymbol(fileDecl)!;
        var fileHint = fileSymbol.GetSafeHintName();
        Assert.IsFalse(fileHint.Contains('<'));
        Assert.IsFalse(fileHint.Contains('>'));
    }

    [TestMethod]
    public void IMethodSymbolExtensions_BuildInvocationStatement_ShouldSupportRefOutInOptionalParamsGenericAndConfigureAwait()
    {
        const string source = """
            using System.Threading.Tasks;

            namespace Demo.Inv;

            public class Invoker
            {
                public void RefOutIn(ref int a, out string b, in double c) { b = ""; }
                public void OptionalAndParams(int req, int opt = 1, params string[] rest) { }
                public Task<T> GenericAsync<T>(T value) => Task.FromResult(value);
            }
            """;

        var compilation = TestHelper.CreateCompilation("InvTest", source);
        var invoker = compilation.GetTypeByMetadataName("Demo.Inv.Invoker")!;

        var refOutIn = invoker.FindMember<IMethodSymbol>("RefOutIn")!;
        // 默认不对 in 参数强制添加 in 修饰符以兼容字面量与右值
        Assert.AreEqual(
            "svc.RefOutIn(ref x, out var y, 3.14);",
            refOutIn.BuildInvocationStatement("svc", "x", "var y", "3.14")
        );
        // 显式开启 includeInModifier 时自动补齐 in
        Assert.AreEqual(
            "svc.RefOutIn(ref x, out var y, in z);",
            refOutIn.BuildInvocationStatement(
                "svc",
                new[] { "x", "var y", "z" },
                includeInModifier: true
            )
        );
        // 已有 ref/out/in 前缀不重复拼接
        Assert.AreEqual(
            "svc.RefOutIn(ref x, out y, in z);",
            refOutIn.BuildInvocationStatement("svc", "ref x", "out y", "in z")
        );

        var optParams = invoker.FindMember<IMethodSymbol>("OptionalAndParams")!;
        Assert.AreEqual(
            "svc.OptionalAndParams(1);",
            optParams.BuildInvocationStatement("svc", "1")
        );
        Assert.AreEqual(
            "svc.OptionalAndParams(1, 2, \"a\", \"b\", \"c\");",
            optParams.BuildInvocationStatement("svc", "1", "2", "\"a\"", "\"b\"", "\"c\"")
        );
        Assert.Throws<ArgumentException>(() => optParams.BuildInvocationStatement("svc"));

        var genericAsync = invoker.FindMember<IMethodSymbol>("GenericAsync")!;
        Assert.AreEqual(
            "await svc.GenericAsync<int>(42).ConfigureAwait(false);",
            genericAsync.BuildInvocationStatement(
                "svc",
                new[] { "42" },
                typeArguments: new[] { "int" },
                awaitTask: true,
                configureAwaitFalse: true
            )
        );
        Assert.AreEqual(
            "svc.GenericAsync<string>(\"hi\");",
            genericAsync.BuildInvocationStatement(
                "svc",
                new[] { "\"hi\"" },
                typeArguments: new[] { "string" },
                awaitTask: false
            )
        );
        Assert.Throws<ArgumentException>(() =>
            genericAsync.BuildInvocationStatement(
                "svc",
                new[] { "1" },
                typeArguments: new[] { "int", "string" }
            )
        );
    }

    [TestMethod]
    public void Extensions_StrictGenericMatchKeywordInvocationIndexerAndInterfaceMembers_ShouldWork()
    {
        const string source = """
            namespace Demo.Strict;

            public interface IFoo { void BaseOp(); }
            public interface IFoo<T> { T Value { get; } }
            public interface IChild : IFoo { void ChildOp(); }

            public class GenericOnly : IFoo<int>
            {
                public int Value => 1;
                public void @event(ref readonly int x) { }
                public void Overloaded(int a) { }
                public void Overloaded(string a) { }
                public int this[int index] => index * 2;
                public int MultiLineBlock
                {
                    get
                    {
                        var x = 1;
                        if (x > 0)
                        {
                            return x;
                        }
                        return 0;
                    }
                }
            }
            """;

        var compilation = TestHelper.CreateCompilation("StrictExtTest", source);
        var target = compilation.GetTypeByMetadataName("Demo.Strict.GenericOnly")!;

        // 严格元数据路径: 仅实现 IFoo<int> 不得误匹配非泛型 Demo.Strict.IFoo
        Assert.IsFalse(target.HasInterface("Demo.Strict.IFoo"));
        Assert.IsTrue(target.HasInterface("Demo.Strict.IFoo`1"));
        Assert.IsTrue(target.HasInterface("Demo.Strict.IFoo<int>"));
        Assert.IsTrue(target.HasInterface("Demo.Strict.IFoo<T>"));

        // 关键字方法名自动 @ 转义与 ref readonly 参数支持 (默认不加 in 以兼容字面量与右值, 仅在 includeInModifier 时补齐)
        var kwMethod = target.FindMember<IMethodSymbol>("event")!;
        Assert.AreEqual("svc.@event(val);", kwMethod.BuildInvocationStatement("svc", "val"));
        Assert.AreEqual(
            "svc.@event(in val);",
            kwMethod.BuildInvocationStatement("svc", new[] { "val" }, includeInModifier: true)
        );
        Assert.AreEqual(
            "svc.@event(ref val);",
            kwMethod.BuildInvocationStatement("svc", "ref val")
        );
        Assert.AreEqual("svc.@event(in val);", kwMethod.BuildInvocationStatement("svc", "in val"));

        // FindMembers 与接口多继承查找
        Assert.AreEqual(2, target.FindMembers<IMethodSymbol>("Overloaded").Count());
        var childInterface = compilation.GetTypeByMetadataName("Demo.Strict.IChild")!;
        Assert.IsNotNull(childInterface.FindMemberIncludingBaseTypes<IMethodSymbol>("BaseOp"));
        Assert.AreEqual(
            1,
            childInterface.FindMembersIncludingBaseTypes<IMethodSymbol>("BaseOp").Count()
        );

        // 索引器表达式体与多行块体规范化去缩进
        var indexer = target.GetMembers().OfType<IPropertySymbol>().First(p => p.IsIndexer);
        Assert.AreEqual("return index * 2;", indexer.GetGetMethodContent());

        var blockProp = target.FindMember<IPropertySymbol>("MultiLineBlock")!;
        var blockContent = blockProp.GetGetMethodContent()!;
        StringAssert.StartsWith(blockContent, "var x = 1;");
        StringAssert.Contains(blockContent, "    return x;");
    }

    [TestMethod]
    public void IMethodSymbolExtensions_BuildInvocationStatement_ShouldSupportUnreducedAndReducedExtensionMethods()
    {
        const string extensionSource = """
            namespace Demo.ExtInv;

            public static class Extensions
            {
                public static int Double(this int value) => value * 2;
                public static int WithArgs(this string text, int a, int b = 1) => text.Length + a + b;
                public static int WithParams(this string text, int required, params int[] rest) => text.Length + required + rest.Length;
                public static T Echo<T>(this string text, T value) => value;
                public static TResult Map<T, TResult>(this T value, TResult result) => result;
            }

            public class Helpers
            {
                public static int Add(int a, int b) => a + b;
            }

            public class Caller
            {
                public int Run(int value, string text)
                {
                    var a = value.Double();
                    var b = text.WithArgs(1);
                    var c = text.WithParams(1, 2, 3);
                    var d = text.Echo<int>(5);
                    var e = value.Map<int, string>("hi");
                    return a + b + c + d;
                }
            }
            """;

        var compilation = TestHelper.CreateCompilation("ExtInvocation", extensionSource);
        var extensions = compilation.GetTypeByMetadataName("Demo.ExtInv.Extensions")!;
        var helpers = compilation.GetTypeByMetadataName("Demo.ExtInv.Helpers")!;

        // 未归约扩展方法: 第一个 this 参数由 source 表达, 不计入必填数/上限/格式化索引
        var unreducedDouble = extensions.FindMember<IMethodSymbol>("Double")!;
        Assert.AreEqual(MethodKind.Ordinary, unreducedDouble.MethodKind);
        Assert.IsTrue(unreducedDouble.IsExtensionMethod);
        Assert.AreEqual(1, unreducedDouble.Parameters.Length);
        Assert.AreEqual("value.Double();", unreducedDouble.BuildInvocationStatement("value"));
        var extraDouble = Assert.Throws<ArgumentException>(() =>
            unreducedDouble.BuildInvocationStatement("value", "1")
        );
        StringAssert.Contains(
            extraDouble.Message,
            "Method 'Double' accepts at most 0 parameters, but received 1."
        );

        var unreducedWithArgs = extensions.FindMember<IMethodSymbol>("WithArgs")!;
        Assert.AreEqual(3, unreducedWithArgs.Parameters.Length);
        Assert.AreEqual(
            "text.WithArgs(5);",
            unreducedWithArgs.BuildInvocationStatement("text", "5")
        );
        Assert.AreEqual(
            "text.WithArgs(5, 6);",
            unreducedWithArgs.BuildInvocationStatement("text", "5", "6")
        );
        var missingArgs = Assert.Throws<ArgumentException>(() =>
            unreducedWithArgs.BuildInvocationStatement("text")
        );
        StringAssert.Contains(
            missingArgs.Message,
            "Method 'WithArgs' requires at least 1 parameters, but received 0."
        );
        Assert.AreEqual("parameters", missingArgs.ParamName);
        var extraArgs = Assert.Throws<ArgumentException>(() =>
            unreducedWithArgs.BuildInvocationStatement("text", "5", "6", "7")
        );
        StringAssert.Contains(
            extraArgs.Message,
            "Method 'WithArgs' accepts at most 2 parameters, but received 3."
        );

        var unreducedWithParams = extensions.FindMember<IMethodSymbol>("WithParams")!;
        Assert.AreEqual(3, unreducedWithParams.Parameters.Length);
        Assert.AreEqual(
            "text.WithParams(1);",
            unreducedWithParams.BuildInvocationStatement("text", "1")
        );
        Assert.AreEqual(
            "text.WithParams(1, 2, 3);",
            unreducedWithParams.BuildInvocationStatement("text", "1", "2", "3")
        );
        var missingParams = Assert.Throws<ArgumentException>(() =>
            unreducedWithParams.BuildInvocationStatement("text")
        );
        StringAssert.Contains(
            missingParams.Message,
            "requires at least 1 parameters, but received 0."
        );

        var unreducedEcho = extensions.FindMember<IMethodSymbol>("Echo")!;
        Assert.AreEqual(2, unreducedEcho.Parameters.Length);
        Assert.AreEqual(1, unreducedEcho.Arity);
        Assert.AreEqual(
            "text.Echo<int>(5);",
            unreducedEcho.BuildInvocationStatement(
                "text",
                new[] { "5" },
                typeArguments: new[] { "int" }
            )
        );
        Assert.Throws<ArgumentException>(() =>
            unreducedEcho.BuildInvocationStatement(
                "text",
                new[] { "5" },
                typeArguments: new[] { "int", "string" }
            )
        );

        var unreducedMap = extensions.FindMember<IMethodSymbol>("Map")!;
        Assert.AreEqual(2, unreducedMap.Arity);
        Assert.AreEqual(
            "value.Map<int, string>(\"hi\");",
            unreducedMap.BuildInvocationStatement(
                "value",
                new[] { "\"hi\"" },
                typeArguments: new[] { "int", "string" }
            )
        );

        // 非扩展方法的静态方法行为不变 (this 跳过逻辑不生效)
        var add = helpers.FindMember<IMethodSymbol>("Add")!;
        Assert.IsFalse(add.IsExtensionMethod);
        Assert.AreEqual("Helpers.Add(1, 2);", add.BuildInvocationStatement("Helpers", "1", "2"));
        Assert.Throws<ArgumentException>(() => add.BuildInvocationStatement("Helpers", "1"));

        // 归约扩展方法 (语义模型调用点得到) 输出与未归约符号一致
        var tree = compilation.SyntaxTrees.Single();
        var model = compilation.GetSemanticModel(tree);
        IMethodSymbol Reduced(string name)
        {
            var invocation = tree.GetRoot()
                .DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .First(i =>
                    i.Expression is MemberAccessExpressionSyntax member
                    && member.Name.Identifier.Text == name
                );
            var symbol = (IMethodSymbol)model.GetSymbolInfo(invocation).Symbol!;
            Assert.AreEqual(MethodKind.ReducedExtension, symbol.MethodKind);
            return symbol;
        }

        var reducedDouble = Reduced("Double");
        Assert.AreEqual(0, reducedDouble.Parameters.Length);
        Assert.AreEqual("value.Double();", reducedDouble.BuildInvocationStatement("value"));

        var reducedWithArgs = Reduced("WithArgs");
        Assert.AreEqual(2, reducedWithArgs.Parameters.Length);
        Assert.AreEqual("text.WithArgs(5);", reducedWithArgs.BuildInvocationStatement("text", "5"));
        Assert.AreEqual(
            "text.WithArgs(5, 6);",
            reducedWithArgs.BuildInvocationStatement("text", "5", "6")
        );
        Assert.Throws<ArgumentException>(() => reducedWithArgs.BuildInvocationStatement("text"));

        var reducedWithParams = Reduced("WithParams");
        Assert.AreEqual(
            "text.WithParams(1, 2, 3);",
            reducedWithParams.BuildInvocationStatement("text", "1", "2", "3")
        );

        var reducedEcho = Reduced("Echo");
        Assert.AreEqual(
            "text.Echo<int>(5);",
            reducedEcho.BuildInvocationStatement(
                "text",
                new[] { "5" },
                typeArguments: new[] { "int" }
            )
        );

        var reducedMap = Reduced("Map");
        Assert.AreEqual(
            "value.Map<int, string>(\"hi\");",
            reducedMap.BuildInvocationStatement(
                "value",
                new[] { "\"hi\"" },
                typeArguments: new[] { "int", "string" }
            )
        );

        // 生成的调用文本必须可编译
        var statements = new[]
        {
            unreducedDouble.BuildInvocationStatement("value"),
            unreducedWithArgs.BuildInvocationStatement("text", "5", "6"),
            unreducedWithParams.BuildInvocationStatement("text", "1", "2", "3"),
            unreducedEcho.BuildInvocationStatement(
                "text",
                new[] { "5" },
                typeArguments: new[] { "int" }
            ),
            unreducedMap.BuildInvocationStatement(
                "value",
                new[] { "\"hi\"" },
                typeArguments: new[] { "int", "string" }
            ),
            reducedDouble.BuildInvocationStatement("value"),
            reducedWithArgs.BuildInvocationStatement("text", "5", "6"),
            reducedWithParams.BuildInvocationStatement("text", "1", "2", "3"),
            reducedEcho.BuildInvocationStatement(
                "text",
                new[] { "5" },
                typeArguments: new[] { "int" }
            ),
            reducedMap.BuildInvocationStatement(
                "value",
                new[] { "\"hi\"" },
                typeArguments: new[] { "int", "string" }
            ),
        };
        var generatedCaller =
            "namespace Demo.ExtInv;\n"
            + "public class GeneratedCaller\n{\n    public void Run(int value, string text)\n    {\n        "
            + string.Join("\n        ", statements)
            + "\n    }\n}\n";
        var callerCompilation = TestHelper.CreateCompilation(
            "ExtInvocationCompile",
            new[] { extensionSource, generatedCaller }
        );
        var errors = callerCompilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }

    [TestMethod]
    public void ParameterGenerateTypeThis_ShouldGenerateCompilableExtensionMethod()
    {
        var thisParameter = new ParameterGenerateInfo("int", "value")
        {
            GenerateType = ParameterGenerateType.This,
        };
        Assert.AreEqual("this int value", thisParameter.ToString());

        var doubleMethod = new MethodGenerateInfo("int", "Double")
        {
            Accessibility = Accessibility.Public,
            IsStatic = true,
            Params = [thisParameter],
            ExpressionBody = "value * 2",
        };
        var extensionSource = $$"""
            namespace Demo.GeneratedExt;

            public static class GeneratedExtensions
            {
                {{doubleMethod}}
            }
            """;
        StringAssert.Contains(extensionSource, "public static int Double(this int value)");

        const string useSource = """
            namespace Demo.GeneratedExt;

            public class Use
            {
                public int Run(int value) => value.Double();
            }
            """;
        var compilation = TestHelper.CreateCompilation(
            "GeneratedExtMethod",
            new[] { extensionSource, useSource }
        );
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));

        var extensionType = compilation.GetTypeByMetadataName(
            "Demo.GeneratedExt.GeneratedExtensions"
        )!;
        var method = extensionType.FindMember<IMethodSymbol>("Double")!;
        Assert.AreEqual(MethodKind.Ordinary, method.MethodKind);
        Assert.IsTrue(method.IsExtensionMethod);
        Assert.AreEqual("value.Double();", method.BuildInvocationStatement("value"));

        var useTree = compilation.SyntaxTrees.Last();
        var model = compilation.GetSemanticModel(useTree);
        var invocation = useTree
            .GetRoot()
            .DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Single();
        var reduced = (IMethodSymbol)model.GetSymbolInfo(invocation).Symbol!;
        Assert.AreEqual(MethodKind.ReducedExtension, reduced.MethodKind);
        Assert.AreEqual("value.Double();", reduced.BuildInvocationStatement("value"));
    }

    [TestMethod]
    public void IMethodSymbolExtensions_BuildInvocationStatement_RefReadonly_ShouldMatchInSemantics()
    {
        const string source = """
            namespace Demo.RefReadonly;

            public class Service
            {
                public void Accept(ref readonly int value) { }
            }
            """;
        var compilation = TestHelper.CreateCompilation("RefReadonlyTest", source);
        var accept = compilation
            .GetTypeByMetadataName("Demo.RefReadonly.Service")!
            .FindMember<IMethodSymbol>("Accept")!;

        // 默认不加 in: 字面量与右值可直接作为实参
        Assert.AreEqual("svc.Accept(1);", accept.BuildInvocationStatement("svc", "1"));
        Assert.AreEqual("svc.Accept(2 + 3);", accept.BuildInvocationStatement("svc", "2 + 3"));
        Assert.AreEqual("svc.Accept(x);", accept.BuildInvocationStatement("svc", "x"));
        // includeInModifier=true 时才补 in, 并保留已有 ref/in 前缀
        Assert.AreEqual(
            "svc.Accept(in x);",
            accept.BuildInvocationStatement("svc", new[] { "x" }, includeInModifier: true)
        );
        Assert.AreEqual("svc.Accept(ref x);", accept.BuildInvocationStatement("svc", "ref x"));
        Assert.AreEqual("svc.Accept(in x);", accept.BuildInvocationStatement("svc", "in x"));
        Assert.AreEqual(
            "svc.Accept(ref x);",
            accept.BuildInvocationStatement("svc", new[] { "ref x" }, includeInModifier: true)
        );

        var callerSource =
            "namespace Demo.RefReadonly;\npublic class Caller\n{\n    public void Run(Service svc, int x)\n    {\n        "
            + string.Join(
                "\n        ",
                new[]
                {
                    accept.BuildInvocationStatement("svc", "1"),
                    accept.BuildInvocationStatement("svc", "2 + 3"),
                    accept.BuildInvocationStatement("svc", "x"),
                    accept.BuildInvocationStatement("svc", new[] { "x" }, includeInModifier: true),
                    accept.BuildInvocationStatement("svc", "ref x"),
                    accept.BuildInvocationStatement("svc", "in x"),
                }
            )
            + "\n    }\n}\n";
        var callerCompilation = TestHelper.CreateCompilation(
            "RefReadonlyCaller",
            new[] { source, callerSource }
        );
        var errors = callerCompilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }

    [TestMethod]
    public void IMethodSymbolExtensions_BuildInvocationStatement_StaticCallOfExtensionMethod_ShouldThrowAsBreakingChange()
    {
        // 接收者风格为默认行为: 未归约扩展方法不再支持静态调用形式 (相对 0.2.x 的破坏性变更).
        // 第一个 this 接收者参数固定由 source 表达, 静态形式传入的接收者实参会参与数量校验并导致异常或参数错位.
        const string source = """
            namespace Demo.StaticBreak;

            public static class Ext
            {
                public static int Double(this int value) => value * 2;
                public static string WithArgs(this string text, int a, int b = 1) => text + a + b;
                public static int WithParams(this string text, int required, params int[] rest) => text.Length + required + rest.Length;
                public static int RefExt(this ref int value, int y) => value + y;
            }
            """;
        var compilation = TestHelper.CreateCompilation("ExtStaticInvocation", source);
        var ext = compilation.GetTypeByMetadataName("Demo.StaticBreak.Ext")!;
        IMethodSymbol Method(string name) => ext.FindMember<IMethodSymbol>(name)!;

        // 静态调用形式 Ext.Double(value): 跳过 this 后方法接受 0 个实参, 实参 1 个抛 ArgumentException
        var doubleMethod = Method("Double");
        var doubleError = Assert.Throws<ArgumentException>(() =>
            doubleMethod.BuildInvocationStatement("Demo.StaticBreak.Ext", "value")
        );
        StringAssert.Contains(
            doubleError.Message,
            "Method 'Double' accepts at most 0 parameters, but received 1."
        );
        Assert.AreEqual("parameters", doubleError.ParamName);
        // source 为 null 时同样按接收者风格计数并抛出
        var noSourceError = Assert.Throws<ArgumentException>(() =>
            doubleMethod.BuildInvocationStatement(null, "value")
        );
        StringAssert.Contains(
            noSourceError.Message,
            "Method 'Double' accepts at most 0 parameters, but received 1."
        );

        // 可选参数: 静态调用 3 个实参超过跳过 this 后的上限 2
        var withArgs = Method("WithArgs");
        var withArgsError = Assert.Throws<ArgumentException>(() =>
            withArgs.BuildInvocationStatement("Demo.StaticBreak.Ext", "text", "5", "6")
        );
        StringAssert.Contains(
            withArgsError.Message,
            "Method 'WithArgs' accepts at most 2 parameters, but received 3."
        );
        // 静态调用恰好 2 个实参时数量校验偶然通过, 但实参整体错位: text 被格式化到 int 形参位置
        Assert.AreEqual(
            "Demo.StaticBreak.Ext.WithArgs(text, 5);",
            withArgs.BuildInvocationStatement("Demo.StaticBreak.Ext", "text", "5")
        );

        // params 方法: 跳过 this 后 required 仍为必填; 静态调用 (text, 1, 2, 3) 不抛但整体错位
        var withParams = Method("WithParams");
        Assert.AreEqual(
            "Demo.StaticBreak.Ext.WithParams(text, 1, 2, 3);",
            withParams.BuildInvocationStatement("Demo.StaticBreak.Ext", "text", "1", "2", "3")
        );

        // ref this: 静态调用 (ref x, 1) 超过跳过 this 后的上限 1
        var refExt = Method("RefExt");
        var refExtError = Assert.Throws<ArgumentException>(() =>
            refExt.BuildInvocationStatement("Demo.StaticBreak.Ext", "ref x", "1")
        );
        StringAssert.Contains(
            refExtError.Message,
            "Method 'RefExt' accepts at most 1 parameters, but received 2."
        );

        // 接收者风格受支持: ref this 接收者由 source 表达, 其余实参正常格式化且调用可编译
        Assert.AreEqual("value.RefExt(1);", refExt.BuildInvocationStatement("value", "1"));
        Assert.AreEqual("value.Double();", doubleMethod.BuildInvocationStatement("value"));
        var callerCompilation = TestHelper.CreateCompilation(
            "ExtStaticReceiverCompile",
            new[]
            {
                source,
                "namespace Demo.StaticBreak;\npublic class Caller\n{\n    public int Run(int value)\n    {\n        return value.RefExt(1) + value.Double();\n    }\n}\n",
            }
        );
        var errors = callerCompilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }

    [TestMethod]
    public void IMethodSymbolExtensions_BuildInvocationStatement_InParameter_ShouldPreserveRefPrefix()
    {
        const string source = """
            namespace Demo.InParam;

            public class Service
            {
                public void AcceptIn(in int value) { }
            }
            """;
        var compilation = TestHelper.CreateCompilation("InParamTest", source);
        var accept = compilation
            .GetTypeByMetadataName("Demo.InParam.Service")!
            .FindMember<IMethodSymbol>("AcceptIn")!;

        // includeInModifier=true 时保留实参已有的 ref/in 前缀, 不再生成非法的 in ref x
        Assert.AreEqual(
            "svc.AcceptIn(ref x);",
            accept.BuildInvocationStatement("svc", new[] { "ref x" }, includeInModifier: true)
        );
        Assert.AreEqual(
            "svc.AcceptIn(in x);",
            accept.BuildInvocationStatement("svc", new[] { "in x" }, includeInModifier: true)
        );
        Assert.AreEqual(
            "svc.AcceptIn(in x);",
            accept.BuildInvocationStatement("svc", new[] { "x" }, includeInModifier: true)
        );
        Assert.AreEqual("svc.AcceptIn(ref x);", accept.BuildInvocationStatement("svc", "ref x"));
        Assert.AreEqual("svc.AcceptIn(in x);", accept.BuildInvocationStatement("svc", "in x"));
        Assert.AreEqual("svc.AcceptIn(x);", accept.BuildInvocationStatement("svc", "x"));

        // 生成的调用文本可编译 (in 参数接受 ref/in/变量实参)
        var callerSource =
            "namespace Demo.InParam;\npublic class Caller\n{\n    public void Run(Service svc, int x)\n    {\n        "
            + string.Join(
                "\n        ",
                new[]
                {
                    accept.BuildInvocationStatement(
                        "svc",
                        new[] { "ref x" },
                        includeInModifier: true
                    ),
                    accept.BuildInvocationStatement(
                        "svc",
                        new[] { "in x" },
                        includeInModifier: true
                    ),
                    accept.BuildInvocationStatement("svc", new[] { "x" }, includeInModifier: true),
                    accept.BuildInvocationStatement("svc", "x"),
                }
            )
            + "\n    }\n}\n";
        var callerCompilation = TestHelper.CreateCompilation(
            "InParamCaller",
            new[] { source, callerSource }
        );
        var errors = callerCompilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }

    [TestMethod]
    public void IPropertySymbolExtensions_BlockGetter_ShouldNotInsertExtraBlankLines()
    {
        const string source = """
            class Host
            {
                int NoBlankLines
                {
                    get
                    {
                        int a = 1;
                        int b = 2;
                        return a + b;
                    }
                }

                int WithBlankLine
                {
                    get
                    {
                        int a = 1;

                        int b = 2;
                        return a + b;
                    }
                }
            }
            """;
        var compilation = TestHelper.CreateCompilation("GetterLines", source);
        var host = compilation.GetTypeByMetadataName("Host")!;
        var newLine = Environment.NewLine;

        var noBlank = host.FindMember<IPropertySymbol>("NoBlankLines")!.GetGetMethodContent();
        Assert.AreEqual(string.Join(newLine, "int a = 1;", "int b = 2;", "return a + b;"), noBlank);

        var withBlank = host.FindMember<IPropertySymbol>("WithBlankLine")!.GetGetMethodContent();
        Assert.AreEqual(
            string.Join(newLine, "int a = 1;", "", "int b = 2;", "return a + b;"),
            withBlank
        );

        // 提取出的正文重新包裹为块体 getter 后必须可编译并保持行为
        var copySource =
            "class Copy\n{\n    int NoBlankLines { get { "
            + noBlank
            + " } }\n    int WithBlankLine { get { "
            + withBlank
            + " } }\n}\n";
        var copyCompilation = TestHelper.CreateCompilation("GetterLinesCopy", copySource);
        var errors = copyCompilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }

    [TestMethod]
    public void SafeHintName_AndUnderlineName_ShouldEncodeNullableReferenceAnnotations()
    {
        // 固定值说明: NEW-CORE-02 后类型身份仅对显式可空注解 (NullableAnnotation.Annotated) 编码,
        // None 与 NotAnnotated 归一化为不编码; GetUnderlineFullName 对显式可空引用注解追加 _Nullable;
        // 因此非空引用类型摘要回到基线固定值 (string 2c3a55ae, string[] 9893f840, IEnumerable<string> 0bb321a2),
        // 可空类型保留独立摘要, 既有类型定义固定值 (如 Demo_Outer_Inner_1b5879e3.g.cs、Demo_Box_Of_System_Int32_c8c07923.g.cs) 保持不变.
        const string source = """
            #nullable enable
            using System.Collections.Generic;

            namespace Demo.Nullable;

            public class Holder
            {
                public IEnumerable<string> NotNull { get; set; } = null!;
                public IEnumerable<string?> Nullable { get; set; } = null!;
                public string?[] NullableArray { get; set; } = null!;
                public string[] NotNullArray { get; set; } = null!;
                public List<string?[]> NestedNullableElement { get; set; } = null!;
                public List<string?[]>? NestedNullableBoth { get; set; }
                public List<string[]> NestedNotNull { get; set; } = null!;
                public string Plain { get; set; } = "";
                public string? Annotated { get; set; }
            }
            """;
        var compilation = TestHelper.CreateCompilation("NullableHints", source);
        var holder = compilation.GetTypeByMetadataName("Demo.Nullable.Holder")!;
        ITypeSymbol TypeOf(string name) => holder.FindMember<IPropertySymbol>(name)!.Type;

        var notNull = TypeOf("NotNull");
        var nullable = TypeOf("Nullable");
        Assert.AreEqual(
            "System_Collections_Generic_IEnumerable_Of_System_String_0bb321a2.g.cs",
            notNull.GetSafeHintName()
        );
        Assert.AreEqual(
            "System_Collections_Generic_IEnumerable_Of_System_String_Nullable_a40f8b5b.g.cs",
            nullable.GetSafeHintName()
        );
        Assert.AreEqual(
            "System_Collections_Generic_IEnumerable_Of_System_String",
            notNull.GetUnderlineFullName()
        );
        Assert.AreEqual(
            "System_Collections_Generic_IEnumerable_Of_System_String_Nullable",
            nullable.GetUnderlineFullName()
        );
        Assert.AreNotEqual(notNull.GetSafeHintName(), nullable.GetSafeHintName());
        // 同一符号重复调用摘要稳定
        Assert.AreEqual(nullable.GetSafeHintName(), nullable.GetSafeHintName());

        Assert.AreEqual(
            "System_String_Array_9893f840.g.cs",
            TypeOf("NotNullArray").GetSafeHintName()
        );
        Assert.AreEqual(
            "System_String_Nullable_Array_4e315a4b.g.cs",
            TypeOf("NullableArray").GetSafeHintName()
        );
        Assert.AreEqual(
            "System_Collections_Generic_List_Of_System_String_Array_6b7376e8.g.cs",
            TypeOf("NestedNotNull").GetSafeHintName()
        );
        Assert.AreEqual(
            "System_Collections_Generic_List_Of_System_String_Nullable_Array_2b37c17e.g.cs",
            TypeOf("NestedNullableElement").GetSafeHintName()
        );
        Assert.AreEqual(
            "System_Collections_Generic_List_Of_System_String_Nullable_Array_Nullable_5256b635.g.cs",
            TypeOf("NestedNullableBoth").GetSafeHintName()
        );
        Assert.AreEqual("System_String_2c3a55ae.g.cs", TypeOf("Plain").GetSafeHintName());
        Assert.AreEqual(
            "System_String_Nullable_5d9371d3.g.cs",
            TypeOf("Annotated").GetSafeHintName()
        );
        Assert.AreEqual(
            "System_Collections_Generic_List_Of_System_String_Nullable_Array_Nullable",
            TypeOf("NestedNullableBoth").GetUnderlineFullName()
        );
        Assert.AreNotEqual(
            TypeOf("NestedNullableElement").GetSafeHintName(),
            TypeOf("NestedNullableBoth").GetSafeHintName()
        );

        // 同一编译内跨来源一致: 源属性, GetSpecialType+Construct, GetTypeByMetadataName+Construct,
        // 源 string+元数据泛型定义 Construct 应得到相同摘要 (修复前分别为 b5291aef / 0bb321a2 / 988aa563)
        var ienumDef = compilation.GetTypeByMetadataName(
            "System.Collections.Generic.IEnumerable`1"
        )!;
        var specialConstruct = ienumDef.Construct(
            compilation.GetSpecialType(SpecialType.System_String)
        );
        var metadataConstruct = ienumDef.Construct(
            compilation.GetTypeByMetadataName("System.String")!
        );
        var sourceStringConstruct = ienumDef.Construct(TypeOf("Plain"));
        Assert.AreEqual(notNull.GetSafeHintName(), specialConstruct.GetSafeHintName());
        Assert.AreEqual(notNull.GetSafeHintName(), metadataConstruct.GetSafeHintName());
        Assert.AreEqual(notNull.GetSafeHintName(), sourceStringConstruct.GetSafeHintName());
        Assert.AreEqual(
            "System_Collections_Generic_IEnumerable_Of_System_String_0bb321a2.g.cs",
            specialConstruct.GetSafeHintName()
        );
        // 非空 string 的跨来源摘要同样回到基线固定值
        Assert.AreEqual(
            "System_String_2c3a55ae.g.cs",
            compilation.GetSpecialType(SpecialType.System_String).GetSafeHintName()
        );
        Assert.AreEqual(
            "System_String_2c3a55ae.g.cs",
            compilation.GetTypeByMetadataName("System.String")!.GetSafeHintName()
        );
        // 可空泛型实参构造与源属性可空类型一致
        Assert.AreEqual(
            nullable.GetSafeHintName(),
            ienumDef.Construct(TypeOf("Annotated")).GetSafeHintName()
        );

        // nullable disable 上下文的非空类型与 enable 上下文摘要一致
        const string disabledSource = """
            using System.Collections.Generic;

            public class DisabledHolder
            {
                public IEnumerable<string> NotNull { get; set; }
                public string Plain { get; set; }
            }
            """;
        var disabledCompilation = TestHelper.CreateCompilation(
            "NullableDisabledHints",
            disabledSource
        );
        var disabledHolder = disabledCompilation.GetTypeByMetadataName("DisabledHolder")!;
        Assert.AreEqual(
            notNull.GetSafeHintName(),
            disabledHolder.FindMember<IPropertySymbol>("NotNull")!.Type.GetSafeHintName()
        );
        Assert.AreEqual(
            "System_String_2c3a55ae.g.cs",
            disabledHolder.FindMember<IPropertySymbol>("Plain")!.Type.GetSafeHintName()
        );

        var hintNames = new[]
        {
            notNull,
            nullable,
            TypeOf("NotNullArray"),
            TypeOf("NullableArray"),
            TypeOf("NestedNotNull"),
            TypeOf("NestedNullableElement"),
            TypeOf("NestedNullableBoth"),
            TypeOf("Plain"),
            TypeOf("Annotated"),
        }
            .Select(t => t.GetSafeHintName())
            .ToArray();
        Assert.AreEqual(
            hintNames.Length,
            hintNames.Distinct(StringComparer.OrdinalIgnoreCase).Count()
        );
    }

    private sealed class NestedOuter<T1>
    {
        public sealed class NestedInner<T2> { }
    }
}
