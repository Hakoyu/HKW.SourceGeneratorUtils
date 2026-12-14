using System.Reflection;
using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtilsTest;

#pragma warning disable S6562
[TestClass]
public sealed class PropertyGenerateInfoTests
{
    [TestMethod]
    public void ExpressionProperty_ShouldRejectConflictingAccessorsBeforeWriting()
    {
        PropertyGenerateInfo[] invalid =
        [
            new("int", "Value") { SetMethod = new() },
            new("int", "Value") { InitMethod = new() },
            new("int", "Value", new("return 2;")),
            new("int", "Value", PropertyGetMethodGenerateInfo.Expression("2")),
            new("int", "Value", PropertyGetMethodGenerateInfo.Block("")),
            new("int", "Value", new() { Accessibility = Accessibility.Private }),
            new(
                "int",
                "Value",
                new() { Attributes = [new AttributeGenerateInfo("System.Obsolete")] }
            ),
        ];
        using var output = new StringWriter();
        using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
        foreach (var property in invalid)
        {
            property.ExpressionBody = "1";
            var error = Assert.Throws<InvalidOperationException>(() => property.WriteTo(writer));
            Assert.AreEqual(
                "Property 'Value' cannot combine ExpressionBody with a custom getter, setter, or init accessor.",
                error.Message
            );
            Assert.AreEqual(string.Empty, output.ToString());
        }
        foreach (
            var getter in new[]
            {
                new PropertyGetMethodGenerateInfo(),
                PropertyGetMethodGenerateInfo.Auto(),
            }
        )
        {
            var property = new PropertyGenerateInfo("int", "Value", getter)
            {
                ExpressionBody = "1",
                Accessibility = Accessibility.Public,
            };
            Assert.AreEqual(1, TestHelper.PropertyCompilation<int>(property));
        }
    }

    [TestMethod]
    public void AbstractPropertiesWithImplementations_ShouldFailBeforeWriting()
    {
        PropertyGenerateInfo[] invalid =
        [
            new("int", "Value") { ExpressionBody = "1" },
            new("int", "Value", new("return 1;")),
            new("int", "Value", PropertyGetMethodGenerateInfo.Expression("1")),
            new("int", "Value", new()) { SetMethod = PropertySetMethodGenerateInfo.Block("") },
            new("int", "Value", new()) { InitMethod = new("=> Store(value)") },
            new("int", "Value", new()) { Default = "1" },
        ];
        using var output = new StringWriter();
        using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
        foreach (var property in invalid)
        {
            property.GenerateType = PropertyGenerateType.Abstract;
            property.Accessibility = Accessibility.Public;
            Assert.Throws<InvalidOperationException>(() => property.WriteTo(writer));
            Assert.AreEqual(string.Empty, output.ToString());
        }
    }

    [TestMethod]
    public void AbstractAutoAccessors_ShouldCompileWithRestrictedAccessibility()
    {
        var property = new PropertyGenerateInfo("int", "Value", new(" "))
        {
            GenerateType = PropertyGenerateType.Abstract,
            Accessibility = Accessibility.Public,
            InitMethod = new(";", PropertyAccessorBodyKind.Auto)
            {
                Accessibility = Accessibility.Protected,
            },
        };
        TestHelper.CompileAndLoad("AbstractAuto", $"abstract class Base {{ {property} }}");
    }

    [TestMethod]
    public void AutoPropertyWithDefaultValue()
    {
        var propertyInfo = new PropertyGenerateInfo("int", "Count", new(";"))
        {
            Accessibility = Accessibility.Public,
            SetMethod = new(";"),
            Default = "7",
        };

        var result = TestHelper.PropertyCompilation<int>(propertyInfo);

        Assert.AreEqual(7, result);
    }

    [TestMethod]
    public void PropertyWithPrivateSetter()
    {
        var propertyInfo = new PropertyGenerateInfo("int", "Count", new(";"))
        {
            Accessibility = Accessibility.Public,
            SetMethod = new(";") { Accessibility = Accessibility.Private },
        };

        var result = TestHelper.PropertyCompilation<int>(propertyInfo, 42);

        Assert.AreEqual(42, result);
    }

