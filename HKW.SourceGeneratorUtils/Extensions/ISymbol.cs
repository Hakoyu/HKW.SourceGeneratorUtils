#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// ISymbol 扩展方法
/// </summary>
internal static class ISymbolExtensions
{
    /// <summary>
    /// 符号比较
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="otherSymbol">另一个符号</param>
    /// <returns>是否相等</returns>
    public static bool SymbolEquals(this ISymbol? symbol, ISymbol? otherSymbol)
    {
        return SymbolEqualityComparer.Default.Equals(symbol, otherSymbol);
    }

    /// <summary>
    /// 安全获取符号的首个有效源码位置 (无有效源码位置时回退到 fallback 或 Location.None)
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="fallback">备用位置</param>
    /// <returns>源码位置</returns>
    public static Location GetSafeLocation(this ISymbol? symbol, Location? fallback = null)
    {
        if (symbol is not null && symbol.Locations.IsDefaultOrEmpty is false)
        {
            for (var i = 0; i < symbol.Locations.Length; i++)
            {
                var location = symbol.Locations[i];
                if (location is not null && location != Location.None && location.IsInSource)
                    return location;
            }
            var first = symbol.Locations[0];
            if (first is not null && first != Location.None)
                return first;
        }
        return fallback ?? Location.None;
    }

