using System.Collections.Immutable;
using HKW.SourceGeneratorUtils;

namespace HKW.SourceGeneratorUtilsTest;

[TestClass]
public sealed class HashCodeAndEquatableArrayTests
{
    [TestMethod]
    public void HashCodeHelper_ShouldBeDeterministicAndMatchBuilder()
    {
        var h1 = HashCodeHelper.Combine(1);
        Assert.AreEqual(h1, HashCodeHelper.Combine(1));

        var h2 = HashCodeHelper.Combine("a", 2);
        var b2 = new HashCodeBuilder();
        b2.Add("a");
        b2.Add(2);
        Assert.AreEqual(h2, b2.ToHashCode());

        var h8 = HashCodeHelper.Combine(1, 2, 3, 4, 5, 6, 7, 8);
        var b8 = new HashCodeBuilder();
        for (var i = 1; i <= 8; i++)
            b8.Add(i);
        Assert.AreEqual(h8, b8.ToHashCode());

        // 顺序不同哈希应不同
        Assert.AreNotEqual(
            HashCodeHelper.Combine("alpha", "beta"),
            HashCodeHelper.Combine("beta", "alpha")
        );

        // 负值输入不会导致逻辑错误且保持确定性
        var negHash = HashCodeHelper.Combine(int.MinValue, -1, -42);
        Assert.AreEqual(negHash, HashCodeHelper.Combine(int.MinValue, -1, -42));

        Assert.AreEqual(0, HashCodeHelper.Combine((object?[]?)null));
        Assert.AreEqual(0, HashCodeHelper.Combine<int>((int[]?)null));
        Assert.AreEqual(0, HashCodeHelper.CombineSequence<int>(null));
        Assert.AreEqual(
            HashCodeHelper.Combine(10, 20, 30),
            HashCodeHelper.CombineSequence(new[] { 10, 20, 30 })
        );
    }

    [TestMethod]
    public void HashCodeBuilder_AddWithComparerAndAddRange_ShouldWork()
    {
        var b1 = new HashCodeBuilder();
        b1.Add("Hello", StringComparer.OrdinalIgnoreCase);
        b1.AddRange(new[] { 1, 2, 3 });

        var b2 = new HashCodeBuilder();
        b2.Add("HELLO", StringComparer.OrdinalIgnoreCase);
        b2.AddRange(new[] { 1, 2, 3 });

        Assert.AreEqual(b1.ToHashCode(), b2.ToHashCode());
    }

    [TestMethod]
    public void EquatableArray_ShouldSupportValueEqualityAndDefaultSafety()
    {
        EquatableArray<string> defaultArr = default;
        Assert.IsTrue(defaultArr.IsEmpty);
        Assert.AreEqual(0, defaultArr.Count);
        Assert.AreEqual(EquatableArray<string>.Empty, defaultArr);
        Assert.AreEqual(0, defaultArr.GetHashCode());

        var a = new EquatableArray<int>(new[] { 1, 2, 3 });
        var b = ImmutableArray.Create(1, 2, 3).ToEquatableArray();
        var c = new[] { 1, 2, 4 }.ToEquatableArray();

        Assert.IsTrue(a == b);
        Assert.IsFalse(a != b);
        Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
        Assert.IsTrue(a != c);
        Assert.AreEqual(2, a[1]);
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, a.ToArray());
    }

    [TestMethod]
    public void HashCodeBuilder_AddRange_ShouldDistinguishSplitBoundariesAndNullVsZero()
    {
        var split1 = new HashCodeBuilder();
        split1.AddRange(new[] { 1, 2 });
        split1.AddRange(new[] { 3 });

        var split2 = new HashCodeBuilder();
        split2.AddRange(new[] { 1 });
        split2.AddRange(new[] { 2, 3 });

        Assert.AreNotEqual(split1.ToHashCode(), split2.ToHashCode());

        var nullRange = new HashCodeBuilder();
        nullRange.AddRange<int>(null);

        var zeroRange = new HashCodeBuilder();
        zeroRange.AddRange(new[] { 0 });

        var emptyRange = new HashCodeBuilder();
        emptyRange.AddRange(Array.Empty<int>());

        Assert.AreNotEqual(nullRange.ToHashCode(), zeroRange.ToHashCode());
        Assert.AreNotEqual(nullRange.ToHashCode(), emptyRange.ToHashCode());
    }

    [TestMethod]
    public void ComputeDeterministicStringHash_ShouldReturnFixedStableValues()
    {
        Assert.AreEqual(0u, HashCodeHelper.ComputeDeterministicStringHash(null));
        Assert.AreEqual(0u, HashCodeHelper.ComputeDeterministicStringHash(string.Empty));

        var h1 = HashCodeHelper.ComputeDeterministicStringHash("Demo_VeryLong_TypeName_v1");
        var h2 = HashCodeHelper.ComputeDeterministicStringHash("Demo_VeryLong_TypeName_v1");
        var h3 = HashCodeHelper.ComputeDeterministicStringHash("Demo_VeryLong_TypeName_v2");
        Assert.AreEqual(h1, h2);
        Assert.AreNotEqual(h1, h3);

        // 固定常量回归断言, 确保算法跨进程/跨平台完全确定 (221741044 = 0x0D377FF4)
        Assert.AreEqual(
            0x0D377FF4u,
            HashCodeHelper.ComputeDeterministicStringHash("HKW.SourceGeneratorUtils")
        );
    }
}
