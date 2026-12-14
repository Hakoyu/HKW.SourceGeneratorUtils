#nullable enable

using System.CodeDom.Compiler;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 成员构建信息接口 (仅用于 RegisterSourceOutput 阶段的代码生成, 切勿直接作为增量管线模型缓存)
/// </summary>
internal interface IMemberGenerateInfo
{
    /// <summary>
    /// 注释
    /// </summary>
    public string Comment { get; set; }

    /// <summary>
    /// 特性
    /// </summary>
    public List<AttributeGenerateInfo>? Attributes { get; set; }

    /// <summary>
    /// 添加默认特性
    /// </summary>
    public bool AddDefaultAttributes { get; set; }

    /// <summary>
    /// 名称
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// 类型名称
    /// </summary>
    public string TypeName { get; set; }

    /// <summary>
    /// 可访问性
    /// </summary>
    public Accessibility Accessibility { get; set; }

    /// <summary>
    /// 是静态的
    /// </summary>
    public bool IsStatic { get; set; }

    /// <summary>
    /// 写入至
    /// </summary>
    /// <param name="writer">写入器</param>
    /// <param name="context">可选源生成器上下文</param>
    public void WriteTo(IndentedTextWriter writer, GeneratorContext? context = null);
}
