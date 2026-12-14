using System.CodeDom.Compiler;
using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace HKW.SourceGeneratorUtilsTest;

[TestClass]
public sealed class SourceGeneratorUtilsTests
{
    [TestMethod]
    public void CompiledTypes_ShouldAcceptEquivalentSpellings()
    {
        var tuple = new FieldGenerateInfo("(int A, string B)", "Pair") { Default = "(7, \"ok\")" };
        Assert.AreEqual((7, "ok"), TestHelper.FieldCompilation<(int, string)>(tuple));
        var method = new MethodGenerateInfo("global::System.Nullable<int>", "Read", "return p.A;")
        {
            Params = [new ParameterGenerateInfo("(int A, string B)", "p")],
        };
        Assert.AreEqual(3, TestHelper.MethodCompilation<int?>(method, (3, "x")));
        Assert.IsTrue(TestHelper.TypeNameEquals("(int X, string Y)", typeof((int, string))));
        Assert.IsTrue(TestHelper.TypeNameEquals("global::System.Nullable<int>", typeof(int?)));
        Assert.IsFalse(TestHelper.TypeNameEquals("(string X, int Y)", typeof((int, string))));
        Assert.IsFalse(TestHelper.TypeNameEquals("int", typeof(int?)));
        Assert.IsFalse(TestHelper.TypeNameEquals("Other.Version", typeof(Version)));
    }

    [TestMethod]
#pragma warning disable CS0618 // 故意验证已过时旧式 (generateInfo, context) 重载的兼容行为
    public void ContextAsSecondArgument_ShouldReadWithoutInvokingSetter()
    {
        var context = new GeneratorContext("Test", "1");
        var field = new FieldGenerateInfo("object", "F") { Default = "\"seed\"" };
        Assert.AreEqual("seed", TestHelper.FieldCompilation<object>(field, context));
        Assert.AreSame(context, TestHelper.FieldCompilation<object>(field, input: context));
        var property = new PropertyGenerateInfo("object", "P", new("return 42;"))
        {
            SetMethod = new("throw new System.InvalidOperationException();"),
        };
        Assert.AreEqual(42, TestHelper.PropertyCompilation<object>(property, context));
        // 旧式判空路径传入 null context 仍执行赋值 (属性 setter 反射调用异常保持原有包装行为)
        Assert.Throws<System.Reflection.TargetInvocationException>(() =>
            TestHelper.PropertyCompilation<object>(property, null)
        );
    }
#pragma warning restore CS0618

    [TestMethod]
#pragma warning disable CS0618 // 故意验证已过时旧式 (generateInfo, context) 重载的 null 语义
    public void MemberCompilation_ShouldDistinguishOmittedInputAndNull()
    {
        var field = new FieldGenerateInfo("string", "Name") { Default = "\"seed\"" };
        Assert.AreEqual("seed", TestHelper.FieldCompilation<string>(field));
        Assert.IsNull(TestHelper.FieldCompilation<string?>(field, null));
        var property = new PropertyGenerateInfo("string", "Name", new(";"))
        {
            SetMethod = new(";"),
            Default = "\"seed\"",
        };
        Assert.AreEqual("seed", TestHelper.PropertyCompilation<string>(property));
        Assert.IsNull(TestHelper.PropertyCompilation<string?>(property, input: null));
        var context = new GeneratorContext("Test", "1.0");
        Assert.AreEqual("seed", TestHelper.FieldCompilation<string>(context, field));
        Assert.IsNull(TestHelper.FieldCompilation<string?>(field, context, null));
        Assert.AreEqual("seed", TestHelper.PropertyCompilation<string>(context, property));
        property.SetMethod = new("throw new System.InvalidOperationException();");
        property.GetMethod = new("return \"ok\";");
        property.Default = string.Empty;
        Assert.AreEqual("ok", TestHelper.PropertyCompilation<string>(property));
        // 属性 setter 反射调用异常保持原有 TargetInvocationException 包装行为不变
        Assert.Throws<System.Reflection.TargetInvocationException>(() =>
            TestHelper.PropertyCompilation<string>(property, context, null)
        );
        property.SetMethod = null;
        Assert.Throws<ArgumentException>(() =>
            TestHelper.PropertyCompilation<string>(property, null)
        );
    }
#pragma warning restore CS0618

