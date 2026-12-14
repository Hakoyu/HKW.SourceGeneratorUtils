using System.Reflection;
using System.Threading.Tasks;
using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace HKW.SourceGeneratorUtilsTest;

[TestClass]
public sealed class TestingLibraryHelperTests
{
    [TestMethod]
    public void MethodCompilation_ShouldAwaitAsyncMethodsAndUnwrapExceptions()
    {
        var taskString = new MethodGenerateInfo(
            "System.Threading.Tasks.Task<string>",
            "GetAsync",
            "await System.Threading.Tasks.Task.Yield();\nreturn \"ok\";"
        )
        {
            Accessibility = Accessibility.Public,
            IsAsync = true,
        };
        Assert.AreEqual("ok", TestHelper.MethodCompilation<string>(taskString));

        // 调用方显式期望 Task<T> 时直接返回任务对象, 保持兼容写法
        Task<string> task = TestHelper.MethodCompilation<Task<string>>(taskString);
        Assert.AreEqual("ok", task.GetAwaiter().GetResult());

        // async Task (无返回值) 被等待完成, 返回 default(T)
        var taskVoid = new MethodGenerateInfo(
            "System.Threading.Tasks.Task",
            "RunAsync",
            "await System.Threading.Tasks.Task.Yield();"
        )
        {
            Accessibility = Accessibility.Public,
            IsAsync = true,
        };
        Assert.IsNull(TestHelper.MethodCompilation<object?>(taskVoid));

        // ValueTask<int> 求值结果; 显式期望 ValueTask<int> 时返回任务类型本身
        var valueTaskInt = new MethodGenerateInfo(
            "System.Threading.Tasks.ValueTask<int>",
            "GetValueAsync",
            "await System.Threading.Tasks.Task.Yield();\nreturn 42;"
        )
        {
            Accessibility = Accessibility.Public,
            IsAsync = true,
        };
        Assert.AreEqual(42, TestHelper.MethodCompilation<int>(valueTaskInt));
        Assert.AreEqual(
            42,
            TestHelper.MethodCompilation<ValueTask<int>>(valueTaskInt).GetAwaiter().GetResult()
        );

        // 同步方法异常拆包 TargetInvocationException, 保留原始类型、消息与堆栈
        var throwing = new MethodGenerateInfo(
            "int",
            "Boom",
            "throw new System.InvalidOperationException(\"inner\");"
        )
        {
            Accessibility = Accessibility.Public,
        };
        var syncEx = Assert.Throws<InvalidOperationException>(() =>
            TestHelper.MethodCompilation<int>(throwing)
        );
        Assert.AreEqual("inner", syncEx.Message);
        StringAssert.Contains(syncEx.StackTrace ?? string.Empty, "Boom");

        // 异步方法异常由等待操作原样抛出
        var asyncThrowing = new MethodGenerateInfo(
            "System.Threading.Tasks.Task<int>",
            "BoomAsync",
            "await System.Threading.Tasks.Task.Yield();\nthrow new System.InvalidOperationException(\"async-inner\");"
        )
        {
            Accessibility = Accessibility.Public,
            IsAsync = true,
        };
        var asyncEx = Assert.Throws<InvalidOperationException>(() =>
            TestHelper.MethodCompilation<int>(asyncThrowing)
        );
        Assert.AreEqual("async-inner", asyncEx.Message);
    }

