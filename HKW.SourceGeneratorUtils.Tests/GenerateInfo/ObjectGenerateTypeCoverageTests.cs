using System.Reflection;
using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtilsTest;

[TestClass]
public sealed class ObjectGenerateTypeCoverageTests
{
    private static readonly Dictionary<ObjectGenerateType, string> ExpectedCodes = new()
    {
        [ObjectGenerateType.Class] = "class",
        [ObjectGenerateType.StaticClass] = "static class",
        [ObjectGenerateType.PartialClass] = "partial class",
        [ObjectGenerateType.StaticPartialClass] = "static partial class",
        [ObjectGenerateType.AbstractClass] = "abstract class",
        [ObjectGenerateType.AbstractPartialClass] = "abstract partial class",
        [ObjectGenerateType.SealedClass] = "sealed class",
        [ObjectGenerateType.SealedPartialClass] = "sealed partial class",
        [ObjectGenerateType.Struct] = "struct",
        [ObjectGenerateType.PartialStruct] = "partial struct",
        [ObjectGenerateType.ReadOnlyStruct] = "readonly struct",
        [ObjectGenerateType.ReadOnlyPartialStruct] = "readonly partial struct",
        [ObjectGenerateType.RefStruct] = "ref struct",
        [ObjectGenerateType.PartialRefStruct] = "ref partial struct",
        [ObjectGenerateType.ReadOnlyRefStruct] = "readonly ref struct",
        [ObjectGenerateType.ReadOnlyPartialRefStruct] = "readonly ref partial struct",
        [ObjectGenerateType.Record] = "record",
        [ObjectGenerateType.PartialRecord] = "partial record",
        [ObjectGenerateType.AbstractRecord] = "abstract record",
        [ObjectGenerateType.AbstractPartialRecord] = "abstract partial record",
        [ObjectGenerateType.SealedRecord] = "sealed record",
        [ObjectGenerateType.SealedPartialRecord] = "sealed partial record",
        [ObjectGenerateType.RecordStruct] = "record struct",
        [ObjectGenerateType.PartialRecordStruct] = "partial record struct",
        [ObjectGenerateType.ReadOnlyRecordStruct] = "readonly record struct",
        [ObjectGenerateType.ReadOnlyPartialRecordStruct] = "readonly partial record struct",
        [ObjectGenerateType.Interface] = "interface",
        [ObjectGenerateType.PartialInterface] = "partial interface",
        [ObjectGenerateType.Enum] = "enum",
    };

    [TestMethod]
    public void ObjectGenerateType_ToCode_ShouldMapAll29Values()
    {
        var values = Enum.GetValues<ObjectGenerateType>();
        Assert.AreEqual(29, values.Length);
        Assert.AreEqual(values.Length, ExpectedCodes.Count);
        foreach (var value in values)
        {
            Assert.IsTrue(
                ExpectedCodes.TryGetValue(value, out var expected),
                $"Missing expected code for ObjectGenerateType.{value}"
            );
            Assert.AreEqual(expected, value.ToCode(), $"Unexpected code for ObjectGenerateType.{value}");
        }
    }

