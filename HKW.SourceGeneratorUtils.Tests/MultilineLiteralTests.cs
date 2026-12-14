using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtilsTest;

[TestClass]
public sealed class MultilineLiteralTests
{
    [TestMethod]
    [DataRow("@\"first  \n  \n    last\"", "first  \n  \n    last")]
    [DataRow("$@\"{1}  \r\n    {2}\"", "1  \r\n    2")]
    [DataRow("\"\"\"\n    first  \n      last\n    \"\"\"", "first  \n  last")]
    [DataRow("$$\"\"\"\r\n    {{1}}  \r\n      {{2}}\r\n    \"\"\"", "1  \r\n  2")]
    public void GetterAndMemberBodies_PreserveLiteralTextAndValue(string literal, string expected)
    {
        var source =
            "class Original { public string Value { get {\n    return " + literal + ";\n} } }";
        var compilation = TestHelper.CreateCompilation("Original", source);
        var property = compilation
            .GetTypeByMetadataName("Original")!
            .FindMember<IPropertySymbol>("Value")!;
        var body = property.GetGetMethodContent();
        Assert.IsNotNull(body);
        Assert.AreEqual($"return {literal};", body);

        var target = new ObjectGenerateInfo("Copy", ObjectGenerateType.Class)
        {
            Constructors =
            [
                new ConstructorGenerateInfo("Copy")
                {
                    Accessibility = Accessibility.Public,
                    Contents = [$"Field = {literal};"],
                },
            ],
        };
        target.Members.Add(
            new FieldGenerateInfo("string", "Field") { Accessibility = Accessibility.Public }
        );
        target.Members.Add(
            new PropertyGenerateInfo("string", "Value", PropertyGetMethodGenerateInfo.Block(body))
            {
                Accessibility = Accessibility.Public,
            }
        );
        target.Members.Add(
            new PropertyGenerateInfo("string", "Wrapped", new("{\n" + body + "\n}"))
            {
                Accessibility = Accessibility.Public,
            }
        );
        target.Members.Add(
            new MethodGenerateInfo("string", "Read", body) { Accessibility = Accessibility.Public }
        );
        var code = target.ToString();
        Assert.AreEqual(4, code.Split(literal).Length - 1);
        var type = TestHelper.CompileAndLoad("Generated", code).GetType("Copy")!;
        var instance = Activator.CreateInstance(type);
        Assert.AreEqual(expected, type.GetField("Field")!.GetValue(instance));
        Assert.AreEqual(expected, type.GetProperty("Value")!.GetValue(instance));
        Assert.AreEqual(expected, type.GetProperty("Wrapped")!.GetValue(instance));
        Assert.AreEqual(expected, type.GetMethod("Read")!.Invoke(instance, null));
    }

    [TestMethod]
    public void MixedBlock_IndentsCodeButNotLiteralContinuation()
    {
        const string literal = "@\"a  \n b\"";
        var source =
            "class Original { string Value { get {\n    if (true)\n        return "
            + literal
            + ";  \n    return null;\n} } }";
        var compilation = TestHelper.CreateCompilation("Mixed", source);
        var property = compilation
            .GetTypeByMetadataName("Original")!
            .FindMember<IPropertySymbol>("Value")!;
        var body = property.GetGetMethodContent();
        Assert.IsNotNull(body);
        StringAssert.StartsWith(
            body,
            $"if (true){Environment.NewLine}    return {literal};{Environment.NewLine}"
        );
        var code = PropertyGetMethodGenerateInfo.Block(body).ToString();
        StringAssert.Contains(
            code,
            $"    if (true){Environment.NewLine}        return {literal};{Environment.NewLine}"
        );
        StringAssert.Contains(code, "    return null;");
    }

    [TestMethod]
    public void MethodAndConstructor_PreserveLiteralAcrossContentEntries()
    {
        var method = new MethodGenerateInfo("string", "Read", ["return @\"a", " b\";"]);
        var constructor = new ConstructorGenerateInfo("Copy")
        {
            Contents = ["Field = @\"a", " b\";"],
        };
        var literal = $"@\"a{Environment.NewLine} b\"";
        StringAssert.Contains(method.ToString(), literal);
        StringAssert.Contains(constructor.ToString(), literal);
    }
}
