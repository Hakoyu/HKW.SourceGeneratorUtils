#nullable enable

using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// String 扩展方法
/// </summary>
internal static class StringExtensions
{
    /// <summary>
    /// 将单个源码标识符转换为元数据名称
    /// </summary>
    internal static string GetIdentifierValue(this string name)
    {
        var token = SyntaxFactory.ParseToken(name);
        return token.IsKind(SyntaxKind.IdentifierToken) && token.FullSpan.Length == name.Length
            ? token.ValueText
            : name;
    }

    internal static string EscapeIdentifierIfKeyword(this string name)
    {
        return
            SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None
            || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None
            ? "@" + name
            : name;
    }

    /// <summary>
    /// 是全局名称
    /// </summary>
    /// <param name="typeFullName">类型名称</param>
    /// <returns>是否为全局名称</returns>
    public static bool IsGlobalName(this string? typeFullName)
    {
        return typeFullName is not null
            && typeFullName.StartsWith(GeneratorHelper.GlobalPrefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// 首字母小写
    /// </summary>
    /// <param name="str">字符串</param>
    /// <returns>首字母为小写的字符串</returns>
    public static string FirstLetterToLower(this string str)
    {
        if (string.IsNullOrWhiteSpace(str) || char.IsLower(str, 0))
            return str;
        var array = str.ToCharArray();
        array[0] = char.ToLowerInvariant(array[0]);
        return new string(array);
    }

    /// <summary>
    /// 将符号 &lt;&gt; 替换为 {}
    /// </summary>
    /// <param name="str">字符串</param>
    /// <returns>替换完成的字符串</returns>
    public static string ReplaceBraces(this string str)
    {
        if (string.IsNullOrEmpty(str))
            return str;
        var chars = str.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = chars[i] switch
            {
                '<' => '{',
                '>' => '}',
                _ => chars[i],
            };
        }
        return new string(chars);
    }

    /// <summary>
    /// 将符号 . 替换为 _
    /// </summary>
    /// <param name="str">字符串</param>
    /// <returns>替换完成的字符串</returns>
    public static string ReplaceDotToUnderline(this string str)
    {
        if (string.IsNullOrEmpty(str))
            return str;
        return str.Replace('.', '_');
    }

    private static readonly string[] LineSeparators = new[] { "\r\n", "\r", "\n" };

    /// <summary>
    /// 分割行
    /// </summary>
    /// <param name="str">字符串</param>
    /// <param name="options">设置</param>
    /// <returns>分割完成的字符串集合</returns>
    public static string[] SplitLine(
        this string? str,
        StringSplitOptions options = StringSplitOptions.None
    )
    {
        if (str is null || str.Length == 0)
            return Array.Empty<string>();
        return str.Split(LineSeparators, options);
    }
}