    [TestMethod]
    public void MethodCompilation_ShouldRejectOpenGenericMethodsWithClearError()
    {
        var generic = new MethodGenerateInfo("T", "Echo<T>", "return value;")
        {
            Accessibility = Accessibility.Public,
            Params = [new("T", "value")],
            Constraints = [new GenericConstraintInfo("T", "notnull")],
        };
        var ex = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.MethodCompilation<string>(generic, "x")
        );
        StringAssert.Contains(ex.Message, "generic");
        StringAssert.Contains(ex.Message, "Echo<T>");
        StringAssert.Contains(ex.Message, "MakeGenericMethod");
    }

    [TestMethod]
    public void GenerateInfoCheck_Field_ShouldEnforceConstStaticReadonlyVolatileAndRequired()
    {
        const string source = """
            public class Fields
            {
                public const int ConstValue = 5;
                public static int StaticValue;
                public readonly int ReadOnlyValue;
                public volatile int VolatileValue;
                public required int RequiredValue;
                public int PlainValue;
            }
            """;
        using var scope = TestHelper.CompileAndLoadCollectible("FieldChecks", source);
        var type = scope.Assembly.GetType("Fields")!;
        FieldInfo Field(string name) =>
            type.GetField(
                name,
                BindingFlags.Public
                    | BindingFlags.Instance
                    | BindingFlags.Static
                    | BindingFlags.DeclaredOnly
            )!;

        var constField = Field("ConstValue");
        TestHelper.GenerateInfoCheck(
            new FieldGenerateInfo("int", "ConstValue")
            {
                Accessibility = Accessibility.Public,
                IsConst = true,
                Default = "5",
            },
            constField
        );
        // const 冒充 static (期望普通 static 字段, 实际为 const) 必须抛
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new FieldGenerateInfo("int", "ConstValue")
                {
                    Accessibility = Accessibility.Public,
                    IsStatic = true,
                },
                constField
            )
        );

        var staticField = Field("StaticValue");
        TestHelper.GenerateInfoCheck(
            new FieldGenerateInfo("int", "StaticValue")
            {
                Accessibility = Accessibility.Public,
                IsStatic = true,
            },
            staticField
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new FieldGenerateInfo("int", "StaticValue")
                {
                    Accessibility = Accessibility.Public,
                    IsConst = true,
                    Default = "0",
                },
                staticField
            )
        );

        var readOnlyField = Field("ReadOnlyValue");
        TestHelper.GenerateInfoCheck(
            new FieldGenerateInfo("int", "ReadOnlyValue")
            {
                Accessibility = Accessibility.Public,
                IsReadOnly = true,
            },
            readOnlyField
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new FieldGenerateInfo("int", "ReadOnlyValue")
                {
                    Accessibility = Accessibility.Public,
                },
                readOnlyField
            )
        );

        var volatileField = Field("VolatileValue");
        TestHelper.GenerateInfoCheck(
            new FieldGenerateInfo("int", "VolatileValue")
            {
                Accessibility = Accessibility.Public,
                IsVolatile = true,
            },
            volatileField
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new FieldGenerateInfo("int", "VolatileValue")
                {
                    Accessibility = Accessibility.Public,
                },
                volatileField
            )
        );

        var requiredField = Field("RequiredValue");
        TestHelper.GenerateInfoCheck(
            new FieldGenerateInfo("int", "RequiredValue")
            {
                Accessibility = Accessibility.Public,
                IsRequired = true,
            },
            requiredField
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new FieldGenerateInfo("int", "RequiredValue")
                {
                    Accessibility = Accessibility.Public,
                },
                requiredField
            )
        );

        var plainField = Field("PlainValue");
        TestHelper.GenerateInfoCheck(
            new FieldGenerateInfo("int", "PlainValue") { Accessibility = Accessibility.Public },
            plainField
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new FieldGenerateInfo("int", "PlainValue")
                {
                    Accessibility = Accessibility.Public,
                    IsStatic = true,
                },
                plainField
            )
        );
    }

    [TestMethod]
    public void GenerateInfoCheck_Property_ShouldEnforceRequiredAndAccessorMetadata()
    {
        const string source = """
            public abstract class BaseProps
            {
                public abstract int AbstractValue { get; }
                public virtual int VirtualValue { get; set; }
            }
            public class DerivedProps : BaseProps
            {
                public override int AbstractValue => 1;
                public sealed override int VirtualValue { get; set; }
                public required string Title { get; init; }
                public int Plain { get; set; }
            }
            """;
        using var scope = TestHelper.CompileAndLoadCollectible("PropertyChecks", source);
        var derived = scope.Assembly.GetType("DerivedProps")!;
        var baseType = scope.Assembly.GetType("BaseProps")!;
        PropertyInfo Property(Type type, string name) =>
            type.GetProperty(
                name,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
            )!;

        // required 双向: required 冒充普通与普通冒充 required 均必须抛
        var title = Property(derived, "Title");
        TestHelper.GenerateInfoCheck(
            new PropertyGenerateInfo("string", "Title", new(";"))
            {
                Accessibility = Accessibility.Public,
                IsRequired = true,
                InitMethod = new(";"),
            },
            title
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new PropertyGenerateInfo("string", "Title", new(";"))
                {
                    Accessibility = Accessibility.Public,
                    InitMethod = new(";"),
                },
                title
            )
        );
        var plain = Property(derived, "Plain");
        TestHelper.GenerateInfoCheck(
            new PropertyGenerateInfo("int", "Plain", new(";"))
            {
                Accessibility = Accessibility.Public,
                SetMethod = new(";"),
            },
            plain
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new PropertyGenerateInfo("int", "Plain", new(";"))
                {
                    Accessibility = Accessibility.Public,
                    IsRequired = true,
                    SetMethod = new(";"),
                },
                plain
            )
        );

        // abstract / virtual / override / sealed 访问器元数据
        var abstractValue = Property(baseType, "AbstractValue");
        TestHelper.GenerateInfoCheck(
            new PropertyGenerateInfo("int", "AbstractValue", new(";"))
            {
                Accessibility = Accessibility.Public,
                GenerateType = PropertyGenerateType.Abstract,
            },
            abstractValue
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new PropertyGenerateInfo("int", "AbstractValue", new(";"))
                {
                    Accessibility = Accessibility.Public,
                },
                abstractValue
            )
        );

        var virtualValue = Property(baseType, "VirtualValue");
        TestHelper.GenerateInfoCheck(
            new PropertyGenerateInfo("int", "VirtualValue", new(";"))
            {
                Accessibility = Accessibility.Public,
                GenerateType = PropertyGenerateType.Virtual,
                SetMethod = new(";"),
            },
            virtualValue
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new PropertyGenerateInfo("int", "VirtualValue", new(";"))
                {
                    Accessibility = Accessibility.Public,
                    SetMethod = new(";"),
                },
                virtualValue
            )
        );

        var overrideValue = Property(derived, "AbstractValue");
        TestHelper.GenerateInfoCheck(
            new PropertyGenerateInfo("int", "AbstractValue")
            {
                Accessibility = Accessibility.Public,
                GenerateType = PropertyGenerateType.Override,
                ExpressionBody = "1",
            },
            overrideValue
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new PropertyGenerateInfo("int", "AbstractValue")
                {
                    Accessibility = Accessibility.Public,
                    ExpressionBody = "1",
                },
                overrideValue
            )
        );

        var sealedOverride = Property(derived, "VirtualValue");
        TestHelper.GenerateInfoCheck(
            new PropertyGenerateInfo("int", "VirtualValue", new(";"))
            {
                Accessibility = Accessibility.Public,
                GenerateType = PropertyGenerateType.Override,
                IsSealed = true,
                SetMethod = new(";"),
            },
            sealedOverride
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new PropertyGenerateInfo("int", "VirtualValue", new(";"))
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = PropertyGenerateType.Override,
                    SetMethod = new(";"),
                },
                sealedOverride
            )
        );
    }

    [TestMethod]
    public void GenerateInfoCheck_Method_ShouldEnforceAsyncSealedAndGenericConstraints()
    {
        const string source = """
            using System.Threading.Tasks;
            public class BaseMethods
            {
                public virtual int Virtual() => 1;
                public virtual T Create<T>() where T : class, new() => new T();
                public virtual void StructOnly<T>() where T : struct { }
                public virtual void UnmanagedOnly<T>() where T : unmanaged { }
                public virtual void NotNullOnly<T>() where T : notnull { }
            }
            public class DerivedMethods : BaseMethods
            {
                public async Task<int> AsyncValue() { await Task.Yield(); return 1; }
                public sealed override int Virtual() => 2;
                public override T Create<T>() => new T();
            }
            """;
        using var scope = TestHelper.CompileAndLoadCollectible(
            "MethodChecks",
            source,
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest)
        );
        var baseType = scope.Assembly.GetType("BaseMethods")!;
        var derived = scope.Assembly.GetType("DerivedMethods")!;
        MethodInfo Method(Type type, string name) =>
            type.GetMethod(
                name,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
            )!;

        // async 双向
        var asyncMethod = Method(derived, "AsyncValue");
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo("System.Threading.Tasks.Task<int>", "AsyncValue")
            {
                Accessibility = Accessibility.Public,
                IsAsync = true,
            },
            asyncMethod
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("System.Threading.Tasks.Task<int>", "AsyncValue")
                {
                    Accessibility = Accessibility.Public,
                },
                asyncMethod
            )
        );
        var nonAsync = Method(baseType, "Virtual");
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("int", "Virtual")
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = MethodGenerateType.Virtual,
                    IsAsync = true,
                },
                nonAsync
            )
        );

        // sealed 双向 (IsFinal)
        var sealedOverride = Method(derived, "Virtual");
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo("int", "Virtual")
            {
                Accessibility = Accessibility.Public,
                GenerateType = MethodGenerateType.Override,
                IsSealed = true,
            },
            sealedOverride
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("int", "Virtual")
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = MethodGenerateType.Override,
                },
                sealedOverride
            )
        );
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo("int", "Virtual")
            {
                Accessibility = Accessibility.Public,
                GenerateType = MethodGenerateType.Virtual,
            },
            nonAsync
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("int", "Virtual")
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = MethodGenerateType.Virtual,
                    IsSealed = true,
                },
                nonAsync
            )
        );

        // 泛型约束: class + new()
        var create = Method(baseType, "Create");
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo("T", "Create<T>")
            {
                Accessibility = Accessibility.Public,
                GenerateType = MethodGenerateType.Virtual,
                Constraints = [new GenericConstraintInfo("T", "class, new()")],
            },
            create
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("T", "Create<T>")
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = MethodGenerateType.Virtual,
                    Constraints = [new GenericConstraintInfo("T", "struct")],
                },
                create
            )
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("T", "Create<T>")
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = MethodGenerateType.Virtual,
                },
                create
            )
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("T", "Create<T>")
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = MethodGenerateType.Virtual,
                    Constraints = [new GenericConstraintInfo("U", "class")],
                },
                create
            )
        );

        // struct / unmanaged / notnull
        var structOnly = Method(baseType, "StructOnly");
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo("void", "StructOnly<T>")
            {
                Accessibility = Accessibility.Public,
                GenerateType = MethodGenerateType.Virtual,
                Constraints = [new GenericConstraintInfo("T", "struct")],
            },
            structOnly
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("void", "StructOnly<T>")
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = MethodGenerateType.Virtual,
                    Constraints = [new GenericConstraintInfo("T", "unmanaged")],
                },
                structOnly
            )
        );
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo("void", "UnmanagedOnly<T>")
            {
                Accessibility = Accessibility.Public,
                GenerateType = MethodGenerateType.Virtual,
                Constraints = [new GenericConstraintInfo("T", "unmanaged")],
            },
            Method(baseType, "UnmanagedOnly")
        );
        var notNullOnly = Method(baseType, "NotNullOnly");
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo("void", "NotNullOnly<T>")
            {
                Accessibility = Accessibility.Public,
                GenerateType = MethodGenerateType.Virtual,
                Constraints = [new GenericConstraintInfo("T", "notnull")],
            },
            notNullOnly
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("void", "NotNullOnly<T>")
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = MethodGenerateType.Virtual,
                    Constraints = [new GenericConstraintInfo("T", "class")],
                },
                notNullOnly
            )
        );

        // 重写方法的泛型约束继承自基方法, 不参与比较
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo("T", "Create<T>")
            {
                Accessibility = Accessibility.Public,
                GenerateType = MethodGenerateType.Override,
            },
            Method(derived, "Create")
        );

        // 非泛型方法带约束必须抛
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("int", "Virtual")
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = MethodGenerateType.Virtual,
                    Constraints = [new GenericConstraintInfo("T", "class")],
                },
                nonAsync
            )
        );
    }

    [TestMethod]
    public void LegacyContextOverloads_ShouldBeObsoleteWithMigrationGuidance()
    {
        var methods = typeof(TestHelper).GetMethods(BindingFlags.Public | BindingFlags.Static);
        var propertyLegacy = methods.Single(m =>
            m.Name == nameof(TestHelper.PropertyCompilation)
            && m.IsGenericMethodDefinition
            && m.GetParameters().Length == 2
            && m.GetParameters()[0].ParameterType == typeof(PropertyGenerateInfo)
            && m.GetParameters()[1].ParameterType == typeof(GeneratorContext)
        );
        var fieldLegacy = methods.Single(m =>
            m.Name == nameof(TestHelper.FieldCompilation)
            && m.IsGenericMethodDefinition
            && m.GetParameters().Length == 2
            && m.GetParameters()[0].ParameterType == typeof(FieldGenerateInfo)
            && m.GetParameters()[1].ParameterType == typeof(GeneratorContext)
        );
        foreach (var legacy in new[] { propertyLegacy, fieldLegacy })
        {
            var obsolete = legacy.GetCustomAttribute<ObsoleteAttribute>();
            Assert.IsNotNull(obsolete);
            Assert.IsFalse(obsolete!.IsError);
            StringAssert.Contains(obsolete.Message, "readContext");
            StringAssert.Contains(obsolete.Message, "null");
        }

        // 旧式重载行为保持不变: null context 仍执行赋值; 非 null context 只读
#pragma warning disable CS0618 // 故意验证旧式重载的兼容语义
        var field = new FieldGenerateInfo("string", "Value")
        {
            Accessibility = Accessibility.Public,
            Default = "\"seed\"",
        };
        Assert.IsNull(TestHelper.FieldCompilation<string?>(field, (GeneratorContext?)null));
        var context = new GeneratorContext("Gen", "1.0");
        Assert.AreEqual("seed", TestHelper.FieldCompilation<string>(field, context));
#pragma warning restore CS0618
    }

    [TestMethod]
    public void InHostCompilation_ShouldSupportStructPartialDerivedHostsAndModifiers()
    {
        Assert.Throws<ArgumentException>(() => new MemberHost(" "));
        Assert.Throws<ArgumentException>(() =>
            new MemberHost("internal class Program", typeName: " ")
        );

        // 结构体宿主: readonly 方法 (默认类宿主不支持 readonly 成员)
        var structHost = new MemberHost("internal struct Program");
        var readonlyMethod = new MethodGenerateInfo("int", "ReadOnlyValue", "return 7;")
        {
            Accessibility = Accessibility.Public,
            IsReadOnly = true,
        };
        StringAssert.Contains(readonlyMethod.ToString(), "public readonly int ReadOnlyValue()");
        Assert.AreEqual(7, TestHelper.MethodCompilationInHost<int>(readonlyMethod, structHost));

        // 结构体宿主: readonly 表达式体属性
        var readonlyProperty = new PropertyGenerateInfo("int", "ReadOnlyValue")
        {
            Accessibility = Accessibility.Public,
            IsReadOnly = true,
            ExpressionBody = "5",
        };
        StringAssert.Contains(
            readonlyProperty.ToString(),
            "public readonly int ReadOnlyValue => 5;"
        );
        Assert.AreEqual(5, TestHelper.PropertyCompilationInHost<int>(readonlyProperty, structHost));

        // partial 方法 (宿主为 partial 类, Prelude 声明定义部分)
        var partialMethod = new MethodGenerateInfo("int", "Double", "return value * 2;")
        {
            Accessibility = Accessibility.Public,
            GenerateType = MethodGenerateType.Partial,
            Params = [new("int", "value")],
        };
        var partialMethodHost = new MemberHost(
            "internal partial class Program",
            prelude: "internal partial class Program { public partial int Double(int value); }"
        );
        Assert.AreEqual(
            42,
            TestHelper.MethodCompilationInHost<int>(partialMethod, partialMethodHost, 21)
        );

        // partial 属性 (宿主为 partial 类, Prelude 提供实现部分)
        var partialProperty = new PropertyGenerateInfo("int", "Count", new(";"))
        {
            Accessibility = Accessibility.Public,
            GenerateType = PropertyGenerateType.Partial,
            SetMethod = new(";"),
        };
        var partialPropertyHost = new MemberHost(
            "internal partial class Program",
            prelude: "internal partial class Program { public partial int Count { get => 5; set { } } }"
        );
        Assert.AreEqual(
            5,
            TestHelper.PropertyCompilationInHost<int>(partialProperty, partialPropertyHost)
        );

        // override 方法与属性 (宿主为派生类, Prelude 声明基类)
        var overrideMethod = new MethodGenerateInfo("int", "Compute", "return 9;")
        {
            Accessibility = Accessibility.Public,
            GenerateType = MethodGenerateType.Override,
        };
        var derivedMethodHost = new MemberHost(
            "internal class Program : BaseMethodHost",
            prelude: "public abstract class BaseMethodHost { public abstract int Compute(); }"
        );
        Assert.AreEqual(
            9,
            TestHelper.MethodCompilationInHost<int>(overrideMethod, derivedMethodHost)
        );

        var overrideProperty = new PropertyGenerateInfo("int", "Value")
        {
            Accessibility = Accessibility.Public,
            GenerateType = PropertyGenerateType.Override,
            ExpressionBody = "11",
        };
        var derivedPropertyHost = new MemberHost(
            "internal class Program : BasePropertyHost",
            prelude: "public abstract class BasePropertyHost { public abstract int Value { get; } }"
        );
        Assert.AreEqual(
            11,
            TestHelper.PropertyCompilationInHost<int>(overrideProperty, derivedPropertyHost)
        );

        // 零覆盖修饰符: 方法 IsNew / 属性 IsNew / 字段 IsNew, IsUnsafe, IsVolatile
        var newMethod = new MethodGenerateInfo("int", "Compute", "return 3;")
        {
            Accessibility = Accessibility.Public,
            IsNew = true,
        };
        StringAssert.Contains(newMethod.ToString(), "public new int Compute()");
        var newMethodHost = new MemberHost(
            "internal class Program : BaseNewMethodHost",
            prelude: "public class BaseNewMethodHost { public int Compute() => 1; }"
        );
        Assert.AreEqual(3, TestHelper.MethodCompilationInHost<int>(newMethod, newMethodHost));

        var newProperty = new PropertyGenerateInfo("int", "Value")
        {
            Accessibility = Accessibility.Public,
            IsNew = true,
            ExpressionBody = "4",
        };
        StringAssert.Contains(newProperty.ToString(), "public new int Value");
        var newPropertyHost = new MemberHost(
            "internal class Program : BaseNewPropertyHost",
            prelude: "public class BaseNewPropertyHost { public int Value => 1; }"
        );
        Assert.AreEqual(4, TestHelper.PropertyCompilationInHost<int>(newProperty, newPropertyHost));

        var newField = new FieldGenerateInfo("int", "Value")
        {
            Accessibility = Accessibility.Public,
            IsNew = true,
            Default = "8",
        };
        StringAssert.Contains(newField.ToString(), "public new int Value");
        var newFieldHost = new MemberHost(
            "internal class Program : BaseNewFieldHost",
            prelude: "public class BaseNewFieldHost { public int Value = 1; }"
        );
        Assert.AreEqual(8, TestHelper.FieldCompilationInHost<int>(newField, newFieldHost));

        var unsafeField = new FieldGenerateInfo("int", "Value")
        {
            Accessibility = Accessibility.Public,
            IsUnsafe = true,
            Default = "6",
        };
        StringAssert.Contains(unsafeField.ToString(), "public unsafe int Value");
        Assert.AreEqual(6, TestHelper.FieldCompilation<int>(unsafeField));

        var volatileField = new FieldGenerateInfo("int", "Value")
        {
            Accessibility = Accessibility.Public,
            IsVolatile = true,
        };
        StringAssert.Contains(volatileField.ToString(), "public volatile int Value");
        Assert.AreEqual(5, TestHelper.FieldCompilation<int>(volatileField, 5));
    }

    [TestMethod]
    public void DefaultHostCompilation_ShouldRejectUnsupportedMembersWithClearGuidance()
    {
        var abstractMethod = new MethodGenerateInfo("int", "Value")
        {
            Accessibility = Accessibility.Public,
            GenerateType = MethodGenerateType.Abstract,
        };
        var methodEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.MethodCompilation<int>(abstractMethod)
        );
        StringAssert.Contains(methodEx.Message, "MethodCompilationInHost");

        var readonlyMethod = new MethodGenerateInfo("int", "Value", "return 1;")
        {
            Accessibility = Accessibility.Public,
            IsReadOnly = true,
        };
        var readonlyEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.MethodCompilation<int>(readonlyMethod)
        );
        StringAssert.Contains(readonlyEx.Message, "struct");

        var overrideProperty = new PropertyGenerateInfo("int", "Value")
        {
            Accessibility = Accessibility.Public,
            GenerateType = PropertyGenerateType.Override,
            ExpressionBody = "1",
        };
        var propertyEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.PropertyCompilation<int>(overrideProperty)
        );
        StringAssert.Contains(propertyEx.Message, "PropertyCompilationInHost");

        var partialProperty = new PropertyGenerateInfo("int", "Value")
        {
            Accessibility = Accessibility.Public,
            GenerateType = PropertyGenerateType.Partial,
            ExpressionBody = "1",
        };
        var partialEx = Assert.Throws<GenerateInfoException>(() =>
            TestHelper.PropertyCompilation<int>(partialProperty)
        );
        StringAssert.Contains(partialEx.Message, "PropertyCompilationInHost");
    }

    [TestMethod]
    public void GenerateInfoCheck_ShouldRecognizeImplicitInterfaceImplementations()
    {
        const string source = """
            public interface IValueHost
            {
                int Value { get; set; }
                int GetValue();
            }
            public class ClassHost : IValueHost
            {
                public int Value { get; set; }
                public int GetValue() => 1;
            }
            public struct StructHost : IValueHost
            {
                public int Value { get; set; }
                public int GetValue() => 2;
            }
            """;
        using var scope = TestHelper.CompileAndLoadCollectible("InterfaceImplChecks", source);
        foreach (var typeName in new[] { "ClassHost", "StructHost" })
        {
            var type = scope.Assembly.GetType(typeName)!;
            var method = type.GetMethod("GetValue")!;
            // 隐式接口实现视同普通非虚成员: 允许 None
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("int", "GetValue") { Accessibility = Accessibility.Public },
                method
            );
            // 隐式接口实现不得冒充 Virtual/Override/Sealed
            Assert.Throws<GenerateInfoException>(() =>
                TestHelper.GenerateInfoCheck(
                    new MethodGenerateInfo("int", "GetValue")
                    {
                        Accessibility = Accessibility.Public,
                        GenerateType = MethodGenerateType.Virtual,
                    },
                    method
                )
            );
            Assert.Throws<GenerateInfoException>(() =>
                TestHelper.GenerateInfoCheck(
                    new MethodGenerateInfo("int", "GetValue")
                    {
                        Accessibility = Accessibility.Public,
                        GenerateType = MethodGenerateType.Override,
                    },
                    method
                )
            );
            Assert.Throws<GenerateInfoException>(() =>
                TestHelper.GenerateInfoCheck(
                    new MethodGenerateInfo("int", "GetValue")
                    {
                        Accessibility = Accessibility.Public,
                        GenerateType = MethodGenerateType.None,
                        IsSealed = true,
                    },
                    method
                )
            );

            var property = type.GetProperty("Value")!;
            TestHelper.GenerateInfoCheck(
                new PropertyGenerateInfo("int", "Value", new(";"))
                {
                    Accessibility = Accessibility.Public,
                    SetMethod = new(";"),
                },
                property
            );
            Assert.Throws<GenerateInfoException>(() =>
                TestHelper.GenerateInfoCheck(
                    new PropertyGenerateInfo("int", "Value", new(";"))
                    {
                        Accessibility = Accessibility.Public,
                        SetMethod = new(";"),
                        GenerateType = PropertyGenerateType.Virtual,
                    },
                    property
                )
            );
            Assert.Throws<GenerateInfoException>(() =>
                TestHelper.GenerateInfoCheck(
                    new PropertyGenerateInfo("int", "Value", new(";"))
                    {
                        Accessibility = Accessibility.Public,
                        SetMethod = new(";"),
                        GenerateType = PropertyGenerateType.Override,
                    },
                    property
                )
            );
            Assert.Throws<GenerateInfoException>(() =>
                TestHelper.GenerateInfoCheck(
                    new PropertyGenerateInfo("int", "Value", new(";"))
                    {
                        Accessibility = Accessibility.Public,
                        SetMethod = new(";"),
                        IsSealed = true,
                    },
                    property
                )
            );
        }
    }

    [TestMethod]
    public void InHostCompilation_ShouldSupportInterfaceImplementingHosts()
    {
        var methodHost = new MemberHost(
            "internal class Program : IValueHost",
            prelude: "public interface IValueHost { int GetValue(); }"
        );
        var method = new MethodGenerateInfo("int", "GetValue", "return 5;")
        {
            Accessibility = Accessibility.Public,
        };
        Assert.AreEqual(5, TestHelper.MethodCompilationInHost<int>(method, methodHost));

        var structMethodHost = new MemberHost(
            "internal struct Program : IValueHost",
            prelude: "public interface IValueHost { int GetValue(); }"
        );
        Assert.AreEqual(
            6,
            TestHelper.MethodCompilationInHost<int>(
                new MethodGenerateInfo("int", "GetValue", "return 6;")
                {
                    Accessibility = Accessibility.Public,
                },
                structMethodHost
            )
        );

        var propertyHost = new MemberHost(
            "internal class Program : IValueHost",
            prelude: "public interface IValueHost { int GetValue { get; set; } }"
        );
        var property = new PropertyGenerateInfo("int", "GetValue", new(";"))
        {
            Accessibility = Accessibility.Public,
            SetMethod = new(";"),
        };
        Assert.AreEqual(0, TestHelper.PropertyCompilationInHost<int>(property, propertyHost));
        Assert.AreEqual(
            7,
            TestHelper.PropertyCompilationInHost<int>(property, propertyHost, input: 7)
        );
    }

    [TestMethod]
    public void GenerateInfoCheck_ShouldRejectAbstractAsVirtualAndHandleAbstractOverride()
    {
        const string source = """
            using System.Threading.Tasks;
            public abstract class BaseAbstractMethods
            {
                public abstract int AbstractOnly();
            }
            public abstract class AbstractMethods : BaseAbstractMethods
            {
                public abstract override string ToString();
            }
            public abstract class BaseAbstractProps
            {
                public abstract int Value { get; }
            }
            public abstract class DerivedAbstractProps : BaseAbstractProps
            {
                public abstract override int Value { get; }
            }
            """;
        using var scope = TestHelper.CompileAndLoadCollectible(
            "AbstractChecks",
            source,
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest)
        );
        var baseMethods = scope.Assembly.GetType("BaseAbstractMethods")!;
        var methods = scope.Assembly.GetType("AbstractMethods")!;
        MethodInfo Method(Type type, string name) =>
            type.GetMethod(
                name,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
            )!;

        var abstractOnly = Method(baseMethods, "AbstractOnly");
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo("int", "AbstractOnly")
            {
                Accessibility = Accessibility.Public,
                GenerateType = MethodGenerateType.Abstract,
            },
            abstractOnly
        );
        // abstract 不得冒充 Virtual/Override/None
        foreach (
            var generateType in new[]
            {
                MethodGenerateType.Virtual,
                MethodGenerateType.Override,
                MethodGenerateType.None,
            }
        )
        {
            Assert.Throws<GenerateInfoException>(() =>
                TestHelper.GenerateInfoCheck(
                    new MethodGenerateInfo("int", "AbstractOnly")
                    {
                        Accessibility = Accessibility.Public,
                        GenerateType = generateType,
                    },
                    abstractOnly
                )
            );
        }

        // abstract override 按反射规则作为 Override 接受, 不得冒充 Virtual
        var abstractOverride = Method(methods, "ToString");
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo("string", "ToString")
            {
                Accessibility = Accessibility.Public,
                GenerateType = MethodGenerateType.Override,
            },
            abstractOverride
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo("string", "ToString")
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = MethodGenerateType.Virtual,
                },
                abstractOverride
            )
        );

        var baseProps = scope.Assembly.GetType("BaseAbstractProps")!;
        var derivedProps = scope.Assembly.GetType("DerivedAbstractProps")!;
        PropertyInfo Property(Type type, string name) =>
            type.GetProperty(
                name,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
            )!;

        var abstractProperty = Property(baseProps, "Value");
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new PropertyGenerateInfo("int", "Value", new(";"))
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = PropertyGenerateType.Virtual,
                },
                abstractProperty
            )
        );
        var abstractOverrideProperty = Property(derivedProps, "Value");
        TestHelper.GenerateInfoCheck(
            new PropertyGenerateInfo("int", "Value", new(";"))
            {
                Accessibility = Accessibility.Public,
                GenerateType = PropertyGenerateType.Override,
            },
            abstractOverrideProperty
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new PropertyGenerateInfo("int", "Value", new(";"))
                {
                    Accessibility = Accessibility.Public,
                    GenerateType = PropertyGenerateType.Virtual,
                },
                abstractOverrideProperty
            )
        );
    }

    [TestMethod]
    public void GenerateInfoCheck_ShouldRecognizeAsyncIteratorMethods()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            public class AsyncIterators
            {
                public async IAsyncEnumerable<int> ValuesAsync()
                {
                    await Task.Yield();
                    yield return 1;
                }
                public IAsyncEnumerable<int> NotAsyncValues()
                {
                    throw new System.NotImplementedException();
                }
                public async Task<int> TaskValueAsync()
                {
                    await Task.Yield();
                    return 1;
                }
            }
            """;
        using var scope = TestHelper.CompileAndLoadCollectible(
            "AsyncIteratorChecks",
            source,
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest)
        );
        var type = scope.Assembly.GetType("AsyncIterators")!;
        MethodInfo Method(string name) =>
            type.GetMethod(
                name,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
            )!;

        var asyncIterator = Method("ValuesAsync");
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo(
                "System.Collections.Generic.IAsyncEnumerable<int>",
                "ValuesAsync"
            )
            {
                Accessibility = Accessibility.Public,
                IsAsync = true,
            },
            asyncIterator
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo(
                    "System.Collections.Generic.IAsyncEnumerable<int>",
                    "ValuesAsync"
                )
                {
                    Accessibility = Accessibility.Public,
                },
                asyncIterator
            )
        );

        var syncIterator = Method("NotAsyncValues");
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo(
                "System.Collections.Generic.IAsyncEnumerable<int>",
                "NotAsyncValues"
            )
            {
                Accessibility = Accessibility.Public,
            },
            syncIterator
        );
        Assert.Throws<GenerateInfoException>(() =>
            TestHelper.GenerateInfoCheck(
                new MethodGenerateInfo(
                    "System.Collections.Generic.IAsyncEnumerable<int>",
                    "NotAsyncValues"
                )
                {
                    Accessibility = Accessibility.Public,
                    IsAsync = true,
                },
                syncIterator
            )
        );

        var asyncTask = Method("TaskValueAsync");
        TestHelper.GenerateInfoCheck(
            new MethodGenerateInfo("System.Threading.Tasks.Task<int>", "TaskValueAsync")
            {
                Accessibility = Accessibility.Public,
                IsAsync = true,
            },
            asyncTask
        );
    }
}
