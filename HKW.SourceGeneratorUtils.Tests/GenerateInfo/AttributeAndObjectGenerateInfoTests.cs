using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtilsTest;

[TestClass]
public sealed class AttributeAndObjectGenerateInfoTests
{
    [TestMethod]
    public void AttributeGenerateInfo_ShouldSupportRawTypeNameAndArguments()
    {
        var raw = new AttributeGenerateInfo("[global::System.Obsolete]");
        Assert.AreEqual("[global::System.Obsolete]", raw.ToString());

        var noBrackets = new AttributeGenerateInfo("global::System.Obsolete");
        Assert.AreEqual("[global::System.Obsolete]", noBrackets.ToString());

        var withArgs = new AttributeGenerateInfo(
            "global::System.Obsolete",
            "\"Deprecated\"",
            "true"
        );
        Assert.AreEqual("[global::System.Obsolete(\"Deprecated\", true)]", withArgs.ToString());

        var fromRaw = AttributeGenerateInfo.FromRaw("global::System.Serializable");
        Assert.AreEqual("[global::System.Serializable]", fromRaw.ToString());

        var compilation = TestHelper.CreateCompilation("AttrGenTest", "class C {}");
        var obsoleteSym = compilation.GetTypeByMetadataName("System.ObsoleteAttribute")!;
        var fromSymbol = new AttributeGenerateInfo(obsoleteSym, "\"msg\"");
        Assert.AreEqual("[global::System.ObsoleteAttribute(\"msg\")]", fromSymbol.ToString());
    }

    [TestMethod]
    public void ObjectGenerateInfo_ClassWithConstraintsNestedStaticCtorAndContext_ShouldCompile()
    {
        var ctx = new GeneratorContext("TestGen", "1.2.3.4");

        var nestedEnum = new ObjectGenerateInfo("Status", ObjectGenerateType.Enum)
        {
            Accessibility = Accessibility.Public,
            Inherits = ["byte"],
            EnumMembers = ["None = 0", "Active = 1"],
        };

        var staticCtor = new ConstructorGenerateInfo("Container")
        {
            IsStatic = true,
            Contents = ["Initialized = true;"],
        };

        var instanceCtor = new ConstructorGenerateInfo(
            "Container",
            new ParameterGenerateInfo("T", "value")
        )
        {
            Accessibility = Accessibility.Public,
            Contents = ["Value = value;"],
        };

        var container = new ObjectGenerateInfo("Container<T>", ObjectGenerateType.Class)
        {
            Accessibility = Accessibility.Public,
            Constraints = [new GenericConstraintInfo("T", "class")],
            Constructors = [staticCtor, instanceCtor],
            NestedObjects = [nestedEnum],
        };
        container.Members.Add(
            new FieldGenerateInfo("bool", "Initialized")
            {
                Accessibility = Accessibility.Public,
                IsStatic = true,
            }
        );
        container.Members.Add(
            new PropertyGenerateInfo("T", "Value", new(";"))
            {
                Accessibility = Accessibility.Public,
            }
        );

        var code = container.ToString(ctx);
        StringAssert.Contains(code, "GeneratedCode(\"TestGen\", \"1.2.3.4\")");
        StringAssert.Contains(code, "where T : class");
        StringAssert.Contains(code, "static Container()");

        var asm = TestHelper.CompileAndLoad("ObjectComplex", code);
        var closedType = asm.GetType("Container`1")!.MakeGenericType(typeof(string));
        var instance = Activator.CreateInstance(closedType, "hello")!;
        Assert.AreEqual("hello", closedType.GetProperty("Value")!.GetValue(instance));
        Assert.AreEqual(true, closedType.GetField("Initialized")!.GetValue(null));

        var nestedStatus = asm.GetType("Container`1+Status")!;
        Assert.IsTrue(nestedStatus.IsEnum);
        Assert.AreEqual(typeof(byte), Enum.GetUnderlyingType(nestedStatus));
    }

    [TestMethod]
    public void ObjectGenerateInfo_InterfaceAndFileClass_ShouldCompile()
    {
        var iface = new ObjectGenerateInfo("IWorker", ObjectGenerateType.Interface)
        {
            Accessibility = Accessibility.Public,
        };
        var fileClass = new ObjectGenerateInfo("LocalHelper", ObjectGenerateType.Class)
        {
            IsFile = true,
            Inherits = ["IWorker"],
        };

        var code = iface.ToString() + Environment.NewLine + fileClass.ToString();
        StringAssert.Contains(code, "public interface IWorker");
        StringAssert.Contains(code, "file class LocalHelper : IWorker");

        var asm = TestHelper.CompileAndLoad("InterfaceAndFile", code);
        Assert.IsTrue(asm.GetType("IWorker")!.IsInterface);
    }

