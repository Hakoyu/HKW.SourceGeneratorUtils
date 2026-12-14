using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtilsTest;

#pragma warning disable S6562
[TestClass]
public sealed class FieldGenerateInfoTests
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
        var fieldInfo = new FieldGenerateInfo("int", "Value")
        {
            Accessibility = accessibility,
            Default = "1",
        };

        var result = TestHelper.FieldCompilation<int>(fieldInfo);

        Assert.AreEqual(1, result);
    }

    [TestMethod]
    public void ValueTypeFieldCanBeAssigned()
    {
        var fieldInfo = new FieldGenerateInfo("System.DateTime", "Created")
        {
            Accessibility = Accessibility.Public,
        };

        var expected = new DateTime(2026, 9, 1);

        var result = TestHelper.FieldCompilation<DateTime>(fieldInfo, expected);

        Assert.AreEqual(expected, result);
    }

    [TestMethod]
    public void ReferenceTypeFieldWithDefaultValue()
    {
        var fieldInfo = new FieldGenerateInfo("System.Collections.Generic.List<int>", "Values")
        {
            Accessibility = Accessibility.Internal,
            Default = "new System.Collections.Generic.List<int> { 1, 2, 3 }",
        };

        var result = TestHelper.FieldCompilation<List<int>>(fieldInfo);

        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, result);
    }

    [TestMethod]
    public void IsStatic()
    {
        var fieldInfo = new FieldGenerateInfo("int", "Value")
        {
            Accessibility = Accessibility.Internal,
            Default = "6",
            IsStatic = true,
        };

        var result = TestHelper.FieldCompilation<int>(fieldInfo);

        Assert.AreEqual(6, result);
    }

    [TestMethod]
    public void IsReadOnlyAndIsConst_ShouldCompileAndVerify()
    {
        var readOnlyField = new FieldGenerateInfo("int", "_readOnly")
        {
            Accessibility = Accessibility.Private,
            IsReadOnly = true,
            Default = "42",
        };
        Assert.AreEqual(42, TestHelper.FieldCompilation<int>(readOnlyField));

        var constField = new FieldGenerateInfo("int", "ConstantValue")
        {
            Accessibility = Accessibility.Public,
            IsConst = true,
            Default = "99",
        };
        Assert.AreEqual(99, TestHelper.FieldCompilation<int>(constField));
    }

    [TestMethod]
    public void SymbolConstructor_ShouldPreserveNullableAnnotation()
    {
        const string source = """
            #nullable enable
            namespace Demo;
            public class Holder
            {
                public string? MaybeText;
            }
            """;
        var compilation = TestHelper.CreateCompilation("FieldNullableTest", source);
        var holder = compilation.GetTypeByMetadataName("Demo.Holder")!;
        var fieldSymbol = holder.FindMember<IFieldSymbol>("MaybeText")!;

        var fieldInfo = new FieldGenerateInfo(fieldSymbol.Type, "_copy")
        {
            Accessibility = Accessibility.Private,
            Comment = "/// <summary>\n/// Test comment\n/// </summary>",
            Attributes = [new AttributeGenerateInfo("global::System.Obsolete", "\"old\"")],
        };

        var code = fieldInfo.ToString();
        StringAssert.Contains(code, "string? _copy;");
        StringAssert.Contains(code, "[global::System.Obsolete(\"old\")]");
        StringAssert.Contains(code, "/// Test comment");
    }

    [TestMethod]
    public void RequiredReadOnlyField_ShouldFailBeforeWriting()
    {
        var field = new FieldGenerateInfo("int", "Count")
        {
            IsReadOnly = true,
            IsRequired = true,
            Accessibility = Accessibility.Public,
        };
        using var output = new StringWriter();
        using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
        var error = Assert.Throws<InvalidOperationException>(() => field.WriteTo(writer));
        Assert.AreEqual("Field 'Count' cannot be both readonly and required.", error.Message);
        Assert.AreEqual(string.Empty, output.ToString());
        field.IsReadOnly = false;
        field.WriteTo(writer);
        Assert.AreEqual("public required int Count;", output.ToString().Trim());
    }

    [TestMethod]
    public void ReadOnlyAndVolatileTogether_ShouldThrow()
    {
        var invalid = new FieldGenerateInfo("int", "_bad") { IsReadOnly = true, IsVolatile = true };

        Assert.Throws<InvalidOperationException>(() => invalid.ToString());

        var constNoDefault = new FieldGenerateInfo("int", "BadConst") { IsConst = true };
        Assert.Throws<InvalidOperationException>(() => constNoDefault.ToString());

        var staticRequired = new FieldGenerateInfo("int", "BadReq")
        {
            IsStatic = true,
            IsRequired = true,
        };
        Assert.Throws<InvalidOperationException>(() => staticRequired.ToString());

        var requiredField = new FieldGenerateInfo("string", "Title")
        {
            Accessibility = Accessibility.Public,
            IsRequired = true,
        };
        StringAssert.Contains(requiredField.ToString(), "public required string Title;");
    }
}
#pragma warning restore S6562
