using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace HKW.SourceGeneratorUtilsTest;

#pragma warning disable S6562
[TestClass]
public sealed class MethodGenerateInfoTests
{
    [TestMethod]
    [DataRow(Accessibility.Private)]
    [DataRow(Accessibility.Internal)]
    [DataRow(Accessibility.Protected)]
    [DataRow(Accessibility.ProtectedAndInternal)]
    [DataRow(Accessibility.ProtectedOrInternal)]
    [DataRow(Accessibility.Public)]
    public void DifferentAccessibility(Accessibility accessibility)
    {
        var methodInfo = new MethodGenerateInfo("int", "GetValue", "return 1;")
        {
            Accessibility = accessibility,
        };

        var result = TestHelper.MethodCompilation<int>(methodInfo, []);

        Assert.AreEqual(1, result);
    }

    [TestMethod]
    public void ValueTypeReturnAndNoParameters()
    {
        var methodInfo = new MethodGenerateInfo(
            "System.DateTime",
            "GetDate",
            "return new System.DateTime(2026, 9, 1);"
        )
        {
            Accessibility = Accessibility.Public,
        };

        var result = TestHelper.MethodCompilation<DateTime>(methodInfo, []);

        Assert.AreEqual(new DateTime(2026, 9, 1), result);
    }

    [TestMethod]
    public void VoidReturnAndRefParameter()
    {
        var methodInfo = new MethodGenerateInfo("void", "Increase", "value += 1;")
        {
            Accessibility = Accessibility.Internal,
            Params = [new("int", "value") { GenerateType = ParameterGenerateType.Ref }],
        };
        object?[] inputs = [1];

        var result = TestHelper.MethodCompilation<object?>(methodInfo, inputs);

        Assert.IsNull(result);
        Assert.AreEqual(2, inputs[0]);
    }

    [TestMethod]
    public void ClassStructAndReferenceParameters()
    {
        var methodInfo = new MethodGenerateInfo(
            "string",
            "Format",
            """
            number += items.Count;
            created = new System.DateTime(timestamp.Year, 9, 1);
            return $"{items[0]}:{number}:{created:yyyy-MM-dd}";
            """
        )
        {
            Accessibility = Accessibility.ProtectedOrInternal,
            Params =
            [
                new("System.Collections.Generic.List<string>", "items"),
                new("int", "number") { GenerateType = ParameterGenerateType.Ref },
                new("System.DateTime", "created") { GenerateType = ParameterGenerateType.Out },
                new("System.DateTime", "timestamp") { GenerateType = ParameterGenerateType.In },
            ],
        };
        object?[] inputs = [new List<string> { "item" }, 1, null, new DateTime(2026, 1, 1)];

        var result = TestHelper.MethodCompilation<string>(methodInfo, inputs);

        Assert.AreEqual("item:2:2026-09-01", result);
        Assert.AreEqual(2, inputs[1]);

        Assert.AreEqual(new DateTime(2026, 9, 1), inputs[2]);
    }

    [TestMethod]
    public void ParamsParameter()
    {
        var methodInfo = new MethodGenerateInfo("int", "GetLength", "return values.Length;")
        {
            Accessibility = Accessibility.Public,
            Params = [new("int[]", "values") { GenerateType = ParameterGenerateType.Params }],
        };

        var result = TestHelper.MethodCompilation<int>(methodInfo, [new[] { 1, 2, 3 }]);

        Assert.AreEqual(3, result);
    }

    [TestMethod]
    public void IsStatic()
    {
        var methodInfo = new MethodGenerateInfo("int", "GetValue", "return 6;")
        {
            Accessibility = Accessibility.Internal,
            IsStatic = true,
        };

        var result = TestHelper.MethodCompilation<int>(methodInfo);

        Assert.AreEqual(6, result);
    }

    [TestMethod]
    public void AbstractOverrideVirtualAndSealedMethods_ShouldCompileAndVerify()
    {
        var abstractMethod = new MethodGenerateInfo("T", "Create<T>")
        {
            Accessibility = Accessibility.Public,
            GenerateType = MethodGenerateType.Abstract,
            Constraints = [new GenericConstraintInfo("T", "new()")],
        };

        var overrideMethod = new MethodGenerateInfo("T", "Create<T>", "return new T();")
        {
            Accessibility = Accessibility.Public,
            GenerateType = MethodGenerateType.Override,
            IsSealed = true,
        };

        var virtualMethod = new MethodGenerateInfo("int", "Compute", "return 10;")
        {
            Accessibility = Accessibility.Public,
            GenerateType = MethodGenerateType.Virtual,
        };

        var source = $$"""
            public abstract class BaseService
            {
                {{abstractMethod}}
                {{virtualMethod}}
            }

            public class ImplService : BaseService
            {
                {{overrideMethod}}
            }
            """;

        var asm = TestHelper.CompileAndLoad("MethodInheritance", source);
        var baseType = asm.GetType("BaseService")!;
        var implType = asm.GetType("ImplService")!;

        TestHelper.GenerateInfoCheck(abstractMethod, baseType.GetMethod("Create")!);
        TestHelper.GenerateInfoCheck(virtualMethod, baseType.GetMethod("Compute")!);
        TestHelper.GenerateInfoCheck(overrideMethod, implType.GetMethod("Create")!);
    }

