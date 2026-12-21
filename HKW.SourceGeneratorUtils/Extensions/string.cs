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
        return name.EscapeIdentifier(includeContextualKeywords: true);
    }

    /// <summary>
    /// 若字符串为 C# 关键字, 则添加 @ 前缀进行转义 (默认仅转义保留关键字, 可选包含上下文关键字)
    /// </summary>
    /// <param name="identifier">标识符名称</param>
    /// <param name="includeContextualKeywords">是否同时转义上下文关键字</param>
    /// <returns>转义后的标识符</returns>
    public static string EscapeIdentifier(
        this string identifier,
        bool includeContextualKeywords = false
    )
    {
        if (string.IsNullOrEmpty(identifier) || identifier[0] == '@')
            return identifier;

        if (SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None)
            return "@" + identifier;

        if (
            includeContextualKeywords
            && SyntaxFacts.GetContextualKeywordKind(identifier) != SyntaxKind.None
        )
            return "@" + identifier;

        return identifier;
    }

    /// <summary>
    /// 逐段转义成员访问路径中的 C# 保留关键字 (保留段尾 ! 空包容运算符与 ? 空条件运算符)
    /// </summary>
    /// <param name="accessPath">成员访问路径 (例如 User?.class!.event)</param>
    /// <param name="includeContextualKeywords">是否同时转义上下文关键字</param>
    /// <returns>转义后的成员访问路径</returns>
    public static string EscapeAccessPath(
        this string accessPath,
        bool includeContextualKeywords = false
    )
    {
        if (string.IsNullOrEmpty(accessPath))
            return accessPath;

        if (accessPath.IndexOf('.') < 0)
            return EscapeAccessPathSegment(accessPath, includeContextualKeywords);

        var segments = accessPath.Split('.');
        for (var i = 0; i < segments.Length; i++)
            segments[i] = EscapeAccessPathSegment(segments[i], includeContextualKeywords);
        return string.Join(".", segments);
    }

    private static string EscapeAccessPathSegment(string segment, bool includeContextualKeywords)
    {
        if (string.IsNullOrEmpty(segment))
            return segment;

        var end = segment.Length;
        while (end > 0 && (segment[end - 1] == '!' || segment[end - 1] == '?'))
            end--;

        if (end == segment.Length)
            return segment.EscapeIdentifier(includeContextualKeywords);

        var core = segment.Substring(0, end).EscapeIdentifier(includeContextualKeywords);
        return core + segment.Substring(end);
    }

    /// <summary>
    /// 将任意字符串 (如程序集名, 类型名片段) 净化为合法的 C# 标识符 (非法字符替换为 _, 首字符为数字时前置 _)
    /// </summary>
    /// <param name="value">原始字符串</param>
    /// <param name="fallback">输入为 null 或空字符串时的默认返回值</param>
    /// <returns>合法 C# 标识符</returns>
    public static string SanitizeIdentifier(this string? value, string fallback = "_")
    {
        if (string.IsNullOrEmpty(value))
            return string.IsNullOrEmpty(fallback) ? "_" : fallback;

        var chars = new char[value!.Length];
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            chars[i] = char.IsLetterOrDigit(c) || c == '_' ? c : '_';
        }
        var sanitized = new string(chars);
        if (char.IsDigit(sanitized[0]))
            sanitized = "_" + sanitized;
        return sanitized;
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