    [TestMethod]
    public void SemanticCheck_ShouldBindIndependentTypeInDeclarationScope()
    {
        var compilation = TestHelper.CreateCompilation(
            "Types",
            "using A = System.Version; class Program { A Value; }"
        );
        TestHelper.CheckDeclaredTypes(
            compilation,
            new FieldGenerateInfo("global::System.Version", "Value")
        );
        var other = new FieldGenerateInfo("System.DateTime", "Value");
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.CheckDeclaredTypes(compilation, other)
        );
        other.TypeName = "Missing";
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.CheckDeclaredTypes(compilation, other)
        );
        var tuple = TestHelper.CreateCompilation(
            "Tuple",
            "class Program { (int X, string Y) Value; }"
        );
        TestHelper.CheckDeclaredTypes(tuple, new FieldGenerateInfo("(int A, string B)", "Value"));
    }

    [TestMethod]
    public void AccessibilityToCode_ShouldMapAllCSharpAccessibilitiesCorrectly()
    {
        Assert.AreEqual("private", Accessibility.Private.ToCode());
        Assert.AreEqual("private protected", Accessibility.ProtectedAndInternal.ToCode());
        Assert.AreEqual("protected", Accessibility.Protected.ToCode());
        Assert.AreEqual("internal", Accessibility.Internal.ToCode());
        Assert.AreEqual("protected internal", Accessibility.ProtectedOrInternal.ToCode());
        Assert.AreEqual("public", Accessibility.Public.ToCode());
        Assert.AreEqual(string.Empty, Accessibility.NotApplicable.ToCode());
    }

    [TestMethod]
    public void GeneratorContext_ShouldIsolateDefaultAttributesAcrossContexts()
    {
        var ctxA = new GeneratorContext("GenA", "1.0.0.0");
        var ctxB = new GeneratorContext("GenB", "2.3.4.5");

        var field = new FieldGenerateInfo("int", "_value")
        {
            Accessibility = Accessibility.Private,
            Default = "1",
        };
        var method = new MethodGenerateInfo("int", "Get", "return 1;")
        {
            Accessibility = Accessibility.Public,
        };
        var obj = new ObjectGenerateInfo("Sample", ObjectGenerateType.PartialClass)
        {
            Accessibility = Accessibility.Public,
        };
        obj.Members.Add(field);
        obj.Members.Add(method);

        var codeA = obj.ToString(ctxA);
        var codeB = obj.ToString(ctxB);
        ctxA.DebuggerBrowsableNeverAttribute.RawText = "[Changed]";
        ctxA.DefaultObjectAttributes[0].RawText = "[Changed]";
        var attribute = ctxA.DefaultFieldAttributes[0];
        attribute.TypeName = "Changed";
        attribute.Arguments = ["1"];
        Assert.AreEqual(codeA, obj.ToString(ctxA));
        Assert.AreEqual(codeB, obj.ToString(ctxB));

        StringAssert.Contains(codeA, "GeneratedCode(\"GenA\", \"1.0.0.0\")");
        StringAssert.Contains(codeA, "DebuggerBrowsableState.Never");
        Assert.IsFalse(codeA.Contains("GenB", StringComparison.Ordinal));

        StringAssert.Contains(codeB, "GeneratedCode(\"GenB\", \"2.3.4.5\")");
        Assert.IsFalse(codeB.Contains("GenA", StringComparison.Ordinal));

        // 不传上下文时默认不输出任何全局隐式特性
        var codeNone = obj.ToString();
        Assert.IsFalse(codeNone.Contains("GeneratedCode", StringComparison.Ordinal));
    }

    [TestMethod]
    public void ConstructorGenerateInfo_ShouldNotEmitExtraSpaceAndShouldSupportInitializer()
    {
        var ctor = new ConstructorGenerateInfo(
            "Sample",
            new ParameterGenerateInfo("int", "x"),
            new ParameterGenerateInfo("string", "y")
        )
        {
            Accessibility = Accessibility.Public,
            Initializer = "base(x)",
            Contents = ["_y = y;"],
        };

        var code = ctor.ToString();
        StringAssert.Contains(code, "public Sample(int x, string y) : base(x)");
        Assert.IsFalse(code.Contains("public  Sample", StringComparison.Ordinal));

        var noAccessCtor = new ConstructorGenerateInfo("Sample");
        var noAccessCode = noAccessCtor.ToString();
        StringAssert.Contains(noAccessCode, "Sample()");
        Assert.IsFalse(noAccessCode.Contains(" Sample()", StringComparison.Ordinal));
    }

    [TestMethod]
    public void PropertyGenerateInfo_ExpressionAndBlockAccessors_ShouldCompile()
    {
        var exprProp = new PropertyGenerateInfo("int", "DoubleValue", new("=> 21 * 2;"))
        {
            Accessibility = Accessibility.Public,
        };
        Assert.AreEqual(42, TestHelper.PropertyCompilation<int>(exprProp));
        StringAssert.Contains(exprProp.ToString(), "get => 21 * 2;");

        var blockProp = new PropertyGenerateInfo("int", "BlockValue", new("{ return 99; }"))
        {
            Accessibility = Accessibility.Public,
        };
        Assert.AreEqual(99, TestHelper.PropertyCompilation<int>(blockProp));
    }

    [TestMethod]
    public void AttributeParamDictionary_ShouldHandleCtorNamedArraysNonArrayAndIncompleteSyntaxSafely()
    {
        const string source = """
            using System;

            namespace Demo;

            public enum SampleMode { None = 0, Fast = 2 }

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class DemoAttribute : Attribute
            {
                public DemoAttribute(string name, int count) { }
                public string? Optional { get; set; }
                public int[] Numbers { get; set; } = [];
                public SampleMode Mode { get; set; }
            }

            [Demo("hello", 7, Optional = "opt", Numbers = [1, 2, 3], Mode = SampleMode.Fast)]
            public class ValidTarget { }

            // 刻意不完整的语法: 构造参数缺失且包含未解析符号
            [Demo("onlyOne")]
            public class IncompleteTarget { }

            [UnknownMissingAttribute]
            public class UnknownAttrTarget { }
            """;

        var compilation = TestHelper.CreateCompilation("AttrTest", source);

        var validType = compilation.GetTypeByMetadataName("Demo.ValidTarget")!;
        var validAttr = validType.GetFirstAttribute("Demo.DemoAttribute");
        Assert.IsNotNull(validAttr);

        var info = validAttr.GetInfo()!;
        Assert.AreEqual("hello", info.GetParam<string>("name"));
        Assert.AreEqual(7, info.GetParam<int>("count"));
        Assert.AreEqual("opt", info.GetParamOrDefault("Optional", "fallback"));
        Assert.AreEqual("fallback", info.GetParamOrDefault("Missing", "fallback"));
        Assert.AreEqual(SampleModeCheck.Fast, info.GetParam<SampleModeCheck>("Mode"));

        Assert.IsTrue(info.TryGetParams<int>("Numbers", out var numbers));
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, numbers);

        // 对非数组参数调用 TryGetParams 不应抛出 NullReferenceException
        Assert.IsFalse(info.TryGetParams<string>("name", out var nonArray));
        Assert.IsEmpty(nonArray);
        Assert.IsNull(info.GetParams<string>("name"));

        // 对数组参数调用 TryGetParam 应返回 false
        Assert.IsFalse(info.TryGetParam<int>("Numbers", out _));

        // 构造参数与方法签名不匹配时不应抛出 IndexOutOfRangeException
        var incompleteType = compilation.GetTypeByMetadataName("Demo.IncompleteTarget")!;
        var incompleteAttr = incompleteType.GetAttributes().First();
        var incompleteInfo = incompleteAttr.GetInfo()!;
        Assert.AreEqual(0, incompleteInfo.Count);

        // 未知特性 (AttributeClass 可能为错误符号) 不应抛异常
        var unknownType = compilation.GetTypeByMetadataName("Demo.UnknownAttrTarget")!;
        Assert.IsFalse(unknownType.HasAttribute("Demo.DemoAttribute"));
    }

    [TestMethod]
    public void IPropertySymbolExtensions_GetGetMethodContent_ShouldHandleExpressionBlockAndMetadataProperty()
    {
        const string source = """
            namespace Demo;
            public class Holder
            {
                private readonly string _v = "x";
                public string Expr => _v;
                public string Block
                {
                    get { return _v; }
                }
                public string AutoProp { get; } = "a";
            }
            """;

        var compilation = TestHelper.CreateCompilation("PropTest", source);
        var holder = compilation.GetTypeByMetadataName("Demo.Holder")!;

        var exprProp = holder.FindMember<IPropertySymbol>("Expr")!;
        Assert.IsTrue(exprProp.TryGetGetMethodContent(out var exprBody));
        StringAssert.Contains(exprBody, "return");
        StringAssert.Contains(exprBody, "_v;");

        var blockProp = holder.FindMember<IPropertySymbol>("Block")!;
        Assert.IsTrue(blockProp.TryGetGetMethodContent(out var blockBody));
        StringAssert.Contains(blockBody, "return _v;");

        var autoProp = holder.FindMember<IPropertySymbol>("AutoProp")!;
        Assert.IsFalse(autoProp.TryGetGetMethodContent(out _));

        // 来自元数据引用的属性没有 DeclaringSyntaxReferences, 应安全返回 null
        var stringLength = compilation
            .GetSpecialType(SpecialType.System_String)
            .FindMember<IPropertySymbol>("Length")!;
        Assert.IsNull(stringLength.GetGetMethodContent());
    }

    [TestMethod]
    public void TypeExtensions_GetFullName_ShouldHandleClosedGenericAndGlobalTypes()
    {
        Assert.AreEqual(
            "System.Collections.Generic.List<System.Int32>",
            typeof(List<int>).GetFullName()
        );
        Assert.AreEqual(
            "global::System.Collections.Generic.Dictionary<TKey, TValue>",
            typeof(Dictionary<,>).GetGlobalFullName()
        );
    }

    [TestMethod]
    public void EscapeStringLiteral_ShouldRoundTripGeneratorInput()
    {
        const string value = "a\u0085\u2028\u2029\"\\\\u2028\r\n\0";
        var literal = GeneratorHelper.EscapeStringLiteral(value);
        Assert.AreEqual(
            value,
            TestHelper.MethodCompilation<string>(
                new MethodGenerateInfo("string", "Read", $"return \"{literal}\";")
            )
        );
        var source =
            $"using HKW.SourceGenerator; [SourceGeneratorTest(\"{literal}\")] partial class Sample {{}}";
        var reference = MetadataReference.CreateFromFile(
            typeof(HKW.SourceGenerator.SourceGeneratorTestAttribute).Assembly.Location
        );
        var result = TestHelper.RunGenerator<HKW.SourceGenerator.Generator>(
            [source],
            additionalReferences: [reference]
        );
        result.ThrowIfErrors();
        using var scope = TestHelper.CompileAndLoadCollectible(
            "LiteralProbe",
            source + "\n" + result.GetGeneratedSources().Values.Single(),
            [reference]
        );
        var type = scope.Assembly.GetType("Sample", throwOnError: true)!;
        Assert.AreEqual(
            value + ":0",
            type.GetProperty("GeneratedSummary")!.GetValue(Activator.CreateInstance(type))
        );
    }

    [TestMethod]
    public void GeneratorContextAndHelper_ShouldSupportAssemblyEscapingAndInstanceOverrides()
    {
        var fromType = GeneratorContext.ForType<SourceGeneratorUtilsTests>();
        StringAssert.Contains(
            fromType.GeneratedCodeAttributeName,
            "HKW.SourceGeneratorUtils.Tests"
        );

        var escaped = new GeneratorContext("Gen\"A\\B", null);
        Assert.AreEqual("0.0.0.0", escaped.ToolVersion);
        StringAssert.Contains(
            escaped.GeneratedCodeAttributeName,
            "GeneratedCode(\"Gen\\\"A\\\\B\", \"0.0.0.0\")"
        );

        var field = new FieldGenerateInfo("int", "_x")
        {
            DefaultAttributes = [new AttributeGenerateInfo("global::System.NonSerialized")],
        };
        var withOverride = field.ToString(fromType);
        StringAssert.Contains(withOverride, "[global::System.NonSerialized]");
        Assert.IsFalse(withOverride.Contains("GeneratedCode", StringComparison.Ordinal));

        field.AddDefaultAttributes = false;
        Assert.IsFalse(
            field.ToString(fromType).Contains("NonSerialized", StringComparison.Ordinal)
        );
    }

    [TestMethod]
    public void AttributeParamDictionary_ShouldSupportReadOnlyCaseInsensitiveAndTypeofAndNestedAttr()
    {
        const string source = """
            using System;

            namespace Demo;

            public class OuterHost
            {
                [AttributeUsage(AttributeTargets.Class)]
                public sealed class NestedAttrAttribute : Attribute
                {
                    public NestedAttrAttribute(Type targetType, string? label, params int[] values) { }
                    public object?[]? Boxed { get; set; }
                }
            }

            [OuterHost.NestedAttr(typeof(string), null, 4, 5, Boxed = new object?[] { "a", null, 7 })]
            public class TargetClass { }
            """;

        var compilation = TestHelper.CreateCompilation("AttrReadOnlyTest", source);
        var target = compilation.GetTypeByMetadataName("Demo.TargetClass")!;

        // 兼容 CLR 嵌套类型名 (+) 与 C# 名称 (.)
        var attr = target.GetFirstAttribute("Demo.OuterHost+NestedAttrAttribute");
        Assert.IsNotNull(attr);

        var info = attr.GetInfo(StringComparer.OrdinalIgnoreCase)!;
        Assert.IsInstanceOfType<IReadOnlyDictionary<string, AttributeParam>>(info);
        Assert.IsTrue(info.TryGetParam<ITypeSymbol>("TARGETTYPE", out var typeSym));
        Assert.AreEqual(SpecialType.System_String, typeSym.SpecialType);

        Assert.IsTrue(info.TryGetParam<string?>("label", out var nullLabel));
        Assert.IsNull(nullLabel);

        Assert.IsTrue(info.TryGetParams<int>("VALUES", out var values));
        CollectionAssert.AreEqual(new[] { 4, 5 }, values);

        Assert.IsTrue(info.TryGetParams<object?>("boxed", out var boxed));
        Assert.AreEqual(3, boxed.Length);
        Assert.AreEqual("a", boxed[0]);
        Assert.IsNull(boxed[1]);
        Assert.AreEqual(7, boxed[2]);
    }

    [TestMethod]
    public void AttributeParamDictionary_ShouldHandleNullArraysNestedArraysAndEnumOverflow()
    {
        const string source = """
            using System;

            namespace Demo;

            public enum ByteMode : byte { Zero = 0, Max = 200 }

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class EdgeAttrAttribute : Attribute
            {
                public EdgeAttrAttribute(int[]? ctorArr) { }
                public int[]? NamedArr { get; set; }
                public object?[]? Nested { get; set; }
                public ByteMode Mode { get; set; }
                public ByteMode[]? Modes { get; set; }
                public int OverflowNumber { get; set; }
            }

            [EdgeAttr(
                null,
                NamedArr = null,
                Nested = new object?[] { new int[] { 1, 2 }, new int[] { 3 }, null },
                Mode = ByteMode.Max,
                Modes = new[] { ByteMode.Zero, ByteMode.Max },
                OverflowNumber = 999
            )]
            public class EdgeTarget { }
            """;

        var compilation = TestHelper.CreateCompilation("AttrEdgeTest", source);
        var target = compilation.GetTypeByMetadataName("Demo.EdgeTarget")!;
        var attr = target.GetFirstAttribute("Demo.EdgeAttrAttribute");
        Assert.IsNotNull(attr);

        var info = attr.GetInfo()!;

        // 显式 null 数组不得抛异常
        Assert.IsTrue(info["ctorArr"].IsNullArray);
        Assert.IsTrue(info["ctorArr"].IsArray);
        Assert.IsNull(info.GetParams<int>("ctorArr"));
        Assert.IsFalse(info.TryGetParams<int>("ctorArr", out var ctorArr));
        Assert.IsEmpty(ctorArr);

        Assert.IsTrue(info["NamedArr"].IsNullArray);
        Assert.IsNull(info.GetParams<int>("NamedArr"));
        Assert.IsFalse(info.TryGetParam<int[]>("NamedArr", out _));

        // 嵌套数组递归强类型转换
        Assert.IsTrue(info.TryGetParams<int[]?>("Nested", out var nested));
        Assert.AreEqual(3, nested.Length);
        CollectionAssert.AreEqual(new[] { 1, 2 }, nested[0]);
        CollectionAssert.AreEqual(new[] { 3 }, nested[1]);
        Assert.IsNull(nested[2]);

        // 枚举数组与溢出保护
        Assert.AreEqual(ByteModeCheck.Max, info.GetParam<ByteModeCheck>("Mode"));
        Assert.IsTrue(info.TryGetParams<ByteModeCheck>("Modes", out var modes));
        CollectionAssert.AreEqual(new[] { ByteModeCheck.Zero, ByteModeCheck.Max }, modes);
        Assert.IsFalse(info.TryGetParam<ByteModeCheck>("OverflowNumber", out _));
    }

    private enum SampleModeCheck
    {
        None = 0,
        Fast = 2,
    }

    private enum ByteModeCheck : byte
    {
        Zero = 0,
        Max = 200,
    }
}
