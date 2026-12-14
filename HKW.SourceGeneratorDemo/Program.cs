using HKW.SourceGenerator;

namespace HKW.SourceGeneratorDemo;

internal class Program
{
    static void Main(string[] args)
    {
        var t = new PTest();
        Console.WriteLine(t.GeneratedSummary);
    }
}

[SourceGeneratorTest("demo", Ints = [1, 2, 3])]
partial class PTest { }