    [TestMethod]
    public void ObjectGenerateInfo_PrimaryConstructorRecordNewNestedAndCtorStripGeneric_ShouldCompile()
    {
        var positionalRecord = new ObjectGenerateInfo("Person", ObjectGenerateType.Record)
        {
            Accessibility = Accessibility.Public,
            PrimaryConstructorParams =
            [
                new ParameterGenerateInfo("string", "Name"),
                new ParameterGenerateInfo("int", "Age"),
            ],
        };

        var baseOuter = new ObjectGenerateInfo("BaseOuter", ObjectGenerateType.Class)
        {
            Accessibility = Accessibility.Public,
            NestedObjects =
            [
                new ObjectGenerateInfo("Inner", ObjectGenerateType.Class)
                {
                    Accessibility = Accessibility.Public,
                },
            ],
        };

        var derivedOuter = new ObjectGenerateInfo("DerivedOuter", ObjectGenerateType.Class)
        {
            Accessibility = Accessibility.Public,
            Inherits = ["BaseOuter"],
            SeparateMembersWithBlankLine = true,
            NestedObjects =
            [
                new ObjectGenerateInfo("Inner", ObjectGenerateType.Class)
                {
                    Accessibility = Accessibility.Public,
                    IsNew = true,
                },
            ],
        };

        // 构造函数传入带泛型参数名时自动剥离
        var genericBox = new ObjectGenerateInfo("Box<T>", ObjectGenerateType.Class)
        {
            Accessibility = Accessibility.Public,
            Constructors =
            [
                new ConstructorGenerateInfo("Box<T>", new ParameterGenerateInfo("T", "v"))
                {
                    Accessibility = Accessibility.Public,
                    Contents = ["Value = v;"],
                },
            ],
        };
        genericBox.Members.Add(
            new PropertyGenerateInfo("T", "Value", PropertyGetMethodGenerateInfo.Auto())
            {
                Accessibility = Accessibility.Public,
            }
        );

        var fullSource = string.Join(
            Environment.NewLine,
            positionalRecord.ToString(),
            baseOuter.ToString(),
            derivedOuter.ToString(),
            genericBox.ToString()
        );

        using var scope = TestHelper.CompileAndLoadCollectible("ObjEnhancements", fullSource);
        Assert.IsTrue(scope.IsCollectible);
        var asm = scope.Assembly;

        var personType = asm.GetType("Person")!;
        var person = Activator.CreateInstance(personType, "Alice", 30)!;
        Assert.AreEqual("Alice", personType.GetProperty("Name")!.GetValue(person));
        Assert.AreEqual(30, personType.GetProperty("Age")!.GetValue(person));

        var boxType = asm.GetType("Box`1")!.MakeGenericType(typeof(int));
        var box = Activator.CreateInstance(boxType, 77)!;
        Assert.AreEqual(77, boxType.GetProperty("Value")!.GetValue(box));
    }

    [TestMethod]
    public void AttributeGenerateInfo_UpdatingTypeNameShouldClearRawText()
    {
        var attr = new AttributeGenerateInfo("[global::System.Obsolete]");
        Assert.AreEqual("[global::System.Obsolete]", attr.ToString());

        // 仅含 RawText 而无 TypeName 时赋值 Arguments 应抛出异常避免静默失效
        Assert.Throws<InvalidOperationException>(() => attr.Arguments = ["\"msg\""]);

        attr.TypeName = "global::System.Serializable";
        Assert.AreEqual("[global::System.Serializable]", attr.ToString());
    }

    [TestMethod]
    public void ObjectGenerateInfo_UnsafeAndInvalidEnumValidation_ShouldWork()
    {
        var unsafeStruct = new ObjectGenerateInfo("UnsafeHolder", ObjectGenerateType.Struct)
        {
            Accessibility = Accessibility.Public,
            IsUnsafe = true,
        };
        unsafeStruct.Members.Add(
            new FieldGenerateInfo("int*", "Ptr") { Accessibility = Accessibility.Public }
        );

        using var scope = TestHelper.CompileAndLoadCollectible(
            "UnsafeObj",
            unsafeStruct.ToString(),
            compilationOptions: new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: true
            )
        );
        Assert.IsNotNull(scope.Assembly.GetType("UnsafeHolder"));

