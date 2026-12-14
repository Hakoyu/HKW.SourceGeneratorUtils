using HKW.SourceGenerator;
using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtilsTest;

[TestClass]
public sealed class GeneratorTargetTests
{
    [TestMethod]
    public void MixedTargets_ShouldWarnAtEachUnsupportedAttributeAndGenerateOnlyValidClass()
    {
        const string source = """
            using HKW.SourceGenerator;
            namespace Sample;

            [SourceGeneratorTest("Generic")] partial class Generic<T> { }
            class Outer { [SourceGeneratorTest("Nested")] partial class Nested { } }
            [SourceGeneratorTest("NotPartial")] class NotPartial { }
            [SourceGeneratorTest("Static")] static partial class Static { }
            [SourceGeneratorTest("Local")] file partial class Local { }
            [SourceGeneratorTest("Record")] partial record Record;
            [SourceGeneratorTest("Valid")] partial class Valid { }
            """;

        var result = Run(source);
        Assert.AreEqual(1, result.RunResult.GeneratedTrees.Length);
        AssertSummary(result.OutputCompilation, "Sample.Valid");
        var expected = new HashSet<string>
        {
            "Generic",
            "Nested",
            "NotPartial",
            "Static",
            "Local",
            "Record",
        };
        foreach (var diagnostic in result.Diagnostics)
        {
            Assert.AreEqual("HKW001", diagnostic.Id);
            Assert.AreEqual(DiagnosticSeverity.Warning, diagnostic.Severity);
            var marker = diagnostic
                .Location.SourceTree!.GetText()
                .ToString(diagnostic.Location.SourceSpan);
            var name = expected.Single(n => marker == $"SourceGeneratorTest(\"{n}\")");
            StringAssert.Contains(diagnostic.GetMessage(), name);
            expected.Remove(name);
        }
        Assert.IsEmpty(expected);
    }

    [TestMethod]
    public void ConflictingNames_ShouldWarnAndSkipOnlyAffectedTargets()
    {
        var result = Run(
            """
            using HKW.SourceGenerator;
            [SourceGeneratorTest] partial class GeneratedSummary { }
            [SourceGeneratorTest] partial class Existing { }
            partial class Existing { public string GeneratedSummary => "original"; }
            [SourceGeneratorTest] partial class Valid { }
            """
        );
        Assert.AreEqual(2, result.Diagnostics.Length);
        foreach (var diagnostic in result.Diagnostics)
        {
            Assert.AreEqual("HKW002", diagnostic.Id);
            Assert.AreEqual(DiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.AreEqual(
                "SourceGeneratorTest",
                diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan)
            );
        }
        Assert.AreEqual(1, result.GeneratedTrees.Length);
        AssertSummary(result.OutputCompilation, "Valid");
    }

    [TestMethod]
    public void EscapedIdentifiers_ShouldAddSummaryToOriginalTypes()
    {
        var result = Run(
            """
            using HKW.SourceGenerator;
            [SourceGeneratorTest] partial class @file { }
            namespace @namespace.@event
            {
                [SourceGeneratorTest] public partial class @class { }
            }
            """
        );

        Assert.IsEmpty(result.Diagnostics);
        Assert.AreEqual(2, result.RunResult.GeneratedTrees.Length);
        AssertSummary(result.OutputCompilation, "file");
        AssertSummary(result.OutputCompilation, "namespace.event.class");
    }

    private static GeneratorRunTestResult Run(string source)
    {
        var reference = MetadataReference.CreateFromFile(
            typeof(SourceGeneratorTestAttribute).Assembly.Location
        );
        var result = TestHelper.RunGenerator<Generator>(
            [source],
            additionalReferences: [reference]
        );
        result.ThrowIfErrors();
        return result;
    }

    private static void AssertSummary(Compilation compilation, string metadataName)
    {
        var target = compilation.GetTypeByMetadataName(metadataName);
        Assert.IsNotNull(target);
        Assert.IsInstanceOfType<IPropertySymbol>(target.GetMembers("GeneratedSummary").Single());
    }
}
