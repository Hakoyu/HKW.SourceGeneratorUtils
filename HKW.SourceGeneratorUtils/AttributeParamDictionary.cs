#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 特性信息
/// </summary>
internal class AttributeInfo : AttributeParamDictionary
{
    /// <summary>
    /// 初始化特性信息
    /// </summary>
    /// <param name="attributeData">特性</param>
    /// <param name="comparer">键比较器, 默认为 StringComparer.Ordinal</param>
    public AttributeInfo(AttributeData attributeData, IEqualityComparer<string>? comparer = null)
        : base(attributeData, comparer)
    {
        Data = attributeData;
    }

    /// <summary>
    /// 特性数据
    /// </summary>
    public AttributeData Data { get; }
}

/// <summary>
/// 只读特性参数字典 (ParamName, ParamValue)
/// <para>注意: 若命名参数与构造函数参数同名 (按所用键比较器判定), 命名参数会覆盖对应构造参数; 数组类型参数请使用 GetParams / TryGetParams, 若需区分缺失参数与显式 null 数组可通过索引器或 TryGetValue 检查 AttributeParam.IsNullArray</para>
/// </summary>
internal class AttributeParamDictionary : IReadOnlyDictionary<string, AttributeParam>
{
    private readonly Dictionary<string, AttributeParam> _dictionary;

    /// <summary>
    /// 初始化特性参数字典
    /// </summary>
    /// <param name="attributeData">特性数据</param>
    /// <param name="comparer">键比较器, 默认为 StringComparer.Ordinal</param>
    public AttributeParamDictionary(
        AttributeData attributeData,
        IEqualityComparer<string>? comparer = null
    )
    {
        if (attributeData is null)
            throw new ArgumentNullException(nameof(attributeData));

        _dictionary = new Dictionary<string, AttributeParam>(comparer ?? StringComparer.Ordinal);

        if (attributeData.AttributeConstructor?.Parameters is { } constructorParams)
        {
            var count = Math.Min(
                constructorParams.Length,
                attributeData.ConstructorArguments.Length
            );
            for (var i = 0; i < count; i++)
            {
                var param = constructorParams[i];
                var arg = attributeData.ConstructorArguments[i];
                if (arg.Kind == TypedConstantKind.Error)
                    continue;

                _dictionary.TryAdd(param.Name, new AttributeParam(arg));
            }
        }

        var namedArguments = attributeData.NamedArguments;
        for (var i = 0; i < namedArguments.Length; i++)
        {
            var param = namedArguments[i];
            if (param.Value.Kind == TypedConstantKind.Error)
                continue;

            _dictionary[param.Key] = new AttributeParam(param.Value);
        }
    }

    /// <summary>
    /// 获取参数值
    /// </summary>
    /// <typeparam name="TValue">类型</typeparam>
    /// <param name="paramName">参数名称</param>
    /// <returns>参数值, 不存在时返回默认值</returns>
    public TValue GetParam<TValue>(string paramName)
    {
        return GetParamOrDefault<TValue>(paramName, default!);
    }

    /// <summary>
    /// 获取参数值
    /// </summary>
    /// <typeparam name="TValue">类型</typeparam>
    /// <param name="paramName">参数名称</param>
    /// <param name="defaultValue">默认值</param>
    /// <returns>参数值或默认值</returns>
    public TValue GetParamOrDefault<TValue>(string paramName, TValue defaultValue)
    {
        return TryGetParam<TValue>(paramName, out var paramValue) ? paramValue : defaultValue;
    }

    /// <summary>
    /// 获取参数数组
    /// </summary>
    /// <typeparam name="TValue">类型</typeparam>
    /// <param name="paramName">参数名称</param>
    /// <returns>数组或 null</returns>
    public TValue[]? GetParams<TValue>(string paramName)
    {
        if (
            _dictionary.TryGetValue(paramName, out var value) is false
            || value.Values is null
        )
            return null;

        var result = new TValue[value.Values.Length];
        for (var i = 0; i < value.Values.Length; i++)
        {
            if (TryConvertValue<TValue>(value.Values[i], out var converted) is false)
                return null;
            result[i] = converted;
        }
        return result;
    }

    /// <summary>
    /// 尝试获取参数值
    /// </summary>
    /// <typeparam name="TValue">类型</typeparam>
    /// <param name="paramName">参数名称</param>
    /// <param name="paramValue">参数值</param>
    /// <returns>是否存在且类型匹配</returns>
    public bool TryGetParam<TValue>(string paramName, out TValue paramValue)
    {
        if (
            _dictionary.TryGetValue(paramName, out var value) is false
            || value.IsArray
        )
        {
            paramValue = default!;
            return false;
        }

        return TryConvertValue(value.Value, out paramValue);
    }

    /// <summary>
    /// 尝试获取参数数组
    /// </summary>
    /// <typeparam name="TValue">类型</typeparam>
    /// <param name="paramName">参数名称</param>
    /// <param name="paramArray">参数数组</param>
    /// <returns>是否存在且为数组类型</returns>
    public bool TryGetParams<TValue>(string paramName, out TValue[] paramArray)
    {
        var values = GetParams<TValue>(paramName);
        if (values is null)
        {
            paramArray = Array.Empty<TValue>();
            return false;
        }

        paramArray = values;
        return true;
    }

    private static bool TryConvertValue<TValue>(object? rawValue, out TValue converted)
    {
        if (TryConvertValue(rawValue, typeof(TValue), out var result))
        {
            converted = result is null ? default! : (TValue)result;
            return true;
        }

        converted = default!;
        return false;
    }

