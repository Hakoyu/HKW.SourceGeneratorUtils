#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 源生成器通用扩展方法
/// </summary>
internal static class SourceGeneratorExtensions
{
    /// <summary>
    /// 获取常量字符串
    /// </summary>
    /// <param name="expression">表达式</param>
    /// <param name="semanticModel">语义模型</param>
    /// <returns>字符串</returns>
    public static string? GetConstantString(
        this ExpressionSyntax expression,
        SemanticModel semanticModel
    )
    {
        var constant = semanticModel.GetConstantValue(expression);

        if (constant.HasValue is false)
            return null;

        return constant.Value as string;
    }

    /// <summary>
    /// 提取对象创建表达式 (同时兼容 new T(...) 与目标类型 new(...)) 的实参列表
    /// </summary>
    /// <param name="expression">表达式</param>
    /// <returns>实参列表, 若不是对象创建表达式则返回 null</returns>
    public static ArgumentListSyntax? GetObjectCreationArgumentList(
        this ExpressionSyntax? expression
    )
    {
        return expression switch
        {
            ImplicitObjectCreationExpressionSyntax implicitCreation =>
                implicitCreation.ArgumentList,
            ObjectCreationExpressionSyntax creation => creation.ArgumentList,
            _ => null,
        };
    }

    /// <summary>
    /// 提取内联数组或集合表达式 ([a, b], new[] { a, b }, new T[] { a, b }) 中的元素表达式列表
    /// </summary>
    /// <param name="expression">表达式</param>
    /// <returns>元素表达式序列; 若不是可静态解析的内联数组/集合表达式 (或包含展开元素 ..x) 则返回 null</returns>
    public static IReadOnlyList<ExpressionSyntax>? GetInlineArrayExpressions(
        this ExpressionSyntax? expression
    )
    {
        if (expression is CollectionExpressionSyntax collection)
        {
            var items = new List<ExpressionSyntax>(collection.Elements.Count);
            for (var i = 0; i < collection.Elements.Count; i++)
            {
                if (collection.Elements[i] is not ExpressionElementSyntax element)
                    return null;
                items.Add(element.Expression);
            }
            return items;
        }

        if (expression is ArrayCreationExpressionSyntax array)
        {
            if (array.Initializer is null)
                return null;
            return ToExpressionList(array.Initializer.Expressions);
        }

        if (expression is ImplicitArrayCreationExpressionSyntax implicitArray)
            return ToExpressionList(implicitArray.Initializer.Expressions);

        return null;
    }

    private static IReadOnlyList<ExpressionSyntax> ToExpressionList(
        SeparatedSyntaxList<ExpressionSyntax> expressions
    )
    {
        var list = new List<ExpressionSyntax>(expressions.Count);
        for (var i = 0; i < expressions.Count; i++)
            list.Add(expressions[i]);
        return list;
    }

    /// <summary>
    /// 从当前类型中查找第一个匹配成员
    /// </summary>
    /// <typeparam name="TMemberType">成员类型</typeparam>
    /// <param name="symbol">当前类型</param>
    /// <param name="memberName">成员名称</param>
    /// <returns>成员</returns>
    public static TMemberType? FindMember<TMemberType>(
        this INamedTypeSymbol symbol,
        string memberName
    )
        where TMemberType : ISymbol
    {
        return symbol.GetMembers(memberName).OfType<TMemberType>().FirstOrDefault();
    }

    /// <summary>
    /// 从当前类型中查找全部匹配成员 (适用于重载方法等场景)
    /// </summary>
    /// <typeparam name="TMemberType">成员类型</typeparam>
    /// <param name="symbol">当前类型</param>
    /// <param name="memberName">成员名称</param>
    /// <returns>匹配的成员序列</returns>
    public static IEnumerable<TMemberType> FindMembers<TMemberType>(
        this INamedTypeSymbol symbol,
        string memberName
    )
        where TMemberType : ISymbol
    {
        return symbol.GetMembers(memberName).OfType<TMemberType>();
    }

    /// <summary>
    /// 从当前类型以及基类 (若为接口则包含所有继承接口) 中查找第一个匹配成员
    /// </summary>
    /// <typeparam name="TMemberType">成员类型</typeparam>
    /// <param name="symbol">当前类型</param>
    /// <param name="memberName">成员名称</param>
    /// <returns>成员</returns>
    public static TMemberType? FindMemberIncludingBaseTypes<TMemberType>(
        this INamedTypeSymbol symbol,
        string memberName
    )
        where TMemberType : ISymbol
    {
        return FindMembersIncludingBaseTypes<TMemberType>(symbol, memberName).FirstOrDefault();
    }

