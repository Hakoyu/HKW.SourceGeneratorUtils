#nullable enable

using System;
using System.Reflection;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 源生成器常用常量与无状态辅助方法
/// </summary>
internal static class GeneratorHelper
{
    /// <summary>
    /// 全局前缀
    /// </summary>
    public const string GlobalPrefix = "global::";

    /// <summary>
    /// 异步类型全名
    /// </summary>
    public const string TaskTypeFullName = "global::System.Threading.Tasks.Task";

    /// <summary>
    /// 异步结果类型全名
    /// </summary>
    public const string TaskResultFullName = "global::System.Threading.Tasks.Task<TResult>";

    /// <summary>
    /// 值异步类型全名
    /// </summary>
    public const string ValueTaskTypeFullName = "global::System.Threading.Tasks.ValueTask";

    /// <summary>
    /// 值异步结果类型全名
    /// </summary>
    public const string ValueTaskResultFullName =
        "global::System.Threading.Tasks.ValueTask<TResult>";

    /// <summary>
    /// 从不在调试菜单显示标签特性名称
    /// </summary>
    public const string DebuggerBrowsableNeverAttributeName =
        "[global::System.Diagnostics.DebuggerBrowsable(global::System.Diagnostics.DebuggerBrowsableState.Never)]";

    /// <summary>
    /// 从不在调试菜单显示标签特性
    /// </summary>
    public static AttributeGenerateInfo DebuggerBrowsableNeverAttribute =>
        AttributeGenerateInfo.FromRaw(DebuggerBrowsableNeverAttributeName);

    /// <summary>
    /// 对象名称
    /// </summary>
    public const string ObjectName = "object";

    /// <summary>
    /// 字符串名称
    /// </summary>
    public const string StringName = "string";

    /// <summary>
    /// 布尔名称
    /// </summary>
    public const string BoolName = "bool";

    /// <summary>
    /// 字节名称
    /// </summary>
    public const string ByteName = "byte";

    /// <summary>
    /// 有符号字节名称
    /// </summary>
    public const string SByteName = "sbyte";

    /// <summary>
    /// 短整型名称
    /// </summary>
    public const string ShortName = "short";

    /// <summary>
    /// 无符号短整型名称
    /// </summary>
    public const string UShortName = "ushort";

    /// <summary>
    /// 整型名称
    /// </summary>
    public const string IntName = "int";

    /// <summary>
    /// 无符号整型名称
    /// </summary>
    public const string UIntName = "uint";

    /// <summary>
    /// 长整型名称
    /// </summary>
    public const string LongName = "long";

    /// <summary>
    /// 无符号长整型名称
    /// </summary>
    public const string ULongName = "ulong";

    /// <summary>
    /// 本机整型名称
    /// </summary>
    public const string NIntName = "nint";

    /// <summary>
    /// 无符号本机整型名称
    /// </summary>
    public const string NUIntName = "nuint";

    /// <summary>
    /// 字符名称
    /// </summary>
    public const string CharName = "char";

    /// <summary>
    /// 单精度浮点名称
    /// </summary>
    public const string FloatName = "float";

    /// <summary>
    /// 双精度浮点名称
    /// </summary>
    public const string DoubleName = "double";

    /// <summary>
    /// 十进制名称
    /// </summary>
    public const string DecimalName = "decimal";

    /// <summary>
    /// 空名称
    /// </summary>
    public const string VoidName = "void";

    /// <summary>
    /// 构建 GeneratedCode 特性字符串
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="toolVersion">工具版本</param>
    /// <returns>特性字符串</returns>
    public static string CreateGeneratedCodeAttributeName(string toolName, string? toolVersion)
    {
        if (string.IsNullOrWhiteSpace(toolName))
            throw new ArgumentException(
                "Tool name cannot be null or whitespace.",
                nameof(toolName)
            );

        var escapedName = EscapeStringLiteral(toolName);
        var escapedVersion = EscapeStringLiteral(
            string.IsNullOrWhiteSpace(toolVersion) ? "0.0.0.0" : toolVersion!
        );
        return $"[global::System.CodeDom.Compiler.GeneratedCode(\"{escapedName}\", \"{escapedVersion}\")]";
    }

    /// <summary>
    /// 根据程序集构建 GeneratedCode 特性信息
    /// </summary>
    /// <param name="assembly">源生成器所在程序集</param>
    /// <returns>特性信息</returns>
    public static AttributeGenerateInfo CreateGeneratedCodeAttribute(Assembly assembly)
    {
        if (assembly is null)
            throw new ArgumentNullException(nameof(assembly));

        var assemblyName = assembly.GetName();
        return AttributeGenerateInfo.FromRaw(
            CreateGeneratedCodeAttributeName(
                assemblyName.Name ?? "UnknownGenerator",
                GetAssemblyVersionString(assembly)
            )
        );
    }

    internal static string? GetAssemblyVersionString(Assembly assembly)
    {
        var infoAttr = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        if (
            infoAttr is not null
            && string.IsNullOrWhiteSpace(infoAttr.InformationalVersion) is false
        )
        {
            var infoVersion = infoAttr.InformationalVersion.Trim();
            var plusIndex = infoVersion.IndexOf('+');
            if (plusIndex > 0)
                infoVersion = infoVersion.Substring(0, plusIndex);
            if (string.IsNullOrWhiteSpace(infoVersion) is false)
                return infoVersion;
        }

        var fileAttr = assembly.GetCustomAttribute<AssemblyFileVersionAttribute>();
        if (fileAttr is not null && string.IsNullOrWhiteSpace(fileAttr.Version) is false)
            return fileAttr.Version.Trim();

        return assembly.GetName().Version?.ToString();
    }

    /// <summary>
    /// 根据可读前缀与确定性身份构建安全的 HintName (仅截断可读前缀, 追加 8 位十六进制确定性摘要以降低冲突风险)
    /// </summary>
    /// <param name="readablePrefix">可读名称前缀</param>
    /// <param name="identity">用于计算确定性摘要的原始身份文本 (区分大小写与分段边界)</param>
    /// <param name="suffix">文件名后缀, 默认为 .g.cs</param>
    /// <param name="maxLength">最大总长度 (不含路径), 默认为 120, 最小为后缀长度加 16</param>
    /// <returns>安全的 HintName</returns>
    public static string CreateSafeHintName(
        string readablePrefix,
        string identity,
        string suffix = ".g.cs",
        int maxLength = 120
    )
    {
        var effectiveSuffix = suffix ?? string.Empty;
        var baseName = ITypeSymbolExtensions.SanitizeFileName(readablePrefix);
        if (maxLength < effectiveSuffix.Length + 16)
            maxLength = effectiveSuffix.Length + 16;

        var hash = HashCodeHelper.ComputeDeterministicStringHash(identity);
        var hashSuffix = "_" + hash.ToString("x8");
        var keepLength = Math.Min(
            baseName.Length,
            maxLength - effectiveSuffix.Length - hashSuffix.Length
        );
        return baseName.Substring(0, keepLength) + hashSuffix + effectiveSuffix;
    }

    /// <summary>
    /// 转义 C# 普通字符串字面量内容 (处理 \, ", \r, \n, \t, \0)
    /// </summary>
    /// <param name="value">原始字符串</param>
    /// <returns>转义后的字符串</returns>
    public static string EscapeStringLiteral(string value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        // Roslyn 仅在带外围引号时才会转义内部双引号
        var literal = Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, quote: true);
        return literal.Substring(1, literal.Length - 2);
    }
}
