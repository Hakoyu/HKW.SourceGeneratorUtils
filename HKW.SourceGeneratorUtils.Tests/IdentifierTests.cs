using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtilsTest;

[TestClass]
public sealed class IdentifierTests
{
    [TestMethod]
    public void ReflectionNames_ShouldRoundTripNestedGenericKeywords()
    {
        const string source = """
            namespace @namespace.Sample.@using
            {
                public class @class<@in> { public class @struct<@out> { } }
            }
            """;
        using var scope = TestHelper.CompileAndLoadCollectible("Keywords", source);
        var definition = scope.Assembly.GetType("namespace.Sample.using.class`1+struct`1", true)!;
        Assert.AreEqual(
            "@namespace.Sample.@using.@class<@in>.@struct<@out>",
            definition.GetFullName()
        );
        var closed = definition.MakeGenericType(typeof(int), typeof(string));
        var name = closed.GetGlobalFullName();
        using var compiled = TestHelper.CompileAndLoadCollectible(
            "RoundTrip",
            source + $"public class Host {{ public {name} Field; }}"
        );
        var field = compiled.Assembly.GetType("Host")!.GetField("Field")!;
        Assert.AreEqual(closed.FullName, field.FieldType.FullName);
    }

    [TestMethod]
    public void ReflectionChecks_ShouldAcceptGeneratedKeywordTypeNames()
    {
        using var scope = TestHelper.CompileAndLoadCollectible(
            "Names",
            """
            namespace @namespace {
                public class @class { }
                public class @struct<@in> { public class @event<@out> { } }
                public class Host {
                    public @class Value;
                    public @struct<int>.@event<string>[] Items;
                }
            }
            """
        );
        var host = scope.Assembly.GetType("namespace.Host", true)!;
        foreach (var field in host.GetFields())
        {
            var info = new FieldGenerateInfo(field.FieldType.GetGlobalFullName(), field.Name)
            {
                Accessibility = Accessibility.Public,
            };
            TestHelper.GenerateInfoCheck(info, field);
            info.TypeName = info.TypeName.Replace("@namespace.", "Other.");
            Assert.Throws<GenerateInfoException>(() => TestHelper.GenerateInfoCheck(info, field));
        }
        var parameter = scope.Assembly.GetType("namespace.struct`1", true)!.GetGenericArguments()[
            0
        ];
        Assert.IsTrue(TestHelper.TypeNameEquals(parameter.GetFullName(), parameter));
    }

    [TestMethod]
    public void Compilation_ShouldResolveKeywordMembersAndParameters()
    {
        var field = new FieldGenerateInfo("int", "@event") { Accessibility = Accessibility.Public };
        var property = new PropertyGenerateInfo("int", "@default", new("=> 23;"))
        {
            Accessibility = Accessibility.Public,
        };
        var method = new MethodGenerateInfo("int", "@return", "return @ref + value;")
        {
            Accessibility = Accessibility.Public,
            Params = [new("int", "@ref"), new("int", @"v\u0061lue")],
        };
        Assert.AreEqual(17, TestHelper.FieldCompilation<int>(field, 17));
        Assert.AreEqual(23, TestHelper.PropertyCompilation<int>(property));
        Assert.AreEqual(42, TestHelper.MethodCompilation<int>(method, 40, 2));
    }

    [TestMethod]
    public void GenericKeywordMethod_ShouldSupportInvocationAndReflectionCheck()
    {
        var method = new MethodGenerateInfo("int", "@switch<@class>", "return @case;")
        {
            Accessibility = Accessibility.Public,
            Params = [new("int", "@case")],
        };
        var source = $"public partial class Host {{ {method} }}";
        var compilation = TestHelper.CreateCompilation("GenericMethod", source);
        var symbol = compilation
            .GetTypeByMetadataName("Host")!
            .FindMember<IMethodSymbol>("switch")!;
        var call = symbol.BuildInvocationStatement(
            null,
            parameters: ["42"],
            typeArguments: ["int"]
        );
        using var scope = TestHelper.CompileAndLoadCollectible(
            "GenericCall",
            source + $"public partial class Host {{ public int Run() {{ return {call} }} }}"
        );
        var host = scope.Assembly.GetType("Host")!;
        TestHelper.GenerateInfoCheck(method, host.GetMethod("switch")!);
        Assert.AreEqual(
            42,
            (int)host.GetMethod("Run")!.Invoke(Activator.CreateInstance(host), null)!
        );
    }

    [TestMethod]
    public void IdentifierValue_ShouldNotRewriteCompositeNames()
    {
        Assert.AreEqual("Plain", "Plain".GetIdentifierValue());
        Assert.AreEqual("Plain", "@Plain".GetIdentifierValue());
        Assert.AreEqual("@left.@right", "@left.@right".GetIdentifierValue());
    }
}