    /// <summary>
    /// 从当前类型以及基类 (若为接口则包含所有继承接口) 中查找全部匹配成员
    /// </summary>
    /// <typeparam name="TMemberType">成员类型</typeparam>
    /// <param name="symbol">当前类型</param>
    /// <param name="memberName">成员名称</param>
    /// <returns>匹配的成员序列</returns>
    public static IEnumerable<TMemberType> FindMembersIncludingBaseTypes<TMemberType>(
        this INamedTypeSymbol symbol,
        string memberName
    )
        where TMemberType : ISymbol
    {
        if (symbol.TypeKind == TypeKind.Interface)
        {
            foreach (var item in symbol.GetMembers(memberName).OfType<TMemberType>())
                yield return item;

            var interfaces = symbol.AllInterfaces;
            for (var i = 0; i < interfaces.Length; i++)
            {
                foreach (var item in interfaces[i].GetMembers(memberName).OfType<TMemberType>())
                    yield return item;
            }
            yield break;
        }

        INamedTypeSymbol? current = symbol;
        while (current is not null)
        {
            foreach (var item in current.GetMembers(memberName).OfType<TMemberType>())
                yield return item;
            current = current.BaseType;
        }
    }

    /// <summary>
    /// 从修饰符列表解析完整 C# 可访问性 (支持 private protected 与 protected internal)
    /// </summary>
    /// <param name="syntaxes">修饰符标记列表</param>
    /// <returns>可访问性</returns>
    public static Accessibility GetAccessibility(this SyntaxTokenList syntaxes)
    {
        var hasPublic = false;
        var hasInternal = false;
        var hasProtected = false;
        var hasPrivate = false;

        foreach (var token in syntaxes)
        {
            switch (token.Kind())
            {
                case SyntaxKind.PublicKeyword:
                    hasPublic = true;
                    break;
                case SyntaxKind.InternalKeyword:
                    hasInternal = true;
                    break;
                case SyntaxKind.ProtectedKeyword:
                    hasProtected = true;
                    break;
                case SyntaxKind.PrivateKeyword:
                    hasPrivate = true;
                    break;
            }
        }

        if (hasPublic)
            return Accessibility.Public;
        if (hasProtected && hasInternal)
            return Accessibility.ProtectedOrInternal;
        if (hasPrivate && hasProtected)
            return Accessibility.ProtectedAndInternal;
        if (hasInternal)
            return Accessibility.Internal;
        if (hasProtected)
            return Accessibility.Protected;
        if (hasPrivate)
            return Accessibility.Private;
        return Accessibility.NotApplicable;
    }

    /// <summary>
    /// 检查修饰符列表是否包含 file 关键字
    /// </summary>
    /// <param name="syntaxes">修饰符标记列表</param>
    /// <returns>是否包含 file 修饰符</returns>
    public static bool HasFileModifier(this SyntaxTokenList syntaxes)
    {
        foreach (var token in syntaxes)
        {
            if (token.IsKind(SyntaxKind.FileKeyword))
                return true;
        }
        return false;
    }

#if NETSTANDARD2_0
    /// <summary>
    /// 尝试添加
    /// </summary>
    /// <typeparam name="TKey">键类型</typeparam>
    /// <typeparam name="TValue">值类型</typeparam>
    /// <param name="dictionary">字典</param>
    /// <param name="key">键</param>
    /// <param name="value">值</param>
    /// <returns>是否添加成功</returns>
    public static bool TryAdd<TKey, TValue>(
        this IDictionary<TKey, TValue> dictionary,
        TKey key,
        TValue value
    )
        where TKey : notnull
    {
        if (dictionary.TryGetValue(key, out _))
            return false;

        dictionary.Add(key, value);
        return true;
    }
#endif

    /// <summary>
    /// 转换为 C# 可访问性修饰符代码
    /// </summary>
    /// <param name="accessibility">可访问性</param>
    /// <returns>代码</returns>
    public static string ToCode(this Accessibility accessibility)
    {
        return accessibility switch
        {
            Accessibility.Private => "private",
            Accessibility.ProtectedAndInternal => "private protected",
            Accessibility.Protected => "protected",
            Accessibility.Internal => "internal",
            Accessibility.ProtectedOrInternal => "protected internal",
            Accessibility.Public => "public",
            _ => "",
        };
    }

