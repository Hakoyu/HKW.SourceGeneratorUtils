#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 诊断异常 (支持汇总全部 Error 级别诊断信息)
/// </summary>
internal class DiagnosticException : Exception
{
    /// <summary>
    /// 当单个诊断为错误时抛出异常
    /// </summary>
    /// <param name="diagnostic">诊断</param>
    /// <exception cref="DiagnosticException">诊断异常</exception>
    public static void ThrowIfError(Diagnostic? diagnostic)
    {
        if (diagnostic is { Severity: DiagnosticSeverity.Error })
            throw new DiagnosticException(diagnostic);
    }

    /// <summary>
    /// 当诊断集合中包含任意 Error 级别诊断时汇总抛出异常
    /// </summary>
    /// <param name="diagnostics">诊断集合</param>
    /// <exception cref="DiagnosticException">存在编译错误时抛出</exception>
    public static void ThrowIfErrors(IEnumerable<Diagnostic>? diagnostics)
    {
        if (diagnostics is null)
            return;

        var builder = ImmutableArray.CreateBuilder<Diagnostic>();
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity == DiagnosticSeverity.Error)
                builder.Add(diagnostic);
        }

        if (builder.Count > 0)
            throw new DiagnosticException(builder.ToImmutable());
    }

    /// <summary>
    /// 使用单个诊断初始化诊断异常
    /// </summary>
    /// <param name="diagnostic">诊断</param>
    public DiagnosticException(Diagnostic diagnostic)
        : this(ImmutableArray.Create(diagnostic)) { }

    /// <summary>
    /// 使用多个诊断初始化诊断异常
    /// </summary>
    /// <param name="diagnostics">错误诊断集合</param>
    public DiagnosticException(ImmutableArray<Diagnostic> diagnostics)
        : base(FormatDiagnostics(diagnostics))
    {
        if (diagnostics.IsDefaultOrEmpty)
            throw new ArgumentException("Diagnostics cannot be empty.", nameof(diagnostics));

        Diagnostics = diagnostics;
        Diagnostic = diagnostics[0];
    }

    /// <summary>
    /// 首个错误诊断
    /// </summary>
    public Diagnostic Diagnostic { get; }

    /// <summary>
    /// 全部错误诊断集合
    /// </summary>
    public ImmutableArray<Diagnostic> Diagnostics { get; }

    private static string FormatDiagnostics(ImmutableArray<Diagnostic> diagnostics)
    {
        if (diagnostics.IsDefaultOrEmpty)
            return string.Empty;
        if (diagnostics.Length == 1)
            return diagnostics[0].ToString();

        var sb = new StringBuilder();
        sb.Append($"Found {diagnostics.Length} compilation error(s):");
        for (var i = 0; i < diagnostics.Length; i++)
        {
            sb.AppendLine();
            sb.Append($"  [{i + 1}] ");
            sb.Append(diagnostics[i].ToString());
        }
        return sb.ToString();
    }
}

/// <summary>
/// 构建信息异常
/// </summary>
internal class GenerateInfoException : Exception
{
    /// <summary>
    /// 初始化构建信息异常
    /// </summary>
    /// <param name="message">信息</param>
    public GenerateInfoException(string message)
        : base(message) { }

    /// <summary>
    /// 保留生成器原始异常
    /// </summary>
    public GenerateInfoException(string message, Exception innerException)
        : base(message, innerException) { }
}
