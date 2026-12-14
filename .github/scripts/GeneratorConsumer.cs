using HKW.SourceGeneratorUtils;

internal class SampleGen
{
    void M()
    {
        _ = GeneratorContext.ForType<SampleGen>();
        _ = EquatableArray<int>.Empty;
    }
}