    /// <summary>
    /// 转换为代码
    /// </summary>
    /// <param name="generateType">生成类型</param>
    /// <returns>代码</returns>
    public static string ToCode(this MethodGenerateType generateType)
    {
        return generateType switch
        {
            MethodGenerateType.Partial => "partial",
            MethodGenerateType.Override => "override",
            MethodGenerateType.Abstract => "abstract",
            MethodGenerateType.Virtual => "virtual",
            _ => "",
        };
    }

    /// <summary>
    /// 转换为代码
    /// </summary>
    /// <param name="generateType">参数类型</param>
    /// <returns>代码</returns>
    public static string ToCode(this ParameterGenerateType generateType)
    {
        return generateType switch
        {
            ParameterGenerateType.This => "this",
            ParameterGenerateType.Ref => "ref",
            ParameterGenerateType.Out => "out",
            ParameterGenerateType.In => "in",
            ParameterGenerateType.Params => "params",
            _ => "",
        };
    }

    /// <summary>
    /// 转换为代码
    /// </summary>
    /// <param name="generateType">生成类型</param>
    /// <returns>代码</returns>
    public static string ToCode(this PropertyMethodGenerateType generateType)
    {
        return generateType switch
        {
            PropertyMethodGenerateType.Get => "get",
            PropertyMethodGenerateType.Set => "set",
            PropertyMethodGenerateType.Init => "init",
            _ => throw new NotSupportedException(
                $"Unsupported property method type: {generateType}."
            ),
        };
    }

    /// <summary>
    /// 转换为代码
    /// </summary>
    /// <param name="generateType">生成类型</param>
    /// <returns>代码</returns>
    public static string ToCode(this PropertyGenerateType generateType)
    {
        return generateType switch
        {
            PropertyGenerateType.Partial => "partial",
            PropertyGenerateType.Virtual => "virtual",
            PropertyGenerateType.Override => "override",
            PropertyGenerateType.Abstract => "abstract",
            _ => "",
        };
    }

    /// <summary>
    /// 转换为代码
    /// </summary>
    /// <param name="generateType">生成类型</param>
    /// <returns>代码</returns>
    public static string ToCode(this ObjectGenerateType generateType)
    {
        return generateType switch
        {
            ObjectGenerateType.Class => "class",
            ObjectGenerateType.StaticClass => "static class",
            ObjectGenerateType.PartialClass => "partial class",
            ObjectGenerateType.StaticPartialClass => "static partial class",
            ObjectGenerateType.AbstractClass => "abstract class",
            ObjectGenerateType.AbstractPartialClass => "abstract partial class",
            ObjectGenerateType.SealedClass => "sealed class",
            ObjectGenerateType.SealedPartialClass => "sealed partial class",
            ObjectGenerateType.Struct => "struct",
            ObjectGenerateType.PartialStruct => "partial struct",
            ObjectGenerateType.ReadOnlyStruct => "readonly struct",
            ObjectGenerateType.ReadOnlyPartialStruct => "readonly partial struct",
            ObjectGenerateType.RefStruct => "ref struct",
            ObjectGenerateType.PartialRefStruct => "ref partial struct",
            ObjectGenerateType.ReadOnlyRefStruct => "readonly ref struct",
            ObjectGenerateType.ReadOnlyPartialRefStruct => "readonly ref partial struct",
            ObjectGenerateType.Record => "record",
            ObjectGenerateType.PartialRecord => "partial record",
            ObjectGenerateType.AbstractRecord => "abstract record",
            ObjectGenerateType.AbstractPartialRecord => "abstract partial record",
            ObjectGenerateType.SealedRecord => "sealed record",
            ObjectGenerateType.SealedPartialRecord => "sealed partial record",
            ObjectGenerateType.RecordStruct => "record struct",
            ObjectGenerateType.PartialRecordStruct => "partial record struct",
            ObjectGenerateType.ReadOnlyRecordStruct => "readonly record struct",
            ObjectGenerateType.ReadOnlyPartialRecordStruct => "readonly partial record struct",
            ObjectGenerateType.Interface => "interface",
            ObjectGenerateType.PartialInterface => "partial interface",
            ObjectGenerateType.Enum => "enum",
            _ => "",
        };
    }
}
