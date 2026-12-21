#nullable enable

using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// AttributeData 扩展方法
/// </summary>
internal static class AttributeDataExtensions
{
    /// <summary>
    /// 获取特性参数值
    /// </summary>
    /// <param name="attributeData">特性数据</param>
    /// <param name="comparer">键比较器, 默认为 StringComparer.Ordinal</param>
    /// <returns>特性参数字典</returns>
    public static AttributeInfo? GetInfo(
        this AttributeData? attributeData,
        IEqualityComparer<string>? comparer = null
    )
    {
        return attributeData is null ? null : new AttributeInfo(attributeData, comparer);
    }

    /// <summary>
    /// 安全获取特性应用处的源码位置 (无法解析源码位置时回退到 fallback 或 Location.None)
    /// </summary>
    /// <param name="attributeData">特性数据</param>
    /// <param name="fallback">备用位置</param>
    /// <returns>源码位置</returns>
    public static Location GetSafeLocation(
        this AttributeData? attributeData,
        Location? fallback = null
    )
    {
        if (attributeData?.ApplicationSyntaxReference is { } syntaxReference)
            return syntaxReference.SyntaxTree.GetLocation(syntaxReference.Span);
        return fallback ?? Location.None;
    }
}
