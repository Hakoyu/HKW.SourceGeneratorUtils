#nullable enable

using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// IndentedTextWriter 扩展方法
/// </summary>
internal static class IndentedTextWriterExtensions
{
    internal static void WriteDefaultAttributes(
        this IndentedTextWriter writer,
        IReadOnlyList<AttributeGenerateInfo>? overrides,
        GeneratorContext? context,
        bool isField = false
    )
    {
        if (overrides is not null)
        {
            writer.WriteLineCollection(overrides);
            return;
        }
        if (context is null)
            return;

        // 直接写入不可变文本, 避免为每个成员创建默认特性构建器和数组
        writer.WriteLine(context.GeneratedCodeAttributeName);
        if (isField)
            writer.WriteLine(GeneratorHelper.DebuggerBrowsableNeverAttributeName);
    }

    // 只按语法空白中的换行分段, 保留字面量内部的空白和换行符.
    internal static IEnumerable<string> SplitCodeLines(this SyntaxNode node)
    {
        var text = node.ToFullString();
        var start = 0;
        foreach (var trivia in node.DescendantTrivia(n => n is not InterpolatedStringExpressionSyntax))
        {
            if (trivia.IsKind(SyntaxKind.EndOfLineTrivia) is false)
                continue;

            var end = trivia.SpanStart - node.FullSpan.Start;
            yield return text.Substring(start, end - start);
            start = end + trivia.Span.Length;
        }
        // 语句/节点的尾随 EndOfLineTrivia 已在循环中消费, 仅当仍有剩余文本时输出尾段,
        // 避免每个多行语句后追加一个多余空行; 源码中的真实空行仍由后续语句的 leading trivia 保留
        if (start < text.Length)
            yield return text.Substring(start);
    }

    internal static void WriteCodeLines(this IndentedTextWriter writer, IReadOnlyList<string> contents)
    {
        // 多个条目可能共同组成一个字面量, 此时需要按完整正文解析.
        if (contents.Count > 1)
        {
            foreach (var content in contents)
            {
                if (content.IndexOf('"') >= 0)
                {
                    writer.WriteCodeLines(string.Join(writer.NewLine, contents));
                    return;
                }
            }
        }
        foreach (var content in contents)
        {
            if (content.Length == 0)
                writer.WriteLineNoTabs(string.Empty);
            else
                writer.WriteCodeLines(content);
        }
    }

    internal static void WriteCodeLines(this IndentedTextWriter writer, string content)
    {
        if (content.IndexOf('"') < 0 || (content.IndexOf('\n') < 0 && content.IndexOf('\r') < 0))
        {
            writer.WriteLineCollection(content.SplitLine());
            return;
        }

        foreach (var line in SyntaxFactory.ParseCompilationUnit(content).SplitCodeLines())
        {
            if (line.Length == 0)
                writer.WriteLineNoTabs(string.Empty);
            else
                writer.WriteLine(line);
        }
    }

    /// <summary>
    /// 写入信息
    /// </summary>
    /// <param name="writer">写入器</param>
    /// <param name="info">成员信息</param>
    /// <param name="context">可选源生成器上下文</param>
    public static void WriteInfo(
        this IndentedTextWriter writer,
        IMemberGenerateInfo info,
        GeneratorContext? context = null
    )
    {
        info.WriteTo(writer, context);
    }

    /// <summary>
    /// 写入信息
    /// </summary>
    /// <param name="writer">写入器</param>
    /// <param name="info">对象信息</param>
    /// <param name="context">可选源生成器上下文</param>
    public static void WriteInfo(
        this IndentedTextWriter writer,
        ObjectGenerateInfo info,
        GeneratorContext? context = null
    )
    {
        info.WriteTo(writer, context);
    }

    /// <summary>
    /// 写入集合
    /// </summary>
    /// <typeparam name="T">项目类型</typeparam>
    /// <param name="writer">写入器</param>
    /// <param name="collection">集合</param>
    /// <param name="separator">分隔符</param>
    /// <param name="toString">转换为字符串</param>
    public static void WriteCollection<T>(
        this IndentedTextWriter writer,
        IReadOnlyCollection<T>? collection,
        string separator = "",
        Func<T, string>? toString = null
    )
    {
        if (collection is null || collection.Count == 0)
            return;
        var count = collection.Count;
        var i = 0;
        if (toString is null)
        {
            foreach (var item in collection)
            {
                writer.Write(item);
                if (++i < count)
                    writer.Write(separator);
            }
        }
        else
        {
            foreach (var item in collection)
            {
                writer.Write(toString(item));
                if (++i < count)
                    writer.Write(separator);
            }
        }
    }

    /// <summary>
    /// 按行写入集合
    /// </summary>
    /// <typeparam name="T">项目类型</typeparam>
    /// <param name="writer">写入器</param>
    /// <param name="collection">集合</param>
    /// <param name="toString">转换为字符串</param>
    public static void WriteLineCollection<T>(
        this IndentedTextWriter writer,
        IReadOnlyCollection<T>? collection,
        Func<T, string>? toString = null
    )
    {
        if (collection is null || collection.Count == 0)
            return;
        if (toString is null)
        {
            foreach (var item in collection)
                writer.WriteLine(item);
        }
        else
        {
            foreach (var item in collection)
                writer.WriteLine(toString(item));
        }
    }

    /// <summary>
    /// 按条件写入字符串及附加内容
    /// </summary>
    /// <param name="writer">写入器</param>
    /// <param name="str">字符串</param>
    /// <param name="append">附加字符串</param>
    /// <param name="checkMode">检查模式</param>
    public static void WriteIf(
        this IndentedTextWriter writer,
        string? str,
        string append = "",
        StringEmptyCheckMode checkMode = StringEmptyCheckMode.IsNotNullOrWhiteSpace
    )
    {
        if (checkMode.Check(str) is false)
            return;
        writer.Write(str);
        writer.Write(append);
    }

    /// <summary>
    /// 按布尔条件写入
    /// </summary>
    /// <param name="writer">写入器</param>
    /// <param name="canWrite">可以写入</param>
    /// <param name="data">数据</param>
    public static void WriteIf(this IndentedTextWriter writer, bool canWrite, string data)
    {
        if (canWrite)
            writer.Write(data);
    }

    /// <summary>
    /// 检查字符串是否满足空值检查模式
    /// </summary>
    /// <param name="checkMode">检查模式</param>
    /// <param name="str">字符串</param>
    /// <returns>检查结果</returns>
    public static bool Check(this StringEmptyCheckMode checkMode, string? str)
    {
        return checkMode switch
        {
            StringEmptyCheckMode.IsNotNull => str is not null,
            StringEmptyCheckMode.IsNotNullOrEmpty => string.IsNullOrEmpty(str) is false,
            StringEmptyCheckMode.IsNotNullOrWhiteSpace => string.IsNullOrWhiteSpace(str) is false,
            _ => false,
        };
    }
}

/// <summary>
/// 字符串空检查模式
/// </summary>
internal enum StringEmptyCheckMode
{
    /// <summary>
    /// 不是 null
    /// </summary>
    IsNotNull = 1,

    /// <summary>
    /// 不是 null 或空字符串
    /// </summary>
    IsNotNullOrEmpty = 2,

    /// <summary>
    /// 不是 null, 空字符串或空白字符
    /// </summary>
    IsNotNullOrWhiteSpace = 3,
}
