using HKW.SourceGeneratorUtils;

internal class SampleTest
{
    void M()
    {
        _ = TestHelper.CreateCompilation("Demo", "class C {}", fixedAssemblyName: true);
        var field = new FieldGenerateInfo("string", "@class");
        _ = TestHelper.FieldCompilation<string>(field, input: null);
        var method = new MethodGenerateInfo("int", "Foo", "return 1;");
        _ = TestHelper.MethodCompilation<int>(method);
    }
}