    [TestMethod]
    public void PartialDeclarationAndImplementationWithConstraintsAndAsync_ShouldCompile()
    {
        var partialDecl = new MethodGenerateInfo(
            "global::System.Threading.Tasks.Task<T>",
            "EchoAsync<T>"
        )
        {
            Accessibility = Accessibility.Public,
            IsStatic = true,
            GenerateType = MethodGenerateType.Partial,
            Params = [new("T", "value")],
            Constraints = [new GenericConstraintInfo("T", "notnull")],
        };

        var partialImpl = new MethodGenerateInfo(
            "global::System.Threading.Tasks.Task<T>",
            "EchoAsync<T>",
            "await global::System.Threading.Tasks.Task.Yield();\nreturn value;"
        )
        {
            Accessibility = Accessibility.Public,
            IsStatic = true,
            IsAsync = true,
            GenerateType = MethodGenerateType.Partial,
            Params = [new("T", "value")],
            Constraints = [new GenericConstraintInfo("T", "notnull")],
        };

        var source = $$"""
            public partial class Worker
            {
                {{partialDecl}}
            }

            public partial class Worker
            {
                {{partialImpl}}
            }
            """;

        var asm = TestHelper.CompileAndLoad(
            "PartialAsyncMethod",
            source,
            parseOptions: new CSharpParseOptions(LanguageVersion.CSharp10)
        );
        StringAssert.Contains(source, "async partial global::System.Threading.Tasks.Task<T>");
        var workerType = asm.GetType("Worker")!;
        var method = workerType.GetMethod("EchoAsync")!;
        TestHelper.GenerateInfoCheck(partialImpl, method);

        var closed = method.MakeGenericMethod(typeof(string));
        var task = (Task<string>)closed.Invoke(null, ["hello"])!;
        Assert.AreEqual("hello", task.GetAwaiter().GetResult());
    }

    [TestMethod]
    public void InvalidMethodBodies_ShouldFailBeforeWriting()
    {
        MethodGenerateInfo[] invalid =
        [
            new("void", "Run") { GenerateType = MethodGenerateType.Partial, IsAsync = true },
            new("int", "Run", "return 1;") { ExpressionBody = "2" },
            new("void", "Run", "return;")
            {
                GenerateType = MethodGenerateType.Partial,
                HasBody = false,
            },
            new("int", "Run")
            {
                GenerateType = MethodGenerateType.Partial,
                HasBody = false,
                ExpressionBody = "1",
            },
        ];
        using var output = new StringWriter();
        using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
        foreach (var method in invalid)
        {
            Assert.Throws<InvalidOperationException>(() => method.WriteTo(writer));
            Assert.AreEqual(string.Empty, output.ToString());
        }
    }

