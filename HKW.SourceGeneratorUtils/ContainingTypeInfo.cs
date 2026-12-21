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
/// 外层嵌套类型声明的纯值信息 (用于增量模型缓存与生成嵌套类型 partial 包裹壳)
/// </summary>
internal readonly struct ContainingTypeInfo : IEquatable<ContainingTypeInfo>
{
    /// <summary>
    /// 初始化外层嵌套类型声明信息
    /// </summary>
    /// <param name="declarationHeader">类型声明头 (例如 public partial class Outer&lt;T&gt;)</param>
    /// <param name="constraintClauses">合并后的泛型约束子句 (可为空)</param>
    public ContainingTypeInfo(string declarationHeader, string constraintClauses = "")
    {
        if (string.IsNullOrWhiteSpace(declarationHeader))
        {
            throw new ArgumentException(
                "Declaration header cannot be null or whitespace.",
                nameof(declarationHeader)
            );
        }

        DeclarationHeader = declarationHeader;
        ConstraintClauses = constraintClauses ?? string.Empty;
    }

    /// <summary>
    /// 类型声明头
    /// </summary>
    public string DeclarationHeader { get; }

    /// <summary>
    /// 泛型约束子句
    /// </summary>
    public string ConstraintClauses { get; }

    /// <summary>
    /// 从目标类型符号提取所有外层嵌套类型声明 (按由外到内顺序排列)
    /// </summary>
    /// <param name="symbol">目标类型符号</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>外层嵌套类型声明数组</returns>
    public static EquatableArray<ContainingTypeInfo> FromSymbol(
        INamedTypeSymbol symbol,
        CancellationToken cancellationToken = default
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));

        if (symbol.ContainingType is null)
            return EquatableArray<ContainingTypeInfo>.Empty;

        var list = new List<ContainingTypeInfo>();
        for (
            var containing = symbol.ContainingType;
            containing is not null;
            containing = containing.ContainingType
        )
        {
            TypeDeclarationSyntax? firstDecl = null;
            var isFile = false;
            var isUnsafe = false;
            foreach (var syntaxRef in containing.DeclaringSyntaxReferences)
            {
                if (syntaxRef.GetSyntax(cancellationToken) is not TypeDeclarationSyntax decl)
                    continue;
                firstDecl ??= decl;
                if (decl.Modifiers.HasFileModifier())
                    isFile = true;
                if (decl.Modifiers.Any(SyntaxKind.UnsafeKeyword))
                    isUnsafe = true;
            }

            if (isFile)
            {
                throw new InvalidOperationException(
                    $"Containing type '{containing.ToDisplayString()}' is file-local ('file' modifier) and cannot be extended with a partial declaration in another generated source file."
                );
            }

            var keyword = GetTypeDeclarationKeyword(containing);
            var accessibility = containing.DeclaredAccessibility.ToCode();

            var modifiers = string.IsNullOrEmpty(accessibility)
                ? string.Empty
                : accessibility + " ";
            if (isUnsafe)
                modifiers += "unsafe ";
            if (containing.IsStatic)
                modifiers += "static ";
            else if (containing.IsAbstract && containing.TypeKind == TypeKind.Class)
                modifiers += "abstract ";
            else if (containing.IsReadOnly && containing.TypeKind == TypeKind.Struct)
                modifiers += "readonly ";

            if (containing.IsRefLikeType && containing.TypeKind == TypeKind.Struct)
                modifiers += "ref ";

            var typeParams = BuildTypeParameterList(containing);
            var header =
                $"{modifiers}partial {keyword} {containing.Name.EscapeIdentifierIfKeyword()}{typeParams}";
            var constraints = containing.GetAllConstraintClauses(cancellationToken);

            list.Add(new ContainingTypeInfo(header, constraints));
        }

        list.Reverse();
        return new EquatableArray<ContainingTypeInfo>(list);
    }

    /// <inheritdoc/>
    public bool Equals(ContainingTypeInfo other)
    {
        return string.Equals(DeclarationHeader, other.DeclarationHeader, StringComparison.Ordinal)
            && string.Equals(ConstraintClauses, other.ConstraintClauses, StringComparison.Ordinal);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        return obj is ContainingTypeInfo other && Equals(other);
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        return HashCodeHelper.Combine(DeclarationHeader, ConstraintClauses);
    }

    /// <summary>
    /// 相等比较运算符
    /// </summary>
    public static bool operator ==(ContainingTypeInfo left, ContainingTypeInfo right)
    {
        return left.Equals(right);
    }

    /// <summary>
    /// 不相等比较运算符
    /// </summary>
    public static bool operator !=(ContainingTypeInfo left, ContainingTypeInfo right)
    {
        return left.Equals(right) is false;
    }

    private static string GetTypeDeclarationKeyword(INamedTypeSymbol symbol)
    {
        return symbol.TypeKind switch
        {
            TypeKind.Struct => symbol.IsRecord ? "record struct" : "struct",
            TypeKind.Interface => "interface",
            _ => symbol.IsRecord ? "record class" : "class",
        };
    }

    private static string BuildTypeParameterList(INamedTypeSymbol symbol)
    {
        if (symbol.TypeParameters.Length == 0)
            return string.Empty;

        var parts = new string[symbol.TypeParameters.Length];
        for (var i = 0; i < symbol.TypeParameters.Length; i++)
        {
            var param = symbol.TypeParameters[i];
            var variance = param.Variance switch
            {
                VarianceKind.In => "in ",
                VarianceKind.Out => "out ",
                _ => string.Empty,
            };
            parts[i] = variance + param.Name.EscapeIdentifierIfKeyword();
        }
        return $"<{string.Join(", ", parts)}>";
    }
}
