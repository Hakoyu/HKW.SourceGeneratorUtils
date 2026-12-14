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

        // 关键字方法名自动 @ 转义与 ref readonly 参数支持
        var kwMethod = target.FindMember<IMethodSymbol>("event")!;
        Assert.AreEqual("svc.@event(in val);", kwMethod.BuildInvocationStatement("svc", "val"));
        Assert.AreEqual(
            "svc.@event(ref val);",
            kwMethod.BuildInvocationStatement("svc", "ref val")
        );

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

    private sealed class NestedOuter<T1>
    {
        public sealed class NestedInner<T2> { }
    }
}