    [TestMethod]
    public void EmptyPartialImplementationAndOrdinaryAsyncMethod_ShouldCompile()
    {
        var empty = new MethodGenerateInfo("void", "Run")
        {
            GenerateType = MethodGenerateType.Partial,
            HasBody = true,
        };
        var ordinary = new MethodGenerateInfo("System.Threading.Tasks.Task", "Work", [" "])
        {
            IsAsync = true,
            ExpressionBody = "await System.Threading.Tasks.Task.Yield()",
        };
        StringAssert.Contains(empty.ToString(), "partial void Run()");
        var ordinaryText = ordinary.ToString();
        StringAssert.Contains(ordinaryText, "async System.Threading.Tasks.Task Work()");
        StringAssert.Contains(ordinaryText, "=> await System.Threading.Tasks.Task.Yield();");
        // 空白 Contents 不视为方法体, ExpressionBody 优先输出为表达式体而非块体
        Assert.IsFalse(ordinaryText.Contains("{"), ordinaryText);
        using var scope = TestHelper.CompileAndLoadCollectible(
            "MethodBodies",
            $$"""
            partial class Worker
            {
                partial void Run();
                {{empty}}
                {{ordinary}}
            }
            """
        );
        var worker = scope.Assembly.GetType("Worker")!;
        var run = worker.GetMethod(
            "Run",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
        );
        var work = worker.GetMethod(
            "Work",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
        );
        Assert.IsNotNull(run);
        Assert.IsNotNull(work);
        Assert.IsTrue(work.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false));
    }

    [TestMethod]
    public void AbstractMethodWithContent_ShouldFailBeforeWriting()
    {
        var method = new MethodGenerateInfo("void", "Run", ["", "return;"])
        {
            Accessibility = Accessibility.Public,
            GenerateType = MethodGenerateType.Abstract,
            HasBody = false,
        };
        using var output = new StringWriter();
        using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
        var error = Assert.Throws<InvalidOperationException>(() => method.WriteTo(writer));
        Assert.AreEqual("Abstract method 'Run' cannot have a method body.", error.Message);
        Assert.AreEqual(string.Empty, output.ToString());
        method.Contents = ["", "  "];
        method.WriteTo(writer);
        Assert.AreEqual("public abstract void Run();", output.ToString().Trim());
    }

    [TestMethod]
    public void MethodGenerateInfo_ShouldPreserveEmptyLinesAndRejectSealedAbstract()
    {
        var withBlankLine = new MethodGenerateInfo(
            "int",
            "Compute",
            new[] { "var a = 1;", "", "return a;" }
        )
        {
            Accessibility = Accessibility.Public,
        };
        var code = withBlankLine.ToString();
        StringAssert.Contains(
            code,
            $"var a = 1;{Environment.NewLine}{Environment.NewLine}    return a;"
        );
        Assert.AreEqual(1, TestHelper.MethodCompilation<int>(withBlankLine));

        var bad = new MethodGenerateInfo("void", "Bad")
        {
            GenerateType = MethodGenerateType.Abstract,
            IsSealed = true,
        };
        Assert.Throws<InvalidOperationException>(() => bad.ToString());

        var badSealedNone = new MethodGenerateInfo("void", "BadSealed") { IsSealed = true };
        Assert.Throws<InvalidOperationException>(() => badSealedNone.ToString());

        var badAsyncAbstract = new MethodGenerateInfo("System.Threading.Tasks.Task", "BadAsync")
        {
            GenerateType = MethodGenerateType.Abstract,
            IsAsync = true,
        };
        Assert.Throws<InvalidOperationException>(() => badAsyncAbstract.ToString());

        var badStaticVirtual = new MethodGenerateInfo("void", "BadStatic")
        {
            IsStatic = true,
            GenerateType = MethodGenerateType.Virtual,
        };
        Assert.Throws<InvalidOperationException>(() => badStaticVirtual.ToString());

        var exprMethod = new MethodGenerateInfo("int", "Double")
        {
            Accessibility = Accessibility.Public,
            Params = [new ParameterGenerateInfo("int", "x")],
            ExpressionBody = "x * 2",
        };
        Assert.AreEqual(14, TestHelper.MethodCompilation<int>(exprMethod, 7));

        var unsafeMethod = new MethodGenerateInfo("int", "SizeOfInt", "return sizeof(int);")
        {
            Accessibility = Accessibility.Public,
            IsStatic = true,
            IsUnsafe = true,
        };
        Assert.AreEqual(4, TestHelper.MethodCompilation<int>(unsafeMethod));
    }

    [TestMethod]
    public void MethodGenerateInfo_NewWithOverride_ShouldFail_AndNewMethodShouldCompile()
    {
        var invalid = new MethodGenerateInfo("void", "Run")
        {
            Accessibility = Accessibility.Public,
            IsNew = true,
            GenerateType = MethodGenerateType.Override,
        };
        using var output = new StringWriter();
        using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
        var error = Assert.Throws<InvalidOperationException>(() => invalid.WriteTo(writer));
        Assert.AreEqual("Method 'Run' cannot be both new and override.", error.Message);
        Assert.AreEqual(string.Empty, output.ToString());

        var newMethod = new MethodGenerateInfo("void", "Run")
        {
            Accessibility = Accessibility.Public,
            IsNew = true,
        };
        var source = $$"""
            public class BaseType
            {
                public void Run() { }
            }

            public class DerivedType : BaseType
            {
                {{newMethod}}
            }
            """;
        StringAssert.Contains(newMethod.ToString(), "public new void Run()");
        var compilation = TestHelper.CreateCompilation("NewMethod", source);
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }
}
#pragma warning restore S6562
