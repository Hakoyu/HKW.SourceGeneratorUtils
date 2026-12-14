#nullable enable

using System.Collections.Generic;

namespace HKW.SourceGeneratorUtils;

#pragma warning disable S2436
/// <summary>
/// 哈希码合并与跨进程确定性字符串哈希工具 (适用于 netstandard2.0 增量源生成器模型)
/// <para>注意: Combine / HashCodeBuilder 使用 EqualityComparer&lt;T&gt;.Default.GetHashCode, 适用于单进程内增量模型比较与字典查找; 若需跨进程/跨机器一致的字符串哈希 (如截断 HintName), 请使用 ComputeDeterministicStringHash</para>
/// </summary>
internal static class HashCodeHelper
{
    internal const uint Seed = 2166136261u;
    internal const uint Prime = 16777619u;

    /// <summary>
    /// 计算跨进程, 跨平台确定性的 32 位字符串哈希 (按 UTF-16 字符逐个混合 FNV-1a 并终结混淆, 不依赖进程随机化的 string.GetHashCode)
    /// </summary>
    /// <param name="value">输入字符串</param>
    /// <returns>确定性 32 位无符号哈希值</returns>
    public static uint ComputeDeterministicStringHash(string? value)
    {
        if (value is null || value.Length == 0)
            return 0u;

        unchecked
        {
            var hash = Seed;
            for (var i = 0; i < value.Length; i++)
            {
                var ch = value[i];
                hash ^= (byte)(ch & 0xFF);
                hash *= Prime;
                hash ^= (byte)(ch >> 8);
                hash *= Prime;
            }

            hash += (uint)(value.Length * 2);
            hash ^= hash >> 16;
            hash *= 0x85EBCA6Bu;
            hash ^= hash >> 13;
            hash *= 0xC2B2AE35u;
            hash ^= hash >> 16;
            return hash;
        }
    }

    /// <summary>
    /// 合并单个值的哈希码
    /// </summary>
    /// <typeparam name="T1">值 1 的类型</typeparam>
    /// <param name="value1">值 1</param>
    /// <returns>合并后的哈希值</returns>
    public static int Combine<T1>(T1 value1)
    {
        var hash = Seed;
        hash = Mix(hash, GetHashCode(value1));
        return Finish(hash, 1);
    }

    /// <summary>
    /// 合并两个值的哈希码
    /// </summary>
    /// <typeparam name="T1">值 1 的类型</typeparam>
    /// <typeparam name="T2">值 2 的类型</typeparam>
    /// <param name="value1">值 1</param>
    /// <param name="value2">值 2</param>
    /// <returns>合并后的哈希值</returns>
    public static int Combine<T1, T2>(T1 value1, T2 value2)
    {
        var hash = Seed;
        hash = Mix(hash, GetHashCode(value1));
        hash = Mix(hash, GetHashCode(value2));
        return Finish(hash, 2);
    }

    /// <summary>
    /// 合并三个值的哈希码
    /// </summary>
    /// <typeparam name="T1">值 1 的类型</typeparam>
    /// <typeparam name="T2">值 2 的类型</typeparam>
    /// <typeparam name="T3">值 3 的类型</typeparam>
    /// <param name="value1">值 1</param>
    /// <param name="value2">值 2</param>
    /// <param name="value3">值 3</param>
    /// <returns>合并后的哈希值</returns>
    public static int Combine<T1, T2, T3>(T1 value1, T2 value2, T3 value3)
    {
        var hash = Seed;
        hash = Mix(hash, GetHashCode(value1));
        hash = Mix(hash, GetHashCode(value2));
        hash = Mix(hash, GetHashCode(value3));
        return Finish(hash, 3);
    }