    private static bool TryConvertValue(object? rawValue, Type targetType, out object? converted)
    {
        if (rawValue is null)
        {
            if (
                targetType.IsValueType is false
                || Nullable.GetUnderlyingType(targetType) is not null
            )
            {
                converted = null;
                return true;
            }

            converted = null;
            return false;
        }

        if (targetType.IsInstanceOfType(rawValue))
        {
            converted = rawValue;
            return true;
        }

        var underlyingType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (
            underlyingType.IsEnum
            && TryConvertToEnumIntegral(
                rawValue,
                Enum.GetUnderlyingType(underlyingType),
                out var numericValue
            )
        )
        {
            converted = Enum.ToObject(underlyingType, numericValue);
            return true;
        }

        if (
            targetType.IsArray
            && targetType.GetArrayRank() == 1
            && rawValue is object?[] rawArray
        )
        {
            var elementType = targetType.GetElementType()!;
            var typedArray = Array.CreateInstance(elementType, rawArray.Length);
            for (var i = 0; i < rawArray.Length; i++)
            {
                if (TryConvertValue(rawArray[i], elementType, out var elem) is false)
                {
                    converted = null;
                    return false;
                }
                typedArray.SetValue(elem, i);
            }

            converted = typedArray;
            return true;
        }

        converted = null;
        return false;
    }

    private static bool TryConvertToEnumIntegral(
        object rawValue,
        Type enumUnderlyingType,
        out object numericValue
    )
    {
        var rawType = rawValue.GetType();
        if (rawType.IsEnum)
            rawValue = Convert.ChangeType(rawValue, Enum.GetUnderlyingType(rawType));

        if (
            rawValue is not sbyte
            && rawValue is not byte
            && rawValue is not short
            && rawValue is not ushort
            && rawValue is not int
            && rawValue is not uint
            && rawValue is not long
            && rawValue is not ulong
        )
        {
            numericValue = default!;
            return false;
        }

        try
        {
            numericValue = Convert.ChangeType(rawValue, enumUnderlyingType);
            return true;
        }
        catch (OverflowException)
        {
            numericValue = default!;
            return false;
        }
    }

    #region IReadOnlyDictionary
    /// <inheritdoc/>
    public AttributeParam this[string key] => _dictionary[key];

    /// <inheritdoc/>
    public IEnumerable<string> Keys => _dictionary.Keys;

    /// <inheritdoc/>
    public IEnumerable<AttributeParam> Values => _dictionary.Values;

    /// <inheritdoc/>
    public int Count => _dictionary.Count;

    /// <inheritdoc/>
    public bool ContainsKey(string key)
    {
        return _dictionary.ContainsKey(key);
    }

    /// <inheritdoc/>
    public bool TryGetValue(string key, out AttributeParam value)
    {
        return _dictionary.TryGetValue(key, out value);
    }

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, AttributeParam>> GetEnumerator()
    {
        return _dictionary.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
    #endregion
}

/// <summary>
/// 特性参数值
/// </summary>
internal readonly struct AttributeParam
{
    /// <summary>
    /// 使用单个类型常量初始化特性参数值
    /// </summary>
    /// <param name="typedConstant">类型常量</param>
    public AttributeParam(TypedConstant typedConstant)
    {
        if (typedConstant.Kind == TypedConstantKind.Array)
        {
            Value = null;
            if (typedConstant.IsNull || typedConstant.Values.IsDefault)
            {
                Values = null;
                IsNullArray = true;
            }
            else
            {
                Values = ExtractArrayValues(typedConstant.Values);
                IsNullArray = false;
            }
        }
        else if (typedConstant.Kind == TypedConstantKind.Error)
        {
            Value = null;
            Values = null;
            IsNullArray = false;
        }
        else
        {
            Value = typedConstant.Value;
            Values = null;
            IsNullArray = false;
        }
    }

    /// <summary>
    /// 使用类型常量集合初始化数组特性参数值
    /// </summary>
    /// <param name="typedConstants">类型常量枚举</param>
    public AttributeParam(IEnumerable<TypedConstant>? typedConstants)
    {
        Value = null;
        if (typedConstants is null)
        {
            Values = null;
            IsNullArray = true;
        }
        else
        {
            Values = ExtractArrayValues(typedConstants);
            IsNullArray = false;
        }
    }

    /// <summary>
    /// 参数值
    /// </summary>
    public object? Value { get; }

    /// <summary>
    /// 参数值数组, 用于数组或 params 类型参数
    /// </summary>
    public object?[]? Values { get; }

    /// <summary>
    /// 是否为显式 null 的数组参数
    /// </summary>
    public bool IsNullArray { get; }

    /// <summary>
    /// 是否为数组参数 (包含显式 null 数组)
    /// </summary>
    public bool IsArray => Values is not null || IsNullArray;

    private static object?[] ExtractArrayValues(IEnumerable<TypedConstant> typedConstants)
    {
        var list = new List<object?>();
        foreach (var item in typedConstants)
        {
            if (item.Kind == TypedConstantKind.Error)
                continue;

            if (item.Kind == TypedConstantKind.Array)
            {
                list.Add(
                    item.IsNull || item.Values.IsDefault ? null : ExtractArrayValues(item.Values)
                );
            }
            else
            {
                list.Add(item.Value);
            }
        }
        return list.ToArray();
    }
}
