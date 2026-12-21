#nullable enable

using System;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 纯值生成文件输出模型 (不含 Roslyn 对象, 适用于增量管线缓存)
/// </summary>
internal readonly struct GeneratedSourceFile : IEquatable<GeneratedSourceFile>
{
    /// <summary>
    /// 初始化纯值生成文件输出模型
    /// </summary>
    /// <param name="hintName">文件提示名</param>
    /// <param name="sourceText">源码内容</param>
    public GeneratedSourceFile(string hintName, string sourceText)
    {
        if (string.IsNullOrWhiteSpace(hintName))
            throw new ArgumentException(
                "Hint name cannot be null or whitespace.",
                nameof(hintName)
            );

        HintName = hintName;
        SourceText = sourceText ?? string.Empty;
    }

    /// <summary>
    /// 文件提示名
    /// </summary>
    public string HintName { get; }

    /// <summary>
    /// 源码内容
    /// </summary>
    public string SourceText { get; }

    /// <summary>
    /// 将生成源码输出到 SourceProductionContext
    /// </summary>
    /// <param name="context">源输出上下文</param>
    public void AddTo(SourceProductionContext context)
    {
        context.AddSource(HintName, SourceText);
    }

    /// <inheritdoc/>
    public bool Equals(GeneratedSourceFile other)
    {
        return string.Equals(HintName, other.HintName, StringComparison.Ordinal)
            && string.Equals(SourceText, other.SourceText, StringComparison.Ordinal);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        return obj is GeneratedSourceFile other && Equals(other);
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        return HashCodeHelper.Combine(HintName, SourceText);
    }

    /// <summary>
    /// 相等比较运算符
    /// </summary>
    public static bool operator ==(GeneratedSourceFile left, GeneratedSourceFile right)
    {
        return left.Equals(right);
    }

    /// <summary>
    /// 不相等比较运算符
    /// </summary>
    public static bool operator !=(GeneratedSourceFile left, GeneratedSourceFile right)
    {
        return left.Equals(right) is false;
    }
}
