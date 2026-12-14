using HKW.SourceGeneratorUtils;

internal class SampleBoth
{
    void M()
    {
        _ = HashCodeHelper.ComputeDeterministicStringHash("abc");
        var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(
            "class C {}",
            path: "C.cs"
        );
        _ = TestHelper.CreateCompilation(new[] { tree }, "Demo", fixedAssemblyName: true);
        var context = GeneratorContext.ForType<SampleBoth>();
        _ = TestHelper.FieldCompilation<int>(context, new FieldGenerateInfo("int", "@event"));
    }
}
