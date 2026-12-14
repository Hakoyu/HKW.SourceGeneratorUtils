#nullable enable

using System;
using System.Collections.Generic;
using System.Text;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// Type 扩展方法
/// </summary>
internal static class TypeExtensions
{
    /// <summary>
    /// 获取全名 (正确处理嵌套类型, 数组, 指针, 可空与泛型)
    /// </summary>
    /// <param name="type">类型</param>
    /// <returns>全名</returns>
    public static string GetFullName(this Type type)
    {
        return FormatTypeName(type, global: false);
    }

    /// <summary>
    /// 获取全局全名 (带 global:: 前缀)
    /// </summary>
    /// <param name="type">类型</param>
    /// <returns>全局全名</returns>
    public static string GetGlobalFullName(this Type type)
    {
        return FormatTypeName(type, global: true);
    }

    private static string FormatTypeName(Type type, bool global)
    {
        if (type is null)
            throw new ArgumentNullException(nameof(type));

        if (type.IsGenericParameter)
            return type.Name.EscapeIdentifierIfKeyword();

        if (type.IsByRef)
            return FormatTypeName(type.GetElementType()!, global);

        if (type.IsPointer)
            return FormatTypeName(type.GetElementType()!, global) + "*";

        if (type.IsArray)
        {
            var suffixes = new List<string>();
            var element = type;
            while (element.IsArray)
            {
                var rank = element.GetArrayRank();
                var commas = rank > 1 ? new string(',', rank - 1) : string.Empty;
                suffixes.Add($"[{commas}]");
                element = element.GetElementType()!;
            }

            var arraySb = new StringBuilder(FormatTypeName(element, global));
            for (var i = 0; i < suffixes.Count; i++)
                arraySb.Append(suffixes[i]);
            return arraySb.ToString();
        }

        if (Nullable.GetUnderlyingType(type) is { } underlyingType)
            return FormatTypeName(underlyingType, global) + "?";

        var chain = new Stack<Type>();
        var current = type;
        while (current is not null)
        {
            chain.Push(current);
            current = current.DeclaringType;
        }

        var allGenericArgs = type.IsGenericType ? type.GetGenericArguments() : Array.Empty<Type>();
        var argOffset = 0;

        var sb = new StringBuilder();
        if (global)
            sb.Append(GeneratorHelper.GlobalPrefix);

        if (string.IsNullOrEmpty(type.Namespace) is false)
        {
            foreach (var part in type.Namespace!.Split('.'))
                sb.Append(part.EscapeIdentifierIfKeyword()).Append('.');
        }

        var firstSegment = true;
        while (chain.Count > 0)
        {
            var segment = chain.Pop();
            if (firstSegment is false)
                sb.Append('.');
            firstSegment = false;

            var name = segment.Name;
            var tickIndex = name.IndexOf('`');
            var ownArity = 0;
            if (tickIndex >= 0)
            {
                int.TryParse(name.Substring(tickIndex + 1), out ownArity);
                name = name.Substring(0, tickIndex);
            }

            sb.Append(name.EscapeIdentifierIfKeyword());
            if (ownArity > 0 && argOffset + ownArity <= allGenericArgs.Length)
            {
                sb.Append('<');
                for (var i = 0; i < ownArity; i++)
                {
                    if (i > 0)
                        sb.Append(", ");
                    var genericArg = allGenericArgs[argOffset + i];
                    sb.Append(FormatTypeName(genericArg, global));
                }
                sb.Append('>');
                argOffset += ownArity;
            }
        }

        return sb.ToString();
    }
}
