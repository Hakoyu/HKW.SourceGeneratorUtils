#nullable enable

using System;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// IPropertySymbol 扩展方法
/// </summary>
internal static class IPropertySymbolExtensions
{
    /// <summary>
    /// 判断属性是否为自动实现属性 (同时支持源码分析与元数据程序集中的编译器生成后备字段)
    /// </summary>
    /// <param name="propertySymbol">属性符号</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>是否为自动属性</returns>
    public static bool IsAutoProperty(
        this IPropertySymbol propertySymbol,
        CancellationToken cancellationToken = default
    )
    {
        if (propertySymbol is null)
            throw new ArgumentNullException(nameof(propertySymbol));

        if (
            propertySymbol.IsIndexer
            || propertySymbol.IsAbstract
            || propertySymbol.ContainingType?.TypeKind == TypeKind.Interface
            || propertySymbol.GetMethod is null
        )
            return false;

        // C# 13 分部属性: 定义部 GetMethod.IsPartialDefinition 为 true (兼容 Roslyn 4.8+);
        // 若已提供实现部则编译器生成的后备字段关联在 PartialImplementationPart 对应的属性符号上
        if (propertySymbol.GetMethod.IsPartialDefinition)
        {
            var implGet = propertySymbol.GetMethod.PartialImplementationPart;
            if (implGet?.AssociatedSymbol is not IPropertySymbol implProperty)
                return false;
            propertySymbol = implProperty;
        }

        // Roslyn 对所有自动属性 (含源码声明与元数据程序集) 均会在 ContainingType 中合成隐式后备字段并设置 AssociatedSymbol
        if (propertySymbol.ContainingType is { } containingType)
        {
            var members = containingType.GetMembers();
            for (var i = 0; i < members.Length; i++)
            {
                if (
                    members[i] is IFieldSymbol field
                    && field.IsImplicitlyDeclared
                    && SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, propertySymbol)
                )
                    return true;
            }
            return false;
        }

        return false;
    }

    /// <summary>
    /// 获取 Get 方法体内容 (块体返回内部语句, 表达式体返回 return 或 throw 语句)
    /// </summary>
    /// <param name="propertySymbol">属性</param>
    /// <returns>属性 Get 方法内容, 若不可用则返回 null</returns>
    public static string? GetGetMethodContent(this IPropertySymbol propertySymbol)
    {
        var getMethod = propertySymbol.GetMethod;
        if (getMethod is null)
            return null;

        var content = ExtractGetMethodContent(getMethod);
        if (content is not null)
            return content;

        if (getMethod.PartialImplementationPart is not null)
            return ExtractGetMethodContent(getMethod.PartialImplementationPart);

        return null;
    }

    private static string? ExtractGetMethodContent(IMethodSymbol getMethod)
    {
        if (getMethod.DeclaringSyntaxReferences.IsDefaultOrEmpty)
            return null;

        foreach (var syntaxRef in getMethod.DeclaringSyntaxReferences)
        {
            var syntax = syntaxRef.GetSyntax();
            if (syntax is AccessorDeclarationSyntax { Body: { } body })
                return FormatBlockStatements(body);

            var arrow = syntax switch
            {
                AccessorDeclarationSyntax accessor => accessor.ExpressionBody,
                ArrowExpressionClauseSyntax clause => clause,
                PropertyDeclarationSyntax property => property.ExpressionBody,
                IndexerDeclarationSyntax indexer => indexer.ExpressionBody,
                _ => null,
            };
            if (arrow is not null)
            {
                var expression = arrow.Expression;
                return expression is ThrowExpressionSyntax
                    ? $"{expression};"
                    : $"return {expression};";
            }
        }

        return null;
    }

    /// <summary>
    /// 尝试获取 Get 方法字符串
    /// </summary>
    /// <param name="propertySymbol">属性</param>
    /// <param name="getMethodStr">Get 方法字符串</param>
    /// <returns>是否获取成功</returns>
    public static bool TryGetGetMethodContent(
        this IPropertySymbol propertySymbol,
        out string getMethodStr
    )
    {
        getMethodStr = GetGetMethodContent(propertySymbol)!;
        return getMethodStr is not null;
    }

    private static string FormatBlockStatements(BlockSyntax block)
    {
        if (block.Statements.Count == 0)
            return string.Empty;

        var rawLines = new System.Collections.Generic.List<string>();
        for (var i = 0; i < block.Statements.Count; i++)
        {
            rawLines.AddRange(block.Statements[i].SplitCodeLines());
        }

        var start = 0;
        while (start < rawLines.Count && string.IsNullOrWhiteSpace(rawLines[start]))
            start++;

        var end = rawLines.Count - 1;
        while (end >= start && string.IsNullOrWhiteSpace(rawLines[end]))
            end--;

        if (start > end)
            return string.Empty;

        var minIndent = int.MaxValue;
        for (var i = start; i <= end; i++)
        {
            var line = rawLines[i];
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var indent = 0;
            while (indent < line.Length && (line[indent] == ' ' || line[indent] == '\t'))
                indent++;

            if (indent < minIndent)
                minIndent = indent;
        }

        if (minIndent == int.MaxValue)
            minIndent = 0;

        var sb = new StringBuilder();
        for (var i = start; i <= end; i++)
        {
            if (i > start)
                sb.AppendLine();

            var line = rawLines[i];
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var trimmedEnd = line.TrimEnd();
            sb.Append(
                trimmedEnd.Length > minIndent
                    ? trimmedEnd.Substring(minIndent)
                    : trimmedEnd.TrimStart()
            );
        }
        return sb.ToString();
    }
}
