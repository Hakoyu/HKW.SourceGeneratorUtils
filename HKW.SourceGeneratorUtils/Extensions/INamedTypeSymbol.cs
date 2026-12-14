#nullable enable

using System;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// INamedTypeSymbol 与 ISymbol 可访问性扩展方法
/// </summary>
internal static class INamedTypeSymbolExtensions
{
    /// <summary>
    /// 获取多个符号之间的最低有效可访问性 (忽略 NotApplicable, Protected 与 Internal 的交集为 ProtectedAndInternal)
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="otherSymbols">其他符号</param>
    /// <returns>最低可访问性</returns>
    public static Accessibility GetLowestAccessibility(
        this ISymbol symbol,
        params ISymbol[] otherSymbols
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));

        var result = symbol.DeclaredAccessibility;
        if (otherSymbols is null)
            return result;

        foreach (var other in otherSymbols)
        {
            if (other is null)
                continue;
            result = CombineAccessibility(result, other.DeclaredAccessibility);
        }
        return result;
    }

    /// <summary>
    /// 获取符号及其所有外层嵌套类型的最低有效可访问性
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <returns>有效可访问性</returns>
    public static Accessibility GetEffectiveAccessibility(this ISymbol symbol)
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));

        var result = symbol.DeclaredAccessibility;
        var containingType = symbol.ContainingType;
        while (containingType is not null)
        {
            result = CombineAccessibility(result, containingType.DeclaredAccessibility);
            containingType = containingType.ContainingType;
        }
        return result;
    }

    /// <summary>
    /// 计算两个可访问性的更严格交集
    /// </summary>
    /// <param name="first">第一个可访问性</param>
    /// <param name="second">第二个可访问性</param>
    /// <returns>更严格的可访问性</returns>
    public static Accessibility CombineAccessibility(Accessibility first, Accessibility second)
    {
        if (first == Accessibility.NotApplicable)
            return second;
        if (second == Accessibility.NotApplicable)
            return first;

        if (
            (first == Accessibility.Protected && second == Accessibility.Internal)
            || (first == Accessibility.Internal && second == Accessibility.Protected)
        )
            return Accessibility.ProtectedAndInternal;

        return first < second ? first : second;
    }
}
