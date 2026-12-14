#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 参数信息 (仅用于 RegisterSourceOutput 阶段的代码生成, 切勿直接作为增量管线模型缓存)
/// </summary>
internal class ParameterGenerateInfo
{
    /// <summary>
    /// 使用类型符号与名称初始化参数信息
    /// </summary>
    /// <param name="type">类型</param>
    /// <param name="name">名称</param>
    /// <param name="attributes">特性</param>
    public ParameterGenerateInfo(
        ITypeSymbol type,
        string name,
        params AttributeGenerateInfo[] attributes
    )
        : this(type.GetGlobalFullName(includeNullability: true), name, attributes) { }

    /// <summary>
    /// 使用类型名称与名称初始化参数信息
    /// </summary>
    /// <param name="typeName">类型名称</param>
    /// <param name="name">名称</param>
    /// <param name="attributes">特性</param>
    public ParameterGenerateInfo(
        string typeName,
        string name,
        params AttributeGenerateInfo[] attributes
    )
    {
        if (string.IsNullOrWhiteSpace(typeName))
            throw new ArgumentException("Parameter type name cannot be null or whitespace.", nameof(typeName));
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Parameter name cannot be null or whitespace.", nameof(name));

        TypeName = typeName;
        Name = name;
        Attributes = new List<AttributeGenerateInfo>(attributes);
    }

    /// <summary>
    /// 特性
    /// </summary>
    public List<AttributeGenerateInfo>? Attributes { get; set; }

    /// <summary>
    /// 参数类型
    /// </summary>
    public ParameterGenerateType GenerateType { get; set; }

    /// <summary>
    /// 类型名称
    /// </summary>
    public string TypeName { get; set; }

    /// <summary>
    /// 名称
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// 默认值
    /// </summary>
    public string Default { get; set; } = string.Empty;

    /// <inheritdoc/>
    public override string ToString()
    {
        var att = string.Empty;
        if (Attributes is not null && Attributes.Count > 0)
            att = string.Join(" ", Attributes) + " ";

        var paramType = string.Empty;
        if (GenerateType != ParameterGenerateType.None)
            paramType = GenerateType.ToCode() + " ";

        var def = string.Empty;
        if (string.IsNullOrWhiteSpace(Default) is false)
            def = $" = {Default}";
        return $"{att}{paramType}{TypeName} {Name}{def}";
    }
}

/// <summary>
/// 参数传递类型
/// </summary>
internal enum ParameterGenerateType
{
    /// <summary>
    /// 无修饰符
    /// </summary>
    None,

    /// <summary>
    /// 本地传递, 意为扩展方法
    /// </summary>
    This,

    /// <summary>
    /// 按引用传递
    /// </summary>
    Ref,

    /// <summary>
    /// 输出参数
    /// </summary>
    Out,

    /// <summary>
    /// 只读引用参数
    /// </summary>
    In,

    /// <summary>
    /// 可变参数
    /// </summary>
    Params,
}
