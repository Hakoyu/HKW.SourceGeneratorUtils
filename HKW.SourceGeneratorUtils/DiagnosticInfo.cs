#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 不持有 Roslyn 对象的纯值诊断信息, 用于增量源生成器管线缓存与延迟上报
/// </summary>
internal readonly struct DiagnosticInfo : IEquatable<DiagnosticInfo>
{
    /// <summary>
    /// 初始化纯值诊断信息
    /// </summary>
    /// <param name="descriptor">诊断描述符</param>
    /// <param name="hasLocation">是否包含有效源码位置</param>
    /// <param name="filePath">源码文件路径</param>
    /// <param name="textSpan">源码字符跨度</param>
    /// <param name="lineSpan">源码行列跨度</param>
    /// <param name="messageArgs">消息格式化参数</param>
    /// <param name="isSuppressed">是否已被 #pragma warning disable 抑制</param>
    public DiagnosticInfo(
        DiagnosticDescriptor descriptor,
        bool hasLocation,
        string filePath,
        TextSpan textSpan,
        LinePositionSpan lineSpan,
        EquatableArray<string> messageArgs,
        bool isSuppressed
    )
    {
        Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        HasLocation = hasLocation;
        FilePath = filePath ?? string.Empty;
        TextSpan = textSpan;
        LineSpan = lineSpan;
        MessageArgs = messageArgs;
        IsSuppressed = isSuppressed;
    }

    /// <summary>
    /// 诊断描述符
    /// </summary>
    public DiagnosticDescriptor Descriptor { get; }

    /// <summary>
    /// 是否包含有效源码位置
    /// </summary>
    public bool HasLocation { get; }

    /// <summary>
    /// 源码文件路径
    /// </summary>
    public string FilePath { get; }

    /// <summary>
    /// 源码字符跨度
    /// </summary>
    public TextSpan TextSpan { get; }

    /// <summary>
    /// 源码行列跨度
    /// </summary>
    public LinePositionSpan LineSpan { get; }

    /// <summary>
    /// 消息格式化参数
    /// </summary>
    public EquatableArray<string> MessageArgs { get; }

    /// <summary>
    /// 是否已被 #pragma warning disable 抑制
    /// </summary>
    public bool IsSuppressed { get; }

    /// <summary>
    /// 根据诊断描述符, 源码位置与消息参数创建纯值诊断信息 (自动捕获 #pragma warning disable 抑制状态)
    /// </summary>
    /// <param name="descriptor">诊断描述符</param>
    /// <param name="location">源码位置</param>
    /// <param name="args">消息格式化参数</param>
    /// <returns>纯值诊断信息</returns>
    public static DiagnosticInfo Create(
        DiagnosticDescriptor descriptor,
        Location? location,
        params object?[]? args
    )
    {
        if (descriptor is null)
            throw new ArgumentNullException(nameof(descriptor));

        var normalizedArgs = NormalizeArgs(args);

        if (location is null || location == Location.None || location.IsInSource is false)
        {
            return new DiagnosticInfo(
                descriptor,
                hasLocation: false,
                filePath: string.Empty,
                textSpan: default,
                lineSpan: default,
                messageArgs: normalizedArgs,
                isSuppressed: false
            );
        }

        var lineSpan = location.GetLineSpan();
        var isSuppressed =
            descriptor.DefaultSeverity != DiagnosticSeverity.Error
            && IsPragmaSuppressed(location, descriptor.Id);
        return new DiagnosticInfo(
            descriptor,
            hasLocation: true,
            filePath: location.SourceTree?.FilePath ?? lineSpan.Path ?? string.Empty,
            textSpan: location.SourceSpan,
            lineSpan: lineSpan.Span,
            messageArgs: normalizedArgs,
            isSuppressed: isSuppressed
        );
    }

    /// <summary>
    /// 在输出阶段还原为 Roslyn Diagnostic (已通过 #pragma warning disable 抑制时返回 null)
    /// </summary>
    /// <returns>Roslyn 诊断实例, 或已被抑制时返回 null</returns>
    public Diagnostic? ToDiagnostic()
    {
        if (IsSuppressed || Descriptor is null)
            return null;

        var location = HasLocation ? Location.Create(FilePath, TextSpan, LineSpan) : Location.None;
        if (MessageArgs.IsEmpty)
            return Diagnostic.Create(Descriptor, location);

        var args = new object[MessageArgs.Count];
        for (var i = 0; i < MessageArgs.Count; i++)
            args[i] = MessageArgs[i];
        return Diagnostic.Create(Descriptor, location, args);
    }

    /// <summary>
    /// 上报诊断到 SourceProductionContext (自动忽略已被 #pragma warning disable 抑制的诊断)
    /// </summary>
    /// <param name="context">源输出上下文</param>
    public void ReportTo(SourceProductionContext context)
    {
        if (ToDiagnostic() is { } diagnostic)
            context.ReportDiagnostic(diagnostic);
    }

    /// <inheritdoc/>
    public bool Equals(DiagnosticInfo other)
    {
        return EqualityComparer<DiagnosticDescriptor?>.Default.Equals(Descriptor, other.Descriptor)
            && HasLocation == other.HasLocation
            && string.Equals(FilePath, other.FilePath, StringComparison.Ordinal)
            && TextSpan.Equals(other.TextSpan)
            && LineSpan.Equals(other.LineSpan)
            && MessageArgs.Equals(other.MessageArgs)
            && IsSuppressed == other.IsSuppressed;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        return obj is DiagnosticInfo other && Equals(other);
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        return HashCodeHelper.Combine(
            Descriptor,
            HasLocation,
            FilePath,
            TextSpan,
            LineSpan,
            MessageArgs,
            IsSuppressed
        );
    }

    /// <summary>
    /// 相等比较运算符
    /// </summary>
    public static bool operator ==(DiagnosticInfo left, DiagnosticInfo right)
    {
        return left.Equals(right);
    }

    /// <summary>
    /// 不相等比较运算符
    /// </summary>
    public static bool operator !=(DiagnosticInfo left, DiagnosticInfo right)
    {
        return left.Equals(right) is false;
    }

    internal static EquatableArray<string> NormalizeArgs(object?[]? args)
    {
        if (args is null || args.Length == 0)
            return EquatableArray<string>.Empty;

        var stringArgs = new string[args.Length];
        for (var i = 0; i < args.Length; i++)
            stringArgs[i] = args[i]?.ToString() ?? string.Empty;
        return new EquatableArray<string>(stringArgs);
    }

    internal static bool IsPragmaSuppressed(Location location, string diagnosticId)
    {
        if (string.IsNullOrEmpty(diagnosticId))
            return false;

        var suppressed = GetPragmaSuppressedIds(location, new[] { diagnosticId });
        return suppressed.Count > 0;
    }

    internal static List<string> GetPragmaSuppressedIds(Location location, string[] diagnosticIds)
    {
        var result = new List<string>();
        if (diagnosticIds is null || diagnosticIds.Length == 0)
            return result;

        var tree = location.SourceTree;
        if (tree is null)
            return result;

        // Location.Create(filePath, span, lineSpan) 不关联 SyntaxTree, 不会自动套用 #pragma warning disable;
        // 在 Transform 阶段沿活动指令链表遍历至目标位置, 避免全树 Trivia 遍历开销
        var root = tree.GetRoot();
        if (root.ContainsDirectives is false)
            return result;

        var disabledStates = new bool[diagnosticIds.Length];
        var targetStart = location.SourceSpan.Start;
        for (
            var directive = Microsoft.CodeAnalysis.CSharp.CSharpExtensions.GetFirstDirective(root);
            directive is not null;
            directive = directive.GetNextDirective()
        )
        {
            if (directive.SpanStart > targetStart)
                break;

            if (
                directive is not PragmaWarningDirectiveTriviaSyntax pragma
                || pragma.IsActive is false
            )
                continue;

            var isDisable = pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword);
            if (pragma.ErrorCodes.Count == 0)
            {
                for (var i = 0; i < disabledStates.Length; i++)
                    disabledStates[i] = isDisable;
                continue;
            }

            foreach (var code in pragma.ErrorCodes)
            {
                var codeText = code.ToString().Trim();
                for (var i = 0; i < diagnosticIds.Length; i++)
                {
                    if (
                        string.Equals(
                            codeText,
                            diagnosticIds[i],
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                        disabledStates[i] = isDisable;
                }
            }
        }

        for (var i = 0; i < diagnosticIds.Length; i++)
        {
            if (disabledStates[i])
                result.Add(diagnosticIds[i]);
        }
        return result;
    }
}

/// <summary>
/// 纯值诊断位置锚点, 用于在增量 Transform 阶段提取位置与多个候选诊断 ID 的 #pragma 抑制状态, 并在后续聚合阶段按需生成不同诊断
/// </summary>
internal readonly struct DiagnosticLocationInfo : IEquatable<DiagnosticLocationInfo>
{
    /// <summary>
    /// 空位置锚点 (对应 Location.None)
    /// </summary>
    public static DiagnosticLocationInfo None =>
        new DiagnosticLocationInfo(
            hasLocation: false,
            filePath: string.Empty,
            textSpan: default,
            lineSpan: default,
            suppressedDiagnosticIds: EquatableArray<string>.Empty
        );

    /// <summary>
    /// 初始化纯值诊断位置锚点
    /// </summary>
    /// <param name="hasLocation">是否包含有效源码位置</param>
    /// <param name="filePath">源码文件路径</param>
    /// <param name="textSpan">源码字符跨度</param>
    /// <param name="lineSpan">源码行列跨度</param>
    /// <param name="suppressedDiagnosticIds">已被 #pragma warning disable 抑制的诊断 ID 集合</param>
    public DiagnosticLocationInfo(
        bool hasLocation,
        string filePath,
        TextSpan textSpan,
        LinePositionSpan lineSpan,
        EquatableArray<string> suppressedDiagnosticIds
    )
    {
        HasLocation = hasLocation;
        FilePath = filePath ?? string.Empty;
        TextSpan = textSpan;
        LineSpan = lineSpan;
        SuppressedDiagnosticIds = suppressedDiagnosticIds;
    }

    /// <summary>
    /// 是否包含有效源码位置
    /// </summary>
    public bool HasLocation { get; }

    /// <summary>
    /// 源码文件路径
    /// </summary>
    public string FilePath { get; }

    /// <summary>
    /// 源码字符跨度
    /// </summary>
    public TextSpan TextSpan { get; }

    /// <summary>
    /// 源码行列跨度
    /// </summary>
    public LinePositionSpan LineSpan { get; }

    /// <summary>
    /// 已被 #pragma warning disable 抑制的诊断 ID 集合
    /// </summary>
    public EquatableArray<string> SuppressedDiagnosticIds { get; }

    /// <summary>
    /// 根据源码位置与待跟踪的候选诊断 ID 创建纯值位置锚点
    /// </summary>
    /// <param name="location">源码位置</param>
    /// <param name="trackedDiagnosticIds">后续可能在此位置上报的诊断 ID 列表 (用于预捕获 #pragma 抑制状态)</param>
    /// <returns>纯值诊断位置锚点</returns>
    public static DiagnosticLocationInfo Create(
        Location? location,
        params string[]? trackedDiagnosticIds
    )
    {
        if (location is null || location == Location.None || location.IsInSource is false)
            return None;

        var lineSpan = location.GetLineSpan();
        var suppressed =
            trackedDiagnosticIds is null || trackedDiagnosticIds.Length == 0
                ? EquatableArray<string>.Empty
                : new EquatableArray<string>(
                    DiagnosticInfo.GetPragmaSuppressedIds(location, trackedDiagnosticIds)
                );

        return new DiagnosticLocationInfo(
            hasLocation: true,
            filePath: location.SourceTree?.FilePath ?? lineSpan.Path ?? string.Empty,
            textSpan: location.SourceSpan,
            lineSpan: lineSpan.Span,
            suppressedDiagnosticIds: suppressed
        );
    }

    /// <summary>
    /// 判断指定诊断 ID 在当前位置是否已被 #pragma 抑制
    /// </summary>
    /// <param name="diagnosticId">诊断 ID</param>
    /// <returns>是否被抑制</returns>
    public bool IsSuppressed(string diagnosticId)
    {
        if (string.IsNullOrEmpty(diagnosticId) || SuppressedDiagnosticIds.IsEmpty)
            return false;

        for (var i = 0; i < SuppressedDiagnosticIds.Count; i++)
        {
            if (
                string.Equals(
                    SuppressedDiagnosticIds[i],
                    diagnosticId,
                    StringComparison.OrdinalIgnoreCase
                )
            )
                return true;
        }
        return false;
    }

    /// <summary>
    /// 在当前位置锚点上创建纯值诊断信息
    /// </summary>
    /// <param name="descriptor">诊断描述符</param>
    /// <param name="args">消息格式化参数</param>
    /// <returns>纯值诊断信息</returns>
    public DiagnosticInfo CreateDiagnostic(DiagnosticDescriptor descriptor, params object?[]? args)
    {
        if (descriptor is null)
            throw new ArgumentNullException(nameof(descriptor));

        var isSuppressed =
            descriptor.DefaultSeverity != DiagnosticSeverity.Error && IsSuppressed(descriptor.Id);
        return new DiagnosticInfo(
            descriptor,
            HasLocation,
            FilePath,
            TextSpan,
            LineSpan,
            DiagnosticInfo.NormalizeArgs(args),
            isSuppressed: isSuppressed
        );
    }

    /// <inheritdoc/>
    public bool Equals(DiagnosticLocationInfo other)
    {
        return HasLocation == other.HasLocation
            && string.Equals(FilePath, other.FilePath, StringComparison.Ordinal)
            && TextSpan.Equals(other.TextSpan)
            && LineSpan.Equals(other.LineSpan)
            && SuppressedDiagnosticIds.Equals(other.SuppressedDiagnosticIds);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        return obj is DiagnosticLocationInfo other && Equals(other);
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        return HashCodeHelper.Combine(
            HasLocation,
            FilePath,
            TextSpan,
            LineSpan,
            SuppressedDiagnosticIds
        );
    }

    /// <summary>
    /// 相等比较运算符
    /// </summary>
    public static bool operator ==(DiagnosticLocationInfo left, DiagnosticLocationInfo right)
    {
        return left.Equals(right);
    }

    /// <summary>
    /// 不相等比较运算符
    /// </summary>
    public static bool operator !=(DiagnosticLocationInfo left, DiagnosticLocationInfo right)
    {
        return left.Equals(right) is false;
    }
}

/// <summary>
/// 诊断收集器, 用于在 Transform 阶段收集纯值诊断而非直接持有或上报 Diagnostic
/// </summary>
internal sealed class DiagnosticBag
{
    private readonly List<DiagnosticInfo> _diagnostics = new List<DiagnosticInfo>();

    /// <summary>
    /// 是否为空
    /// </summary>
    public bool IsEmpty => _diagnostics.Count == 0;

    /// <summary>
    /// 已收集的诊断数量
    /// </summary>
    public int Count => _diagnostics.Count;

    /// <summary>
    /// 收集一条由描述符, 位置与消息参数创建的纯值诊断
    /// </summary>
    /// <param name="descriptor">诊断描述符</param>
    /// <param name="location">源码位置</param>
    /// <param name="args">消息格式化参数</param>
    public void Report(DiagnosticDescriptor descriptor, Location? location, params object?[]? args)
    {
        _diagnostics.Add(DiagnosticInfo.Create(descriptor, location, args));
    }

    /// <summary>
    /// 添加已构造的纯值诊断
    /// </summary>
    /// <param name="diagnostic">纯值诊断</param>
    public void Add(DiagnosticInfo diagnostic)
    {
        _diagnostics.Add(diagnostic);
    }

    /// <summary>
    /// 转换为可用于增量模型缓存的 EquatableArray
    /// </summary>
    /// <returns>纯值诊断数组</returns>
    public EquatableArray<DiagnosticInfo> ToEquatableArray()
    {
        return _diagnostics.Count == 0
            ? EquatableArray<DiagnosticInfo>.Empty
            : new EquatableArray<DiagnosticInfo>(_diagnostics);
    }
}
