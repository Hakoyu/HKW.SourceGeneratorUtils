#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// INamedTypeSymbol 与 ISymbol 可访问性及声明分析扩展方法
/// </summary>
internal static class INamedTypeSymbolExtensions
{
    /// <summary>
    /// 判断当前语法节点是否为符号的首个声明 (适用于 CreateSyntaxProvider 对分部类型去重)
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="syntax">当前语法节点</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>是否为首个声明</returns>
    public static bool IsFirstDeclaration(
        this ISymbol symbol,
        SyntaxNode syntax,
        CancellationToken cancellationToken = default
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));
        if (syntax is null)
            throw new ArgumentNullException(nameof(syntax));

        var refs = symbol.DeclaringSyntaxReferences;
        if (refs.IsDefaultOrEmpty)
            return false;

        var first = refs[0];
        if (ReferenceEquals(first.SyntaxTree, syntax.SyntaxTree) && first.Span.Equals(syntax.Span))
            return true;

        return ReferenceEquals(first.GetSyntax(cancellationToken), syntax);
    }

    /// <summary>
    /// 判断当前类型声明是否为首个携带指定特性集合的声明 (适用于 ForAttributeWithMetadataName 对分部类型去重)
    /// </summary>
    /// <param name="symbol">类型符号</param>
    /// <param name="syntax">当前类型声明节点</param>
    /// <param name="attributes">匹配的特性集合</param>
    /// <returns>是否为首个带该特性的声明</returns>
    public static bool IsPrimaryAttributeDeclaration(
        this INamedTypeSymbol symbol,
        TypeDeclarationSyntax syntax,
        IReadOnlyCollection<AttributeData> attributes
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));
        if (syntax is null)
            throw new ArgumentNullException(nameof(syntax));
        if (attributes is null)
            throw new ArgumentNullException(nameof(attributes));
        if (attributes.Count == 0)
            return false;

        foreach (var declaration in symbol.DeclaringSyntaxReferences)
        {
            var hasAttribute = false;
            foreach (var attribute in attributes)
            {
                if (
                    attribute.ApplicationSyntaxReference is { } reference
                    && ReferenceEquals(reference.SyntaxTree, declaration.SyntaxTree)
                    && declaration.Span.Contains(reference.Span)
                )
                {
                    hasAttribute = true;
                    break;
                }
            }
            if (hasAttribute is false)
                continue;

            return ReferenceEquals(declaration.SyntaxTree, syntax.SyntaxTree)
                && declaration.Span.Equals(syntax.Span);
        }
        return false;
    }

    /// <summary>
    /// 检查类型 (可选含所有外层嵌套类型) 的全部声明是否均为 partial; 若存在非 partial 声明则返回首个违规标识符位置
    /// </summary>
    /// <param name="symbol">类型符号</param>
    /// <param name="includeContainingTypes">是否同时检查所有外层嵌套类型</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>首个非 partial 声明的标识符位置; 若全部为 partial 则返回 null</returns>
    public static Location? FindNonPartialDeclarationLocation(
        this INamedTypeSymbol symbol,
        bool includeContainingTypes = true,
        CancellationToken cancellationToken = default
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));

        for (var current = symbol; current is not null; current = current.ContainingType)
        {
            if (current.DeclaringSyntaxReferences.IsDefaultOrEmpty)
                return Location.None;

            foreach (var syntaxRef in current.DeclaringSyntaxReferences)
            {
                var node = syntaxRef.GetSyntax(cancellationToken);
                if (node is not TypeDeclarationSyntax decl)
                    return node.GetLocation();

                if (decl.Modifiers.Any(SyntaxKind.PartialKeyword) is false)
                    return decl.Identifier.GetLocation();
            }

            if (includeContainingTypes is false)
                break;
        }
        return null;
    }

    /// <summary>
    /// 检查类型 (可选含所有外层嵌套类型) 的全部声明是否均为 partial
    /// </summary>
    /// <param name="symbol">类型符号</param>
    /// <param name="includeContainingTypes">是否同时检查所有外层嵌套类型</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>是否全部为 partial</returns>
    public static bool IsAllPartial(
        this INamedTypeSymbol symbol,
        bool includeContainingTypes = true,
        CancellationToken cancellationToken = default
    )
    {
        return FindNonPartialDeclarationLocation(symbol, includeContainingTypes, cancellationToken)
            is null;
    }

    /// <summary>
    /// 判断类型是否可在指定编译中通过可访问的无参构造函数实例化
    /// </summary>
    /// <param name="type">类型符号</param>
    /// <param name="compilation">当前编译</param>
    /// <returns>是否可无参实例化</returns>
    public static bool HasAccessibleParameterlessConstructor(
        this INamedTypeSymbol type,
        Compilation compilation
    )
    {
        if (type is null)
            throw new ArgumentNullException(nameof(type));
        if (compilation is null)
            throw new ArgumentNullException(nameof(compilation));

        if (
            type.IsAbstract
            || type.IsUnboundGenericType
            || (type.TypeKind != TypeKind.Class && type.TypeKind != TypeKind.Struct)
            || type.IsAccessibleFromAssembly(compilation) is false
        )
            return false;

        foreach (var ctor in type.InstanceConstructors)
        {
            if (ctor.Parameters.Length == 0 && ctor.IsAccessibleFromAssembly(compilation))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 收集类型所有分部声明所在编译单元及外层命名空间的 using 指令 (保序去重, 跳过 global using)
    /// </summary>
    /// <param name="symbol">类型符号</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>去重后的 using 指令文本列表</returns>
    public static IReadOnlyList<string> GetAllUsings(
        this INamedTypeSymbol symbol,
        CancellationToken cancellationToken = default
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));

        var usings = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var syntaxRef in symbol.DeclaringSyntaxReferences)
        {
            var syntax = syntaxRef.GetSyntax(cancellationToken);
            if (syntax.SyntaxTree.GetRoot(cancellationToken) is CompilationUnitSyntax cu)
                CollectUsings(cu.Usings, usings, seen);

            var namespaceScopes = new Stack<BaseNamespaceDeclarationSyntax>();
            for (var parent = syntax.Parent; parent is not null; parent = parent.Parent)
            {
                if (parent is BaseNamespaceDeclarationSyntax nsDecl)
                    namespaceScopes.Push(nsDecl);
            }

            while (namespaceScopes.Count > 0)
                CollectUsings(namespaceScopes.Pop().Usings, usings, seen);
        }
        return usings;
    }

    private static void CollectUsings(
        SyntaxList<UsingDirectiveSyntax> directives,
        List<string> destination,
        HashSet<string> seen
    )
    {
        for (var i = 0; i < directives.Count; i++)
        {
            var directive = directives[i];
            if (directive.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
                continue;

            var text = directive.WithoutTrivia().NormalizeWhitespace().ToFullString();
            if (seen.Add(text))
                destination.Add(text);
        }
    }

    /// <summary>
    /// 合并类型所有分部声明中的泛型约束子句 (按类型参数聚合去重, 避免跨分部声明重复同一 where T : ...)
    /// </summary>
    /// <param name="symbol">类型符号</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>合并后的泛型约束字符串</returns>
    public static string GetAllConstraintClauses(
        this INamedTypeSymbol symbol,
        CancellationToken cancellationToken = default
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));

        var paramOrder = new List<string>();
        var constraintsByParam = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var seenByParam = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var syntaxRef in symbol.DeclaringSyntaxReferences)
        {
            if (
                syntaxRef.GetSyntax(cancellationToken) is not TypeDeclarationSyntax decl
                || decl.ConstraintClauses.Count == 0
            )
                continue;

            foreach (var clause in decl.ConstraintClauses)
            {
                var rawParamName = clause.Name.Identifier.ValueText;
                var displayParamName = rawParamName.EscapeIdentifierIfKeyword();
                if (constraintsByParam.TryGetValue(displayParamName, out var items) is false)
                {
                    items = new List<string>();
                    constraintsByParam.Add(displayParamName, items);
                    seenByParam.Add(displayParamName, new HashSet<string>(StringComparer.Ordinal));
                    paramOrder.Add(displayParamName);
                }

                var seenSet = seenByParam[displayParamName];
                foreach (var constraint in clause.Constraints)
                {
                    var normalized = constraint
                        .WithoutTrivia()
                        .NormalizeWhitespace()
                        .ToFullString();
                    if (seenSet.Add(normalized))
                        items.Add(normalized);
                }
            }
        }

        if (paramOrder.Count == 0)
            return string.Empty;

        var formattedClauses = new string[paramOrder.Count];
        for (var i = 0; i < paramOrder.Count; i++)
        {
            var paramName = paramOrder[i];
            formattedClauses[i] =
                $"where {paramName} : {string.Join(", ", constraintsByParam[paramName])}";
        }
        return string.Join(" ", formattedClauses);
    }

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