    /// <summary>
    /// 合并四个值的哈希码
    /// </summary>
    /// <typeparam name="T1">值 1 的类型</typeparam>
    /// <typeparam name="T2">值 2 的类型</typeparam>
    /// <typeparam name="T3">值 3 的类型</typeparam>
    /// <typeparam name="T4">值 4 的类型</typeparam>
    /// <param name="value1">值 1</param>
    /// <param name="value2">值 2</param>
    /// <param name="value3">值 3</param>
    /// <param name="value4">值 4</param>
    /// <returns>合并后的哈希值</returns>
    public static int Combine<T1, T2, T3, T4>(T1 value1, T2 value2, T3 value3, T4 value4)
    {
        var hash = Seed;
        hash = Mix(hash, GetHashCode(value1));
        hash = Mix(hash, GetHashCode(value2));
        hash = Mix(hash, GetHashCode(value3));
        hash = Mix(hash, GetHashCode(value4));
        return Finish(hash, 4);
    }

    /// <summary>
    /// 合并五个值的哈希码
    /// </summary>
    /// <typeparam name="T1">值 1 的类型</typeparam>
    /// <typeparam name="T2">值 2 的类型</typeparam>
    /// <typeparam name="T3">值 3 的类型</typeparam>
    /// <typeparam name="T4">值 4 的类型</typeparam>
    /// <typeparam name="T5">值 5 的类型</typeparam>
    /// <param name="value1">值 1</param>
    /// <param name="value2">值 2</param>
    /// <param name="value3">值 3</param>
    /// <param name="value4">值 4</param>
    /// <param name="value5">值 5</param>
    /// <returns>合并后的哈希值</returns>
    public static int Combine<T1, T2, T3, T4, T5>(
        T1 value1,
        T2 value2,
        T3 value3,
        T4 value4,
        T5 value5
    )
    {
        var hash = Seed;
        hash = Mix(hash, GetHashCode(value1));
        hash = Mix(hash, GetHashCode(value2));
        hash = Mix(hash, GetHashCode(value3));
        hash = Mix(hash, GetHashCode(value4));
        hash = Mix(hash, GetHashCode(value5));
        return Finish(hash, 5);
    }

    /// <summary>
    /// 合并六个值的哈希码
    /// </summary>
    /// <typeparam name="T1">值 1 的类型</typeparam>
    /// <typeparam name="T2">值 2 的类型</typeparam>
    /// <typeparam name="T3">值 3 的类型</typeparam>
    /// <typeparam name="T4">值 4 的类型</typeparam>
    /// <typeparam name="T5">值 5 的类型</typeparam>
    /// <typeparam name="T6">值 6 的类型</typeparam>
    /// <param name="value1">值 1</param>
    /// <param name="value2">值 2</param>
    /// <param name="value3">值 3</param>
    /// <param name="value4">值 4</param>
    /// <param name="value5">值 5</param>
    /// <param name="value6">值 6</param>
    /// <returns>合并后的哈希值</returns>
    public static int Combine<T1, T2, T3, T4, T5, T6>(
        T1 value1,
        T2 value2,
        T3 value3,
        T4 value4,
        T5 value5,
        T6 value6
    )
    {
        var hash = Seed;
        hash = Mix(hash, GetHashCode(value1));
        hash = Mix(hash, GetHashCode(value2));
        hash = Mix(hash, GetHashCode(value3));
        hash = Mix(hash, GetHashCode(value4));
        hash = Mix(hash, GetHashCode(value5));
        hash = Mix(hash, GetHashCode(value6));
        return Finish(hash, 6);
    }