    /// <summary>
    /// 判断符号 (含其所有外层嵌套类型) 对指定编译的程序集是否可访问 (基于 Compilation.IsSymbolAccessibleWithin, 兼容 InternalsVisibleTo)
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="compilation">当前编译</param>
    /// <returns>是否可访问</returns>
    public static bool IsAccessibleFromAssembly(this ISymbol symbol, Compilation compilation)
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));
        if (compilation is null)
            throw new ArgumentNullException(nameof(compilation));

        return compilation.IsSymbolAccessibleWithin(symbol, compilation.Assembly);
    }

    /// <summary>
    /// 含有特性
    /// </summary>
    /// <param name="symbol">符号类型</param>
    /// <param name="attributeTypeFullName">特性名称</param>
    /// <returns>是否含有特性</returns>
    public static bool HasAttribute(this ISymbol symbol, string attributeTypeFullName)
    {
        return GetFirstAttribute(symbol, attributeTypeFullName) is not null;
    }

    /// <summary>
    /// 按符号匹配判断是否含有特性 (推荐热路径使用)
    /// </summary>
    /// <param name="symbol">符号类型</param>
    /// <param name="attributeTypeSymbol">特性类型符号</param>
    /// <returns>是否含有特性</returns>
    public static bool HasAttribute(this ISymbol symbol, INamedTypeSymbol attributeTypeSymbol)
    {
        return GetFirstAttribute(symbol, attributeTypeSymbol) is not null;
    }

    /// <summary>
    /// 获取第一个特性数据
    /// </summary>
    /// <param name="symbol">符号类型</param>
    /// <param name="attributeTypeFullName">特性名称</param>
    /// <returns>特性数据</returns>
    public static AttributeData? GetFirstAttribute(
        this ISymbol symbol,
        string attributeTypeFullName
    )
    {
        var normalized = ITypeSymbolExtensions.NormalizeTypeNameForComparison(
            attributeTypeFullName,
            out var isGlobal
        );
        var attributes = symbol.GetAttributes();
        for (var i = 0; i < attributes.Length; i++)
        {
            var attr = attributes[i];
            if (
                attr.AttributeClass is not null
                && ITypeSymbolExtensions.MatchesTypeName(attr.AttributeClass, normalized, isGlobal)
            )
                return attr;
        }
        return null;
    }

    /// <summary>
    /// 按符号匹配获取第一个特性数据 (推荐热路径使用, 避免字符串分配)
    /// </summary>
    /// <param name="symbol">符号类型</param>
    /// <param name="attributeTypeSymbol">特性类型符号 (支持开放泛型特性定义)</param>
    /// <returns>特性数据</returns>
    public static AttributeData? GetFirstAttribute(
        this ISymbol symbol,
        INamedTypeSymbol attributeTypeSymbol
    )
    {
        if (attributeTypeSymbol is null)
            throw new ArgumentNullException(nameof(attributeTypeSymbol));

        var matchOriginalDefinition =
            attributeTypeSymbol.IsUnboundGenericType
            || SymbolEqualityComparer.Default.Equals(
                attributeTypeSymbol,
                attributeTypeSymbol.OriginalDefinition
            );
        var targetDefinition = attributeTypeSymbol.OriginalDefinition;
        var attributes = symbol.GetAttributes();
        for (var i = 0; i < attributes.Length; i++)
        {
            var attr = attributes[i];
            var attrClass = attr.AttributeClass;
            if (attrClass is null)
                continue;
            if (SymbolEqualityComparer.Default.Equals(attrClass, attributeTypeSymbol))
                return attr;
            if (
                matchOriginalDefinition
                && SymbolEqualityComparer.Default.Equals(
                    attrClass.OriginalDefinition,
                    targetDefinition
                )
            )
                return attr;
        }
        return null;
    }

    /// <summary>
    /// 获取匹配指定名称的全部特性数据
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="attributeTypeFullName">特性名称</param>
    /// <returns>匹配的特性序列</returns>
    public static IEnumerable<AttributeData> GetAttributes(
        this ISymbol symbol,
        string attributeTypeFullName
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));
        if (attributeTypeFullName is null)
            throw new ArgumentNullException(nameof(attributeTypeFullName));

        var normalized = ITypeSymbolExtensions.NormalizeTypeNameForComparison(
            attributeTypeFullName,
            out var isGlobal
        );
        return GetAttributesCore(symbol, normalized, isGlobal);
    }

    private static IEnumerable<AttributeData> GetAttributesCore(
        ISymbol symbol,
        string normalized,
        bool isGlobal
    )
    {
        var attributes = symbol.GetAttributes();
        for (var i = 0; i < attributes.Length; i++)
        {
            var attr = attributes[i];
            if (
                attr.AttributeClass is not null
                && ITypeSymbolExtensions.MatchesTypeName(attr.AttributeClass, normalized, isGlobal)
            )
                yield return attr;
        }
    }

    /// <summary>
    /// 按符号匹配获取全部特性数据 (支持开放泛型特性定义)
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="attributeTypeSymbol">特性类型符号</param>
    /// <returns>匹配的特性序列</returns>
    public static IEnumerable<AttributeData> GetAttributes(
        this ISymbol symbol,
        INamedTypeSymbol attributeTypeSymbol
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));
        if (attributeTypeSymbol is null)
            throw new ArgumentNullException(nameof(attributeTypeSymbol));

        var matchOriginalDefinition =
            attributeTypeSymbol.IsUnboundGenericType
            || SymbolEqualityComparer.Default.Equals(
                attributeTypeSymbol,
                attributeTypeSymbol.OriginalDefinition
            );
        var targetDefinition = attributeTypeSymbol.OriginalDefinition;
        return GetAttributesBySymbolCore(
            symbol,
            attributeTypeSymbol,
            matchOriginalDefinition,
            targetDefinition
        );
    }

    private static IEnumerable<AttributeData> GetAttributesBySymbolCore(
        ISymbol symbol,
        INamedTypeSymbol attributeTypeSymbol,
        bool matchOriginalDefinition,
        INamedTypeSymbol targetDefinition
    )
    {
        var attributes = symbol.GetAttributes();
        for (var i = 0; i < attributes.Length; i++)
        {
            var attr = attributes[i];
            var attrClass = attr.AttributeClass;
            if (attrClass is null)
                continue;
            if (SymbolEqualityComparer.Default.Equals(attrClass, attributeTypeSymbol))
            {
                yield return attr;
                continue;
            }
            if (
                matchOriginalDefinition
                && SymbolEqualityComparer.Default.Equals(
                    attrClass.OriginalDefinition,
                    targetDefinition
                )
            )
                yield return attr;
        }
    }

    /// <summary>
    /// 尝试获取第一个特性数据
    /// </summary>
    /// <param name="symbol">符号类型</param>
    /// <param name="attributeTypeFullName">特性名称</param>
    /// <param name="attributeData">特性数据</param>
    /// <returns>是否获取成功</returns>
    public static bool TryGetFirstAttribute(
        this ISymbol symbol,
        string attributeTypeFullName,
        out AttributeData attributeData
    )
    {
        attributeData = GetFirstAttribute(symbol, attributeTypeFullName)!;
        return attributeData is not null;
    }

    /// <summary>
    /// 按符号匹配尝试获取第一个特性数据
    /// </summary>
    /// <param name="symbol">符号类型</param>
    /// <param name="attributeTypeSymbol">特性类型符号</param>
    /// <param name="attributeData">特性数据</param>
    /// <returns>是否获取成功</returns>
    public static bool TryGetFirstAttribute(
        this ISymbol symbol,
        INamedTypeSymbol attributeTypeSymbol,
        out AttributeData attributeData
    )
    {
        attributeData = GetFirstAttribute(symbol, attributeTypeSymbol)!;
        return attributeData is not null;
    }
}
