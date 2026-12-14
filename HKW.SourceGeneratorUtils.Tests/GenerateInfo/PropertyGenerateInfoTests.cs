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
        var code = property.ToString();
        StringAssert.Contains(code, "public abstract int Value");
        StringAssert.Contains(code, "get;");
        StringAssert.Contains(code, "protected init;");
        using var scope = TestHelper.CompileAndLoadCollectible(
            "AbstractAuto",
            $"abstract class Base {{ {property} }}"
        );
        var prop = scope.Assembly.GetType("Base")!.GetProperty("Value")!;
        Assert.IsNotNull(prop);
        var getter = prop.GetGetMethod(nonPublic: true)!;
        var initAccessor = prop.GetSetMethod(nonPublic: true)!;
        Assert.IsTrue(getter.IsAbstract);
        Assert.IsTrue(initAccessor.IsAbstract);
        Assert.IsTrue(getter.IsPublic);
        Assert.IsTrue(initAccessor.IsFamily);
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

        var abstractText = abstractProp.ToString();
        StringAssert.Contains(abstractText, "public abstract int Value");
        StringAssert.Contains(abstractText, "get;");
        var overrideText = overrideProp.ToString();
        StringAssert.Contains(overrideText, "public sealed override int Value");
        StringAssert.Contains(overrideText, "=> 123;");
        var requiredText = requiredProp.ToString();
        StringAssert.Contains(requiredText, "public required string Title");
        StringAssert.Contains(requiredText, "init;");

        var baseProperty = asm.GetType("BaseType")!.GetProperty("Value")!;
        Assert.IsTrue(baseProperty.GetMethod!.IsAbstract);
        Assert.IsNull(baseProperty.SetMethod);
        var overrideProperty = derived.GetProperty("Value")!;
        Assert.IsTrue(overrideProperty.GetMethod!.IsFinal);
        Assert.IsTrue(overrideProperty.GetMethod.IsVirtual);
        Assert.AreSame(baseProperty.GetMethod, overrideProperty.GetMethod.GetBaseDefinition());
        var requiredProperty = derived.GetProperty("Title")!;
        Assert.IsTrue(
            requiredProperty
                .GetCustomAttributes(inherit: false)
                .Any(attribute => attribute.GetType().Name == "RequiredMemberAttribute")
        );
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

    [TestMethod]
    public void DefaultInitializer_ShouldRequireAtLeastOneAutoImplementedAccessor()
    {
        static void AssertInvalid(PropertyGenerateInfo property, string expectedReason)
        {
            property.Accessibility = Accessibility.Public;
            using var output = new StringWriter();
            using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
            var error = Assert.Throws<InvalidOperationException>(() => property.WriteTo(writer));
            StringAssert.Contains(error.Message, "'" + property.Name + "'");
            StringAssert.Contains(error.Message, expectedReason);
            Assert.AreEqual(string.Empty, output.ToString());
        }

        AssertInvalid(
            new PropertyGenerateInfo(
                "int",
                "Value",
                PropertyGetMethodGenerateInfo.Block("return 1;")
            )
            {
                Default = "5",
            },
            "Default"
        );
        AssertInvalid(
            new PropertyGenerateInfo("int", "Value", PropertyGetMethodGenerateInfo.Expression("1"))
            {
                Default = "5",
            },
            "Default"
        );
        // 两个已定义访问器均为自定义实现时没有任何自动访问器 (CS8050), 仍拒绝
        AssertInvalid(
            new PropertyGenerateInfo("int", "Value", new("return 1;"))
            {
                SetMethod = PropertySetMethodGenerateInfo.Block("value = 0;"),
                Default = "5",
            },
            "Default"
        );
        AssertInvalid(
            new PropertyGenerateInfo("int", "Value")
            {
                SetMethod = PropertySetMethodGenerateInfo.Block("value = 0;"),
                Default = "5",
            },
            "Default"
        );

        // 正面: 至少一个已定义访问器为自动实现即符合 C# 规则, 混合访问器 + 初始化器可编译且行为正确
        var autoProp = new PropertyGenerateInfo(
            "int",
            "Value",
            PropertyGetMethodGenerateInfo.Auto()
        )
        {
            Accessibility = Accessibility.Public,
            SetMethod = PropertySetMethodGenerateInfo.Auto(),
            Default = "5",
        };
        Assert.AreEqual(5, TestHelper.PropertyCompilation<int>(autoProp));

        var autoInitProp = new PropertyGenerateInfo("int", "Value", new(";"))
        {
            Accessibility = Accessibility.Public,
            InitMethod = new(";"),
            Default = "5",
        };
        Assert.AreEqual(5, TestHelper.PropertyCompilation<int>(autoInitProp));

        // get 自动 + set 块体: { get; set { ... } } = 5
        var autoGetBlockSet = new PropertyGenerateInfo(
            "int",
            "Value",
            PropertyGetMethodGenerateInfo.Auto()
        )
        {
            Accessibility = Accessibility.Public,
            SetMethod = PropertySetMethodGenerateInfo.Block("value = 0;"),
            Default = "5",
        };
        StringAssert.Contains(autoGetBlockSet.ToString(), "get;");
        StringAssert.Contains(autoGetBlockSet.ToString(), "set");
        Assert.AreEqual(5, TestHelper.PropertyCompilation<int>(autoGetBlockSet));

        // get 块体 + set 自动: { get { return 1; } set; } = 5
        var blockGetAutoSet = new PropertyGenerateInfo("int", "Value", new("return 1;"))
        {
            Accessibility = Accessibility.Public,
            SetMethod = PropertySetMethodGenerateInfo.Auto(),
            Default = "5",
        };
        Assert.AreEqual(1, TestHelper.PropertyCompilation<int>(blockGetAutoSet));

        // get 自动 + init 块体: { get; init { ... } } = 5
        var autoGetBlockInit = new PropertyGenerateInfo(
            "int",
            "Value",
            PropertyGetMethodGenerateInfo.Auto()
        )
        {
            Accessibility = Accessibility.Public,
            InitMethod = PropertyInitMethodGenerateInfo.Block("System.GC.KeepAlive(value);"),
            Default = "5",
        };
        Assert.AreEqual(5, TestHelper.PropertyCompilation<int>(autoGetBlockInit));

        // 仅有 get 自动访问器: { get; } = 5
        var autoGetOnly = new PropertyGenerateInfo(
            "int",
            "Value",
            PropertyGetMethodGenerateInfo.Auto()
        )
        {
            Accessibility = Accessibility.Public,
            Default = "5",
        };
        Assert.AreEqual(5, TestHelper.PropertyCompilation<int>(autoGetOnly));
    }

    [TestMethod]
    public void RequiredProperty_ShouldValidateExpressionBodyAccessorsAndSetterAccessibility()
    {
        static void AssertInvalid(PropertyGenerateInfo property, string expectedReason)
        {
            property.Accessibility = Accessibility.Public;
            using var output = new StringWriter();
            using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
            var error = Assert.Throws<InvalidOperationException>(() => property.WriteTo(writer));
            StringAssert.Contains(error.Message, "'" + property.Name + "'");
            StringAssert.Contains(error.Message, expectedReason);
            Assert.AreEqual(string.Empty, output.ToString());
        }

        AssertInvalid(
            new PropertyGenerateInfo("int", "Value") { IsRequired = true, ExpressionBody = "1" },
            "ExpressionBody"
        );
        AssertInvalid(
            new PropertyGenerateInfo("int", "Value", PropertyGetMethodGenerateInfo.Auto())
            {
                IsRequired = true,
            },
            "SetMethod or InitMethod"
        );
        AssertInvalid(
            new PropertyGenerateInfo("int", "Value", new(";"))
            {
                IsRequired = true,
                SetMethod = new(";") { Accessibility = Accessibility.Private },
            },
            "less accessible"
        );
        AssertInvalid(
            new PropertyGenerateInfo("int", "Value", new(";"))
            {
                IsRequired = true,
                InitMethod = new(";") { Accessibility = Accessibility.Internal },
            },
            "less accessible"
        );

        var requiredSet = new PropertyGenerateInfo("int", "RequiredSet", new(";"))
        {
            Accessibility = Accessibility.Public,
            IsRequired = true,
            SetMethod = new(";"),
        };
        var requiredInit = new PropertyGenerateInfo("int", "RequiredInit", new(";"))
        {
            Accessibility = Accessibility.Public,
            IsRequired = true,
            InitMethod = new(";"),
        };
        var source = $$"""
            public class Holder
            {
                {{requiredSet}}
                {{requiredInit}}
            }
            """;
        StringAssert.Contains(source, "public required int RequiredSet");
        StringAssert.Contains(source, "public required int RequiredInit");
        var compilation = TestHelper.CreateCompilation("RequiredProperties", source);
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }

    [TestMethod]
    public void AccessorAccessibility_ShouldValidateBothAccessorsAndRestrictionOrder()
    {
        static void AssertInvalid(PropertyGenerateInfo property, string expectedReason)
        {
            using var output = new StringWriter();
            using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
            var error = Assert.Throws<InvalidOperationException>(() => property.WriteTo(writer));
            StringAssert.Contains(error.Message, "'" + property.Name + "'");
            StringAssert.Contains(error.Message, expectedReason);
            Assert.AreEqual(string.Empty, output.ToString());
        }

        // private 属性 + public set (CS0273)
        AssertInvalid(
            new PropertyGenerateInfo("int", "Value", new(";"))
            {
                Accessibility = Accessibility.Private,
                SetMethod = new(";") { Accessibility = Accessibility.Public },
            },
            "more restrictive"
        );
        // 仅 getter 带访问器修饰符 (CS0276)
        var singleGetter = new PropertyGenerateInfo("int", "Value", new(";"))
        {
            Accessibility = Accessibility.Public,
        };
        singleGetter.GetMethod!.Accessibility = Accessibility.Protected;
        AssertInvalid(singleGetter, "both get and set/init accessors");
        // internal 属性 + protected setter 可访问域不可比较 (CS0273)
        AssertInvalid(
            new PropertyGenerateInfo("int", "Value", new(";"))
            {
                Accessibility = Accessibility.Internal,
                SetMethod = new(";") { Accessibility = Accessibility.Protected },
            },
            "more restrictive"
        );
        // 两个访问器同时指定可访问性 (CS0274)
        var bothExplicit = new PropertyGenerateInfo("int", "Value", new(";"))
        {
            Accessibility = Accessibility.Public,
            SetMethod = new(";"),
        };
        bothExplicit.GetMethod!.Accessibility = Accessibility.Internal;
        bothExplicit.SetMethod!.Accessibility = Accessibility.Private;
        AssertInvalid(bothExplicit, "both accessors");
        // 显式 private 属性 + private setter (CS0273)
        AssertInvalid(
            new PropertyGenerateInfo("int", "Value", new(";"))
            {
                Accessibility = Accessibility.Private,
                SetMethod = new(";") { Accessibility = Accessibility.Private },
            },
            "more restrictive"
        );

        // 属性未设置 Accessibility (NotApplicable) 时不假定为 private: 跳过严格比较交由编译器或宿主判断,
        // 接口默认 public 属性的 protected/internal set 与 protected init 为合法组合 (NEW-CORE-04)
        var interfaceDefaults = new[]
        {
            new PropertyGenerateInfo("int", "P", PropertyGetMethodGenerateInfo.Auto())
            {
                SetMethod = new(";") { Accessibility = Accessibility.Protected },
            },
            new PropertyGenerateInfo("int", "Q", PropertyGetMethodGenerateInfo.Auto())
            {
                SetMethod = new(";") { Accessibility = Accessibility.Internal },
            },
            new PropertyGenerateInfo("int", "R", PropertyGetMethodGenerateInfo.Auto())
            {
                InitMethod = new(";") { Accessibility = Accessibility.Protected },
            },
        };
        var interfaceSource =
            "public interface I\n{\n"
            + string.Join("\n", interfaceDefaults.Select(property => property.ToString()))
            + "\n}\n";
        StringAssert.Contains(interfaceSource, "int P");
        StringAssert.Contains(interfaceSource, "protected set;");
        StringAssert.Contains(interfaceSource, "internal set;");
        StringAssert.Contains(interfaceSource, "protected init;");
        var interfaceCompilation = TestHelper.CreateCompilation(
            "InterfaceDefaultAccessibility",
            interfaceSource
        );
        var interfaceErrors = interfaceCompilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(
            0,
            interfaceErrors.Length,
            string.Join("; ", interfaceErrors.Select(e => e.GetMessage()))
        );

        // 单访问器修饰符限制 (CS0276) 在属性未设置 Accessibility 时仍然生效
        var singleGetterImplicit = new PropertyGenerateInfo("int", "Value", new(";"));
        singleGetterImplicit.GetMethod!.Accessibility = Accessibility.Protected;
        AssertInvalid(singleGetterImplicit, "both get and set/init accessors");

        // NotApplicable 属性 + private setter 不再由库拒绝, 交由编译器在隐式 private 属性场景报 CS0273
        var implicitPrivate = new PropertyGenerateInfo("int", "Value", new(";"))
        {
            SetMethod = new(";") { Accessibility = Accessibility.Private },
        };
        var implicitPrivateSource =
            "public class ImplicitPrivateHost\n{\n" + implicitPrivate + "\n}\n";
        var implicitPrivateCompilation = TestHelper.CreateCompilation(
            "ImplicitPrivateAccessor",
            implicitPrivateSource
        );
        Assert.IsTrue(
            implicitPrivateCompilation.GetDiagnostics().Any(d => d.Id == "CS0273"),
            string.Join("; ", implicitPrivateCompilation.GetDiagnostics().Select(d => d.ToString()))
        );

        // 正面: 访问器严格更受限; protected/internal 组合按可访问域偏序判断
        var validProperties = new List<PropertyGenerateInfo>
        {
            new("int", "PublicPrivateSet", new(";"))
            {
                Accessibility = Accessibility.Public,
                SetMethod = new(";") { Accessibility = Accessibility.Private },
            },
            new("int", "InternalPrivateSet", new(";"))
            {
                Accessibility = Accessibility.Internal,
                SetMethod = new(";") { Accessibility = Accessibility.Private },
            },
            new("int", "PublicProtectedSet", new(";"))
            {
                Accessibility = Accessibility.Public,
                SetMethod = new(";") { Accessibility = Accessibility.Protected },
            },
            new("int", "ProtectedInternalInternalSet", new(";"))
            {
                Accessibility = Accessibility.ProtectedOrInternal,
                SetMethod = new(";") { Accessibility = Accessibility.Internal },
            },
            new("int", "ProtectedInternalProtectedSet", new(";"))
            {
                Accessibility = Accessibility.ProtectedOrInternal,
                SetMethod = new(";") { Accessibility = Accessibility.Protected },
            },
        };
        // C# 允许 public 属性的 getter 使用更受限的 internal 修饰符 (访问器可访问域严格更小)
        var internalGetter = new PropertyGenerateInfo(
            "int",
            "PublicInternalGetter",
            PropertyGetMethodGenerateInfo.Auto()
        )
        {
            Accessibility = Accessibility.Public,
            SetMethod = PropertySetMethodGenerateInfo.Auto(),
        };
        internalGetter.GetMethod!.Accessibility = Accessibility.Internal;
        validProperties.Add(internalGetter);

        var source =
            "public class Holder\n{\n"
            + string.Join("\n", validProperties.Select(property => property.ToString()))
            + "\n}\n";
        var compilation = TestHelper.CreateCompilation("AccessorAccessibility", source);
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }

    [TestMethod]
    public void RequiredProperty_PrivateVisibility_ShouldRecordCs9032ModelLimitation()
    {
        // 模型没有所属类型可访问性信息, 对 required + private 不新增抛错 (NEW-CORE-07 记录既有模型限制)
        var privateRequired = new PropertyGenerateInfo(
            "int",
            "P",
            PropertyGetMethodGenerateInfo.Auto()
        )
        {
            Accessibility = Accessibility.Private,
            SetMethod = PropertySetMethodGenerateInfo.Auto(),
            IsRequired = true,
        };
        var generated = privateRequired.ToString();
        StringAssert.Contains(generated, "private required int P");

        // 放入 public/internal 包含类型时编译器报 CS9032: required 成员可见性不得低于包含类型
        foreach (var host in new[] { "public class PublicHost", "internal class InternalHost" })
        {
            var source = host + "\n{\n    " + generated + "\n}\n";
            var compilation = TestHelper.CreateCompilation("RequiredVisibility", source);
            var diagnostics = compilation.GetDiagnostics();
            Assert.IsTrue(
                diagnostics.Any(d => d.Id == "CS9032" && d.Severity == DiagnosticSeverity.Error),
                string.Join("; ", diagnostics.Select(d => d.ToString()))
            );
        }
    }

    [TestMethod]
    public void PropertyGenerateInfo_NewWithOverride_ShouldFail_AndNewPropertyShouldCompile()
    {
        var invalid = new PropertyGenerateInfo("int", "Value", new(";"))
        {
            Accessibility = Accessibility.Public,
            IsNew = true,
            GenerateType = PropertyGenerateType.Override,
        };
        using var output = new StringWriter();
        using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
        var error = Assert.Throws<InvalidOperationException>(() => invalid.WriteTo(writer));
        Assert.AreEqual("Property 'Value' cannot be both new and override.", error.Message);
        Assert.AreEqual(string.Empty, output.ToString());

        var newProperty = new PropertyGenerateInfo("int", "Value", new(";"))
        {
            Accessibility = Accessibility.Public,
            IsNew = true,
        };
        var source =
            "public class BaseType { public int Value { get; } }\n"
            + "public class DerivedType : BaseType\n{\n    "
            + newProperty.ToString()
            + "\n}\n";
        StringAssert.Contains(newProperty.ToString(), "public new int Value");
        var compilation = TestHelper.CreateCompilation("NewProperty", source);
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }
}
#pragma warning restore S6562