    /// <summary>
    /// 合并七个值的哈希码
    /// </summary>
    /// <typeparam name="T1">值 1 的类型</typeparam>
    /// <typeparam name="T2">值 2 的类型</typeparam>
    /// <typeparam name="T3">值 3 的类型</typeparam>
    /// <typeparam name="T4">值 4 的类型</typeparam>
    /// <typeparam name="T5">值 5 的类型</typeparam>
    /// <typeparam name="T6">值 6 的类型</typeparam>
    /// <typeparam name="T7">值 7 的类型</typeparam>
    /// <param name="value1">值 1</param>
    /// <param name="value2">值 2</param>
    /// <param name="value3">值 3</param>
    /// <param name="value4">值 4</param>
    /// <param name="value5">值 5</param>
    /// <param name="value6">值 6</param>
    /// <param name="value7">值 7</param>
    /// <returns>合并后的哈希值</returns>
    public static int Combine<T1, T2, T3, T4, T5, T6, T7>(
        T1 value1,
        T2 value2,
        T3 value3,
        T4 value4,
        T5 value5,
        T6 value6,
        T7 value7
    )
    {
        var hash = Seed;
        hash = Mix(hash, GetHashCode(value1));
        hash = Mix(hash, GetHashCode(value2));
        hash = Mix(hash, GetHashCode(value3));
        hash = Mix(hash, GetHashCode(value4));
        hash = Mix(hash, GetHashCode(value5));
        hash = Mix(hash, GetHashCode(value6));
        hash = Mix(hash, GetHashCode(value7));
        return Finish(hash, 7);
    }

#pragma warning disable S107
    /// <summary>
    /// 合并八个值的哈希码
    /// </summary>
    /// <typeparam name="T1">值 1 的类型</typeparam>
    /// <typeparam name="T2">值 2 的类型</typeparam>
    /// <typeparam name="T3">值 3 的类型</typeparam>
    /// <typeparam name="T4">值 4 的类型</typeparam>
    /// <typeparam name="T5">值 5 的类型</typeparam>
    /// <typeparam name="T6">值 6 的类型</typeparam>
    /// <typeparam name="T7">值 7 的类型</typeparam>
    /// <typeparam name="T8">值 8 的类型</typeparam>
    /// <param name="value1">值 1</param>
    /// <param name="value2">值 2</param>
    /// <param name="value3">值 3</param>
    /// <param name="value4">值 4</param>
    /// <param name="value5">值 5</param>
    /// <param name="value6">值 6</param>
    /// <param name="value7">值 7</param>
    /// <param name="value8">值 8</param>
    /// <returns>合并后的哈希值</returns>
    public static int Combine<T1, T2, T3, T4, T5, T6, T7, T8>(
        T1 value1,
        T2 value2,
        T3 value3,
        T4 value4,
        T5 value5,
        T6 value6,
        T7 value7,
        T8 value8
    )
#pragma warning restore S107
    {
        var hash = Seed;
        hash = Mix(hash, GetHashCode(value1));
        hash = Mix(hash, GetHashCode(value2));
        hash = Mix(hash, GetHashCode(value3));
        hash = Mix(hash, GetHashCode(value4));
        hash = Mix(hash, GetHashCode(value5));
        hash = Mix(hash, GetHashCode(value6));
        hash = Mix(hash, GetHashCode(value7));
        hash = Mix(hash, GetHashCode(value8));
        return Finish(hash, 8);
    }

    /// <summary>
    /// 合并对象数组中所有值的哈希码
    /// </summary>
    /// <param name="values">要合并的对象数组</param>
    /// <returns>合并后的哈希值; 如果 <paramref name="values"/> 为 <see langword="null"/>, 则返回 0</returns>
    public static int Combine(params object?[]? values)
    {
        if (values is null)
            return 0;

        var hash = Seed;
        foreach (var value in values)
            hash = Mix(hash, value is null ? 0 : value.GetHashCode());

        return Finish(hash, values.Length);
    }

    /// <summary>
    /// 合并泛型数组中所有值的哈希码
    /// </summary>
    /// <typeparam name="T">数组元素的类型</typeparam>
    /// <param name="values">要合并的值数组</param>
    /// <returns>合并后的哈希值; 如果 <paramref name="values"/> 为 <see langword="null"/>, 则返回 0</returns>
    public static int Combine<T>(params T[]? values)
    {
        if (values is null)
            return 0;

        var hash = Seed;
        foreach (var value in values)
            hash = Mix(hash, GetHashCode(value));

        return Finish(hash, values.Length);
    }