    [TestMethod]
    public void ObjectGenerateInfo_AllGenerateTypes_ShouldGenerateAndCompile()
    {
        var sources = new List<string>();
        foreach (var value in Enum.GetValues<ObjectGenerateType>())
        {
            var name = "T_" + value;
            var obj = new ObjectGenerateInfo(name, value) { Accessibility = Accessibility.Public };
            if (value == ObjectGenerateType.Enum)
                obj.EnumMembers = ["None = 0", "One = 1"];
            var code = obj.ToString();
            StringAssert.Contains(
                code,
                $"public {ExpectedCodes[value]} {name}",
                $"Unexpected declaration text for ObjectGenerateType.{value}"
            );
            sources.Add(code);
        }

        using var scope = TestHelper.CompileAndLoadCollectible(
            "AllObjectGenerateTypes",
            string.Join(Environment.NewLine, sources)
        );
        var assembly = scope.Assembly;
        foreach (var value in Enum.GetValues<ObjectGenerateType>())
        {
            var type = assembly.GetType("T_" + value);
            Assert.IsNotNull(type, $"Type T_{value} was not emitted.");
            var isInterface =
                value == ObjectGenerateType.Interface || value == ObjectGenerateType.PartialInterface;
            Assert.AreEqual(isInterface, type.IsInterface, $"Unexpected interface shape for {value}.");
            if (isInterface)
                continue;
            Assert.AreEqual(
                value == ObjectGenerateType.Enum,
                type.IsEnum,
                $"Unexpected enum shape for {value}."
            );
            var isValueType =
                value is ObjectGenerateType.Struct
                    or ObjectGenerateType.PartialStruct
                    or ObjectGenerateType.ReadOnlyStruct
                    or ObjectGenerateType.ReadOnlyPartialStruct
                    or ObjectGenerateType.RefStruct
                    or ObjectGenerateType.PartialRefStruct
                    or ObjectGenerateType.ReadOnlyRefStruct
                    or ObjectGenerateType.ReadOnlyPartialRefStruct
                    or ObjectGenerateType.RecordStruct
                    or ObjectGenerateType.PartialRecordStruct
                    or ObjectGenerateType.ReadOnlyRecordStruct
                    or ObjectGenerateType.ReadOnlyPartialRecordStruct
                    or ObjectGenerateType.Enum;
            Assert.AreEqual(isValueType, type.IsValueType, $"Unexpected value-type shape for {value}.");
            var isByRefLike =
                value is ObjectGenerateType.RefStruct
                    or ObjectGenerateType.PartialRefStruct
                    or ObjectGenerateType.ReadOnlyRefStruct
                    or ObjectGenerateType.ReadOnlyPartialRefStruct;
            Assert.AreEqual(
                isByRefLike,
                type.IsByRefLike,
                $"Unexpected by-ref-like shape for {value}."
            );
            // 反射元数据中 static class 同时为 abstract 和 sealed
            var isStatic =
                value is ObjectGenerateType.StaticClass
                    or ObjectGenerateType.StaticPartialClass;
            var isAbstract =
                isStatic
                    || value is ObjectGenerateType.AbstractClass
                    or ObjectGenerateType.AbstractPartialClass
                    or ObjectGenerateType.AbstractRecord
                    or ObjectGenerateType.AbstractPartialRecord;
            Assert.AreEqual(isAbstract, type.IsAbstract, $"Unexpected abstract shape for {value}.");
            var isSealed =
                isStatic
                    || value is ObjectGenerateType.SealedClass
                    or ObjectGenerateType.SealedPartialClass
                    or ObjectGenerateType.SealedRecord
                    or ObjectGenerateType.SealedPartialRecord;
            if (isSealed)
                Assert.IsTrue(type.IsSealed, $"Expected sealed type for {value}.");
            var isReadOnly =
                value is ObjectGenerateType.ReadOnlyStruct
                    or ObjectGenerateType.ReadOnlyPartialStruct
                    or ObjectGenerateType.ReadOnlyRefStruct
                    or ObjectGenerateType.ReadOnlyPartialRefStruct
                    or ObjectGenerateType.ReadOnlyRecordStruct
                    or ObjectGenerateType.ReadOnlyPartialRecordStruct;
            if (isReadOnly)
                Assert.IsTrue(
                    type.CustomAttributes.Any(a => a.AttributeType.Name == "IsReadOnlyAttribute"),
                    $"Expected IsReadOnlyAttribute for {value}."
                );
            var isRecord =
                value is ObjectGenerateType.Record
                    or ObjectGenerateType.PartialRecord
                    or ObjectGenerateType.AbstractRecord
                    or ObjectGenerateType.AbstractPartialRecord
                    or ObjectGenerateType.SealedRecord
                    or ObjectGenerateType.SealedPartialRecord
                    or ObjectGenerateType.RecordStruct
                    or ObjectGenerateType.PartialRecordStruct
                    or ObjectGenerateType.ReadOnlyRecordStruct
                    or ObjectGenerateType.ReadOnlyPartialRecordStruct;
            if (isRecord)
                Assert.IsTrue(
                    type.GetMethod("<Clone>$", BindingFlags.Instance | BindingFlags.NonPublic) is not null
                        || type.GetMethod(
                            "PrintMembers",
                            BindingFlags.Instance | BindingFlags.NonPublic
                        ) is not null,
                    $"Expected record synthesis members for {value}."
                );
        }
    }

    [TestMethod]
    public void ObjectGenerateInfo_EnumInvalidCombinations_ShouldAllFailBeforeWriting()
    {
        var withConstructors = new ObjectGenerateInfo("BadEnum", ObjectGenerateType.Enum)
        {
            EnumMembers = ["A"],
            Constructors = [new ConstructorGenerateInfo("BadEnum")],
        };
        var withMembers = new ObjectGenerateInfo("BadEnum", ObjectGenerateType.Enum)
        {
            EnumMembers = ["A"],
        };
        withMembers.Members.Add(new FieldGenerateInfo("int", "Value"));
        var withNested = new ObjectGenerateInfo("BadEnum", ObjectGenerateType.Enum)
        {
            EnumMembers = ["A"],
            NestedObjects = [new ObjectGenerateInfo("Inner", ObjectGenerateType.Class)],
        };
        ObjectGenerateInfo[] invalid =
        [
            new("BadEnum", ObjectGenerateType.Enum)
            {
                EnumMembers = ["A"],
                IsUnsafe = true,
            },
            new("BadEnum", ObjectGenerateType.Enum)
            {
                EnumMembers = ["A"],
                PrimaryConstructorParams = [new ParameterGenerateInfo("int", "x")],
            },
            withConstructors,
            withMembers,
            withNested,
            new("BadEnum", ObjectGenerateType.Enum)
            {
                EnumMembers = ["A"],
                Constraints = [new GenericConstraintInfo("T", "class")],
            },
        ];

        using var output = new StringWriter();
        using var writer = new System.CodeDom.Compiler.IndentedTextWriter(output);
        foreach (var obj in invalid)
        {
            obj.Accessibility = Accessibility.Public;
            var error = Assert.Throws<InvalidOperationException>(() => obj.WriteTo(writer));
            StringAssert.Contains(error.Message, "Enum 'BadEnum'");
            Assert.AreEqual(string.Empty, output.ToString());
        }
    }
}
