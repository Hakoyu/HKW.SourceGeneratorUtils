#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 具备值相等语义的不可变数组包装器, 用于 IIncrementalGenerator 增量管线模型缓存比较
/// </summary>
/// <typeparam name="T">元素类型</typeparam>
internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IReadOnlyList<T>
    where T : IEquatable<T>
{
    private readonly ImmutableArray<T> _array;

    /// <summary>
    /// 空数组实例
    /// </summary>
    public static EquatableArray<T> Empty => new EquatableArray<T>(ImmutableArray<T>.Empty);

    /// <summary>
    /// 使用不可变数组初始化
    /// </summary>
    /// <param name="array">不可变数组</param>
    public EquatableArray(ImmutableArray<T> array)
    {
        _array = array.IsDefault ? ImmutableArray<T>.Empty : array;
    }

    /// <summary>
    /// 使用数组初始化
    /// </summary>
    /// <param name="items">元素数组</param>
    public EquatableArray(T[]? items)
    {
        _array = items is null || items.Length == 0
            ? ImmutableArray<T>.Empty
            : ImmutableArray.Create(items);
    }

    /// <summary>
    /// 使用序列初始化
    /// </summary>
    /// <param name="items">元素序列</param>
    public EquatableArray(IEnumerable<T>? items)
    {
        _array = items is null ? ImmutableArray<T>.Empty : items.ToImmutableArray();
    }

    /// <summary>
    /// 获取底层不可变数组
    /// </summary>
    public ImmutableArray<T> Array => _array.IsDefault ? ImmutableArray<T>.Empty : _array;

    /// <inheritdoc/>
    public int Count => Array.Length;

    /// <summary>
    /// 是否为空
    /// </summary>
    public bool IsEmpty => Count == 0;

    /// <inheritdoc/>
    public T this[int index] => Array[index];

    /// <inheritdoc/>
    public bool Equals(EquatableArray<T> other)
    {
        var left = Array;
        var right = other.Array;

        if (left.Length != right.Length)
            return false;

        for (var i = 0; i < left.Length; i++)
        {
            var a = left[i];
            var b = right[i];
            if (a is null && b is null)
                continue;
            if (a is null || b is null || a.Equals(b) is false)
                return false;
        }

        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        return obj is EquatableArray<T> other && Equals(other);
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var array = Array;
        if (array.IsEmpty)
            return 0;

        var builder = new HashCodeBuilder();
        for (var i = 0; i < array.Length; i++)
            builder.Add(array[i]);
        return builder.ToHashCode();
    }

    /// <summary>
    /// 获取值类型枚举器
    /// </summary>
    /// <returns>枚举器</returns>
    public ImmutableArray<T>.Enumerator GetEnumerator()
    {
        return Array.GetEnumerator();
    }

    IEnumerator<T> IEnumerable<T>.GetEnumerator()
    {
        return ((IEnumerable<T>)Array).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return ((IEnumerable)Array).GetEnumerator();
    }

    /// <summary>
    /// 从 ImmutableArray 隐式转换
    /// </summary>
    public static implicit operator EquatableArray<T>(ImmutableArray<T> array)
    {
        return new EquatableArray<T>(array);
    }

    /// <summary>
    /// 隐式转换为 ImmutableArray
    /// </summary>
    public static implicit operator ImmutableArray<T>(EquatableArray<T> array)
    {
        return array.Array;
    }

    /// <summary>
    /// 相等比较运算符
    /// </summary>
    public static bool operator ==(EquatableArray<T> left, EquatableArray<T> right)
    {
        return left.Equals(right);
    }

    /// <summary>
    /// 不相等比较运算符
    /// </summary>
    public static bool operator !=(EquatableArray<T> left, EquatableArray<T> right)
    {
        return left.Equals(right) is false;
    }
}

/// <summary>
/// EquatableArray 扩展方法
/// </summary>
internal static class EquatableArrayExtensions
{
    /// <summary>
    /// 转换为 EquatableArray
    /// </summary>
    /// <typeparam name="T">元素类型</typeparam>
    /// <param name="source">源序列</param>
    /// <returns>具备值相等语义的数组</returns>
    public static EquatableArray<T> ToEquatableArray<T>(this IEnumerable<T>? source)
        where T : IEquatable<T>
    {
        return new EquatableArray<T>(source);
    }

    /// <summary>
    /// 转换为 EquatableArray
    /// </summary>
    /// <typeparam name="T">元素类型</typeparam>
    /// <param name="source">不可变数组</param>
    /// <returns>具备值相等语义的数组</returns>
    public static EquatableArray<T> ToEquatableArray<T>(this ImmutableArray<T> source)
        where T : IEquatable<T>
    {
        return new EquatableArray<T>(source);
    }
}