    [TestMethod]
    public void ReferenceTypeProperty()
    {
        var propertyInfo = new PropertyGenerateInfo(
            "System.Collections.Generic.List<int>",
            "Values",
            new(";")
        )
        {
            Accessibility = Accessibility.Internal,
            SetMethod = new(";"),
            Default = "new System.Collections.Generic.List<int> { 1, 2, 3 }",
        };

        var result = TestHelper.PropertyCompilation<List<int>>(propertyInfo);

        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, result);
    }

    [TestMethod]
    public void IsStatic()
    {
        var propertyInfo = new PropertyGenerateInfo("int", "Value", new())
        {
            Accessibility = Accessibility.Internal,
            Default = "6",
            IsStatic = true,
        };

        var result = TestHelper.PropertyCompilation<int>(propertyInfo);

        Assert.AreEqual(6, result);
    }

    [TestMethod]
    public void InitAccessorAndExpressionBodiedAndRawStatements_ShouldCompile()
    {
        var initProp = new PropertyGenerateInfo("int", "Id", new(";"))
        {
            Accessibility = Accessibility.Public,
            InitMethod = new(";"),
            Default = "5",
        };
        Assert.AreEqual(5, TestHelper.PropertyCompilation<int>(initProp));
        StringAssert.Contains(initProp.ToString(), "init;");

        var exprBodied = new PropertyGenerateInfo("int", "Answer")
        {
            Accessibility = Accessibility.Public,
            ExpressionBody = "40 + 2",
        };
        Assert.AreEqual(42, TestHelper.PropertyCompilation<int>(exprBodied));
        StringAssert.Contains(exprBodied.ToString(), "public int Answer => 40 + 2;");

        // 传入不带大括号的语句体时应自动包裹 { }
        var rawStmtProp = new PropertyGenerateInfo(
            "int",
            "Computed",
            new("var a = 10;\nreturn a + 5;")
        )
        {
            Accessibility = Accessibility.Public,
        };
        Assert.AreEqual(15, TestHelper.PropertyCompilation<int>(rawStmtProp));

        // 仅 set 属性
        var setOnly = new PropertyGenerateInfo("int", "Sink")
        {
            Accessibility = Accessibility.Public,
            SetMethod = new("_ = value;"),
        };
        var setOnlySource = $$"""
            public class Holder
            {
                {{setOnly}}
            }
            """;
        var asm = TestHelper.CompileAndLoad("SetOnlyProp", setOnlySource);
        var prop = asm.GetType("Holder")!.GetProperty("Sink")!;
        TestHelper.GenerateInfoCheck(setOnly, prop);
    }

    [TestMethod]
    public void VirtualOverrideAbstractAndRequiredModifiers_ShouldEmitValidCSharp()
    {
        var abstractProp = new PropertyGenerateInfo("int", "Value", new(";"))
        {
            Accessibility = Accessibility.Public,
            GenerateType = PropertyGenerateType.Abstract,
        };
        var overrideProp = new PropertyGenerateInfo("int", "Value", new("=> 123;"))
        {
            Accessibility = Accessibility.Public,
            GenerateType = PropertyGenerateType.Override,
            IsSealed = true,
        };
        var requiredProp = new PropertyGenerateInfo("string", "Title", new(";"))
        {
            Accessibility = Accessibility.Public,
            IsRequired = true,
            InitMethod = new(";"),
        };

        var source = $$"""
            public abstract class BaseType
            {
                {{abstractProp}}
            }

            public class DerivedType : BaseType
            {
                {{overrideProp}}
                {{requiredProp}}
            }
            """;

        var asm = TestHelper.CompileAndLoad("PropertyModifiers", source);
        var derived = asm.GetType("DerivedType")!;
        Assert.IsNotNull(derived.GetProperty("Value"));
        Assert.IsNotNull(derived.GetProperty("Title"));
    }

    [TestMethod]
    public void PartialProperty()
    {
        var propertyInfo = new PropertyGenerateInfo("int", "Count", new(";"))
        {
            Accessibility = Accessibility.Public,
            GenerateType = PropertyGenerateType.Partial,
            SetMethod = new(";"),
        };

        var source = $$"""
            public partial class Program
            {
                {{propertyInfo}}
            }

            public partial class Program
            {
                private int _count;

                public partial int Count
                {
                    get => _count;
                    set => _count = value;
                }
            }
            """;

        var assembly = TestHelper.CompileAndLoad(nameof(PartialProperty), source);
        var typeInfo = assembly.GetType("Program")!;
        var property = typeInfo.GetProperty("Count")!;
        var field = typeInfo.GetField("_count", BindingFlags.Instance | BindingFlags.NonPublic)!;

        TestHelper.GenerateInfoCheck(propertyInfo, property);

        var obj = assembly.CreateInstance(typeInfo.FullName!);
        property.SetValue(obj, 7);
        var result = (int)property.GetValue(obj)!;
        Assert.AreEqual(7, result);
        field.SetValue(obj, 8);
        result = (int)property.GetValue(obj)!;
        Assert.AreEqual(8, result);
    }

    [TestMethod]
    public void PropertyGenerateInfo_EdgeCasesAndBodyKindFactories_ShouldWork()
    {
        // 空内容应视为自动属性 get;
        var emptyContent = new PropertyGenerateInfo("int", "AutoEmpty", new(""))
        {
            Accessibility = Accessibility.Public,
            Default = "11",
        };
        Assert.AreEqual(11, TestHelper.PropertyCompilation<int>(emptyContent));
        StringAssert.Contains(emptyContent.ToString(), "get;");

        // 两个连续块体 "{ var x = 1; } { return 2; }" 不应误判为已包裹单个块
        var multiBlock = new PropertyGenerateInfo(
            "int",
            "MultiBlock",
            new("{ var a = 1; }\n{ return 2; }")
        )
        {
            Accessibility = Accessibility.Public,
        };
        Assert.AreEqual(2, TestHelper.PropertyCompilation<int>(multiBlock));

        // 显式工厂方法
        var factoryProp = new PropertyGenerateInfo(
            "int",
            "FactoryProp",
            PropertyGetMethodGenerateInfo.Expression("10 + 5")
        )
        {
            Accessibility = Accessibility.Public,
        };
        Assert.AreEqual(15, TestHelper.PropertyCompilation<int>(factoryProp));

        // 无访问器且无表达式体应抛出 InvalidOperationException
        var invalidProp = new PropertyGenerateInfo("int", "Empty");
        Assert.Throws<InvalidOperationException>(() => invalidProp.ToString());

        // 嵌套可空引用类型泛型 (List<string?>) 走 GenerateInfoCheck 应通过
        var nullableListProp = new PropertyGenerateInfo(
            "System.Collections.Generic.List<string?>?",
            "Items",
            PropertyGetMethodGenerateInfo.Auto()
        )
        {
            Accessibility = Accessibility.Public,
            Default = "new System.Collections.Generic.List<string?> { \"a\", null }",
        };
        var items = TestHelper.PropertyCompilation<List<string?>?>(nullableListProp);
        Assert.IsNotNull(items);
        Assert.AreEqual(2, items.Count);

        // 逐字字符串与原始字符串内包含转义/花括号时, 单个包裹块体应正确识别而不重复包裹
        var verbatimBlockProp = new PropertyGenerateInfo(
            "string",
            "Verbatim",
            new("{ return @\"a\\\"\"b } { c\"; }")
        )
        {
            Accessibility = Accessibility.Public,
        };
        Assert.AreEqual("a\\\"b } { c", TestHelper.PropertyCompilation<string>(verbatimBlockProp));

        var rawStringBlockProp = new PropertyGenerateInfo(
            "string",
            "RawStr",
            new("{ return \"\"\"a } { \"\"b\"\"\"; }")
        )
        {
            Accessibility = Accessibility.Public,
        };
        Assert.AreEqual("a } { \"\"b", TestHelper.PropertyCompilation<string>(rawStringBlockProp));

        // 原始内插字符串插值洞内包含对象初始化器 { ... } 与注释
        var rawInterpolatedProp = new PropertyGenerateInfo(
            "string",
            "RawInterpolated",
            new("{ return $$\"\"\"x={{ new int[] { 1, 2 }.Length }} }\"\"\"; }")
        )
        {
            Accessibility = Accessibility.Public,
        };
        Assert.AreEqual("x=2 }", TestHelper.PropertyCompilation<string>(rawInterpolatedProp));

        // 锯齿数组与嵌套可空引用注解 (含 nint 类型反射校验)
        var jaggedProp = new PropertyGenerateInfo("int[][,]", "Jagged", new(";"))
        {
            Accessibility = Accessibility.Public,
            Default = "new int[1][,]",
        };
        Assert.IsNotNull(TestHelper.PropertyCompilation<int[][,]>(jaggedProp));

        var nullableJaggedProp = new PropertyGenerateInfo(
            "string?[][,]?",
            "NullableJagged",
            new(";")
        )
        {
            Accessibility = Accessibility.Public,
            Default = "new string?[1][,]",
        };
        Assert.IsNotNull(TestHelper.PropertyCompilation<string?[][,]?>(nullableJaggedProp));

        var nullableJaggedProp2 = new PropertyGenerateInfo(
            "string?[,][]?",
            "NullableJagged2",
            new(";")
        )
        {
            Accessibility = Accessibility.Public,
            Default = "new string?[1, 1][]",
        };
        Assert.IsNotNull(TestHelper.PropertyCompilation<string?[,][]?>(nullableJaggedProp2));

        // 验证多维锯齿数组每层均带 '?' 时 TypeNameEquals 正确剥离
        Assert.IsTrue(TestHelper.TypeNameEquals("string?[]?[,]?", typeof(string[][,])));
        Assert.IsTrue(TestHelper.TypeNameEquals("string?[,]?[]?", typeof(string[,][])));

        var nintProp = new PropertyGenerateInfo("nint", "NativeVal", new(";"))
        {
            Accessibility = Accessibility.Public,
            Default = "12",
        };
        Assert.AreEqual((nint)12, TestHelper.PropertyCompilation<nint>(nintProp));

        // 非法修饰符/访问器组合应抛出异常
        Assert.Throws<InvalidOperationException>(() =>
            new PropertyGenerateInfo("int", "BothSetInit", new(";"))
            {
                SetMethod = new(";"),
                InitMethod = new(";"),
            }.ToString()
        );
        Assert.Throws<InvalidOperationException>(() =>
            new PropertyGenerateInfo("int", "ExprWithDefault")
            {
                ExpressionBody = "1",
                Default = "2",
            }.ToString()
        );
        Assert.Throws<InvalidOperationException>(() =>
            new PropertyGenerateInfo("int", "StaticRequired", new(";"))
            {
                IsStatic = true,
                IsRequired = true,
            }.ToString()
        );
    }
}
#pragma warning restore S6562