        var badEnum = new ObjectGenerateInfo("BadEnum", ObjectGenerateType.Enum)
        {
            Constraints = [new GenericConstraintInfo("T", "class")],
        };
        Assert.Throws<InvalidOperationException>(() => badEnum.ToString());
    }

    [TestMethod]
    public void ObjectGenerateInfo_InvalidGenerateTypeCombinations_ShouldFailBeforeWriting()
    {
        ObjectGenerateInfo[] invalid =
        [
            new("C", ObjectGenerateType.StaticClass)
            {
                PrimaryConstructorParams = [new ParameterGenerateInfo("int", "x")],
            },
            new("C", ObjectGenerateType.StaticPartialClass)
            {
                PrimaryConstructorParams = [new ParameterGenerateInfo("int", "x")],
            },
            new("C", ObjectGenerateType.StaticClass) { PrimaryConstructorParams = [] },
            new("I", ObjectGenerateType.Interface)
            {
                PrimaryConstructorParams = [new ParameterGenerateInfo("int", "x")],
            },
            new("I", ObjectGenerateType.PartialInterface)
            {
                PrimaryConstructorParams = [new ParameterGenerateInfo("int", "x")],
            },
            new("E", ObjectGenerateType.Enum) { IsNew = true, EnumMembers = ["A"] },
            new("E", ObjectGenerateType.Enum) { IsFile = true, EnumMembers = ["A"] },
            new("E", ObjectGenerateType.Enum) { IsUnsafe = true, EnumMembers = ["A"] },
            new("E", ObjectGenerateType.Enum)
            {
                PrimaryConstructorParams = [new ParameterGenerateInfo("int", "x")],
                EnumMembers = ["A"],
            },
            new("E", ObjectGenerateType.Enum) { Inherits = ["byte", "int"], EnumMembers = ["A"] },
        ];
        using var output = new StringWriter();
        using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
        foreach (var obj in invalid)
        {
            obj.Accessibility = Accessibility.Public;
            var error = Assert.Throws<InvalidOperationException>(() => obj.WriteTo(writer));
            StringAssert.Contains(error.Message, "'" + obj.Name + "'");
            Assert.AreEqual(string.Empty, output.ToString());
        }

        // 既有有效组合不受影响
        var validSource = string.Join(
            Environment.NewLine,
            new ObjectGenerateInfo("ValidStatic", ObjectGenerateType.StaticClass)
            {
                Accessibility = Accessibility.Public,
            }.ToString(),
            new ObjectGenerateInfo("ValidInterface", ObjectGenerateType.Interface)
            {
                Accessibility = Accessibility.Public,
            }.ToString(),
            new ObjectGenerateInfo("ValidEnum", ObjectGenerateType.Enum)
            {
                Accessibility = Accessibility.Public,
                Inherits = ["byte"],
                EnumMembers = ["A = 1"],
            }.ToString()
        );
        var compilation = TestHelper.CreateCompilation("ValidObjects", validSource);
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }

    [TestMethod]
    public void ObjectGenerateInfo_InterfaceAndStaticClassInstanceConstructors_ShouldFail_StaticCtorShouldCompile()
    {
        ObjectGenerateInfo[] invalid =
        [
            new("I", ObjectGenerateType.Interface)
            {
                Constructors = [new ConstructorGenerateInfo("I")],
            },
            new("I", ObjectGenerateType.PartialInterface)
            {
                Constructors = [new ConstructorGenerateInfo("I")],
            },
            new("C", ObjectGenerateType.StaticClass)
            {
                Constructors = [new ConstructorGenerateInfo("C")],
            },
            new("C", ObjectGenerateType.StaticPartialClass)
            {
                Constructors = [new ConstructorGenerateInfo("C")],
            },
        ];
        using var output = new StringWriter();
        using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
        foreach (var obj in invalid)
        {
            obj.Accessibility = Accessibility.Public;
            var error = Assert.Throws<InvalidOperationException>(() => obj.WriteTo(writer));
            StringAssert.Contains(error.Message, "cannot declare instance constructors");
            Assert.AreEqual(string.Empty, output.ToString());
        }

        // 静态构造函数在静态类与接口中合法 (CS0710/CS0526 仅限制实例构造函数), 不应被一并拒绝
        var staticClassWithStaticCtor = new ObjectGenerateInfo(
            "StaticWithCtor",
            ObjectGenerateType.StaticClass
        )
        {
            Accessibility = Accessibility.Public,
            Constructors = [new ConstructorGenerateInfo("StaticWithCtor") { IsStatic = true }],
        };
        var interfaceWithStaticCtor = new ObjectGenerateInfo(
            "IWithCtor",
            ObjectGenerateType.Interface
        )
        {
            Accessibility = Accessibility.Public,
            Constructors = [new ConstructorGenerateInfo("IWithCtor") { IsStatic = true }],
        };
        var source =
            staticClassWithStaticCtor.ToString() + "\n" + interfaceWithStaticCtor.ToString();
        var compilation = TestHelper.CreateCompilation("StaticCtorObjects", source);
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }

    [TestMethod]
    public void ObjectGenerateInfo_EnumEmptyPrimaryConstructorParams_ShouldCompileWithoutParameterList()
    {
        var @enum = new ObjectGenerateInfo("EmptyCtorEnum", ObjectGenerateType.Enum)
        {
            Accessibility = Accessibility.Public,
            EnumMembers = ["A", "B = 2"],
            PrimaryConstructorParams = [],
        };
        var generated = @enum.ToString();
        StringAssert.Contains(generated, "public enum EmptyCtorEnum");
        Assert.IsFalse(generated.Contains("EmptyCtorEnum(", StringComparison.Ordinal));
        var compilation = TestHelper.CreateCompilation("EnumEmptyPrimaryCtor", generated);
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.GetMessage())));
    }
}