    /// <summary>
    /// 合并序列中所有值的哈希码
    /// </summary>
    /// <typeparam name="T">序列元素的类型</typeparam>
    /// <param name="values">要合并的值序列</param>
    /// <returns>合并后的哈希值; 如果 <paramref name="values"/> 为 <see langword="null"/>, 则返回 0</returns>
    public static int CombineSequence<T>(IEnumerable<T>? values)
    {
        if (values is null)
            return 0;

        var hash = Seed;
        var count = 0;
        foreach (var value in values)
        {
            hash = Mix(hash, GetHashCode(value));
            count++;
        }

        return Finish(hash, count);
    }

    internal static int GetHashCode<T>(T value)
    {
        if (value is null)
            return 0;

        return EqualityComparer<T>.Default.GetHashCode(value);
    }

    internal static uint Mix(uint hash, int value)
    {
        unchecked
        {
            return (hash ^ (uint)value) * Prime;
        }
    }

    internal static int Finish(uint hash, int count)
    {
        unchecked
        {
            hash += (uint)(count * 4);
            hash ^= hash >> 16;
            hash *= 0x85EBCA6Bu;
            hash ^= hash >> 13;
            hash *= 0xC2B2AE35u;
            hash ^= hash >> 16;
            return (int)hash;
        }
    }
}

/// <summary>
/// 零分配增量哈希码构造器 (可变结构体, 切勿声明为 readonly 字段或按值传参以免丢失更新)
/// </summary>
internal struct HashCodeBuilder
{
    private uint _hash;
    private int _count;
    private bool _initialized;

    /// <summary>
    /// 添加一个值到哈希计算中
    /// </summary>
    /// <typeparam name="T">值类型</typeparam>
    /// <param name="value">值</param>
    public void Add<T>(T value)
    {
        EnsureInitialized();
        _hash = HashCodeHelper.Mix(_hash, HashCodeHelper.GetHashCode(value));
        _count++;
    }

    /// <summary>
    /// 使用指定比较器添加一个值到哈希计算中
    /// </summary>
    /// <typeparam name="T">值类型</typeparam>
    /// <param name="value">值</param>
    /// <param name="comparer">比较器</param>
    public void Add<T>(T value, IEqualityComparer<T>? comparer)
    {
        EnsureInitialized();
        var itemHash = value is null
            ? 0
            : (comparer ?? EqualityComparer<T>.Default).GetHashCode(value);
        _hash = HashCodeHelper.Mix(_hash, itemHash);
        _count++;
    }

    /// <summary>
    /// 添加序列中的所有元素到哈希计算中 (混入序列边界与长度以区分不同切分及 null 序列)
    /// </summary>
    /// <typeparam name="T">元素类型</typeparam>
    /// <param name="values">值序列</param>
    public void AddRange<T>(IEnumerable<T>? values)
    {
        EnsureInitialized();
        if (values is null)
        {
            _hash = HashCodeHelper.Mix(_hash, -1);
            _count++;
            return;
        }

        var rangeCount = 0;
        foreach (var value in values)
        {
            _hash = HashCodeHelper.Mix(_hash, HashCodeHelper.GetHashCode(value));
            _count++;
            rangeCount++;
        }

        _hash = HashCodeHelper.Mix(_hash, rangeCount);
        _count++;
    }

    /// <summary>
    /// 计算并返回最终哈希码
    /// </summary>
    /// <returns>哈希码</returns>
    public readonly int ToHashCode()
    {
        var hash = _initialized ? _hash : HashCodeHelper.Seed;
        return HashCodeHelper.Finish(hash, _count);
    }

    private void EnsureInitialized()
    {
        if (_initialized is false)
        {
            _hash = HashCodeHelper.Seed;
            _initialized = true;
        }
    }
}
#pragma warning restore S2436
