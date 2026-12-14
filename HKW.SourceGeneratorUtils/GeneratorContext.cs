#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 不可变源生成器上下文, 用于按程序集隔离生成代码特性与默认特性集合
/// </summary>
internal sealed class GeneratorContext
{
    /// <summary>
    /// 源生成器工具名称
    /// </summary>
    public string ToolName { get; }

    /// <summary>
    /// 源生成器版本
    /// </summary>
    public string ToolVersion { get; }

    /// <summary>
    /// 生成代码特性字符串
    /// </summary>
    public string GeneratedCodeAttributeName { get; }

    /// <summary>
    /// 生成代码特性
    /// </summary>
    public AttributeGenerateInfo GeneratedCodeAttribute => AttributeGenerateInfo.FromRaw(GeneratedCodeAttributeName);

    /// <summary>
    /// 从不在调试菜单显示的特性
    /// </summary>
    public AttributeGenerateInfo DebuggerBrowsableNeverAttribute => GeneratorHelper.DebuggerBrowsableNeverAttribute;

    /// <summary>
    /// 对象默认特性集合
    /// </summary>
    public IReadOnlyList<AttributeGenerateInfo> DefaultObjectAttributes => new[] { GeneratedCodeAttribute };

    /// <summary>
    /// 方法默认特性集合
    /// </summary>
    public IReadOnlyList<AttributeGenerateInfo> DefaultMethodAttributes => new[] { GeneratedCodeAttribute };

    /// <summary>
    /// 属性默认特性集合
    /// </summary>
    public IReadOnlyList<AttributeGenerateInfo> DefaultPropertyAttributes => new[] { GeneratedCodeAttribute };

    /// <summary>
    /// 字段默认特性集合
    /// </summary>
    public IReadOnlyList<AttributeGenerateInfo> DefaultFieldAttributes => new[] { GeneratedCodeAttribute, DebuggerBrowsableNeverAttribute };

    /// <summary>
    /// 使用指定工具名称与版本创建源生成器上下文
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="toolVersion">工具版本</param>
    public GeneratorContext(string toolName, string? toolVersion)
    {
        if (string.IsNullOrWhiteSpace(toolName))
            throw new ArgumentException("Tool name cannot be null or whitespace.", nameof(toolName));

        ToolName = toolName;
        ToolVersion = string.IsNullOrWhiteSpace(toolVersion) ? "0.0.0.0" : toolVersion!;
        GeneratedCodeAttributeName = GeneratorHelper.CreateGeneratedCodeAttributeName(
            ToolName,
            ToolVersion
        );
    }

    /// <summary>
    /// 根据程序集元信息创建不可变上下文 (版本优先取 AssemblyInformationalVersion 去除元数据后缀, 其次 AssemblyFileVersion, 最后 AssemblyName.Version)
    /// </summary>
    /// <param name="assembly">源生成器所在程序集</param>
    /// <returns>源生成器上下文</returns>
    public static GeneratorContext FromAssembly(Assembly assembly)
    {
        if (assembly is null)
            throw new ArgumentNullException(nameof(assembly));

        var assemblyName = assembly.GetName();
        return new GeneratorContext(
            assemblyName.Name ?? "UnknownGenerator",
            GeneratorHelper.GetAssemblyVersionString(assembly)
        );
    }

    /// <summary>
    /// 根据指定类型所属程序集创建不可变上下文
    /// </summary>
    /// <typeparam name="TGenerator">源生成器类型</typeparam>
    /// <returns>源生成器上下文</returns>
    public static GeneratorContext ForType<TGenerator>()
    {
        return FromAssembly(typeof(TGenerator).Assembly);
    }
}
