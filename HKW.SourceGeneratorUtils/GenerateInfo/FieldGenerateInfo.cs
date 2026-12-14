#nullable enable

using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.IO;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 字段构建信息 (仅用于 RegisterSourceOutput 阶段的代码生成, 切勿直接作为增量管线模型缓存)
/// </summary>
internal class FieldGenerateInfo : IMemberGenerateInfo
{
    /// <summary>
    /// 使用类型符号与名称初始化字段构建信息
    /// </summary>
    /// <param name="type">类型</param>
    /// <param name="name">名称</param>
    public FieldGenerateInfo(ITypeSymbol type, string name)
        : this(type.GetGlobalFullName(includeNullability: true), name) { }

    /// <summary>
    /// 使用类型名称与名称初始化字段构建信息
    /// </summary>
    /// <param name="typeName">类型名称</param>
    /// <param name="name">名称</param>
    public FieldGenerateInfo(string typeName, string name)
    {
        if (string.IsNullOrWhiteSpace(typeName))
            throw new ArgumentException("Field type name cannot be null or whitespace.", nameof(typeName));
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Field name cannot be null or whitespace.", nameof(name));

        TypeName = typeName;
        Name = name;
    }

    /// <inheritdoc/>
    public string Comment { get; set; } = string.Empty;

    /// <inheritdoc/>
    public List<AttributeGenerateInfo>? Attributes { get; set; }

    /// <summary>
    /// 可选实例级默认特性集合 (优先级高于上下文默认特性)
    /// </summary>
    public IReadOnlyList<AttributeGenerateInfo>? DefaultAttributes { get; set; }

    /// <inheritdoc/>
    public bool AddDefaultAttributes { get; set; } = true;

    /// <inheritdoc/>
    public string Name { get; set; }

    /// <inheritdoc/>
    public string TypeName { get; set; }

    /// <inheritdoc/>
    public Accessibility Accessibility { get; set; }

    /// <summary>
    /// 是否包含 new 修饰符
    /// </summary>
    public bool IsNew { get; set; }

    /// <inheritdoc/>
    public bool IsStatic { get; set; }

    /// <summary>
    /// 是否包含 required 修饰符
    /// </summary>
    public bool IsRequired { get; set; }

    /// <summary>
    /// 是否包含 unsafe 修饰符
    /// </summary>
    public bool IsUnsafe { get; set; }

    /// <summary>
    /// 是否为常量字段
    /// </summary>
    public bool IsConst { get; set; }

    /// <summary>
    /// 是只读的
    /// </summary>
    public bool IsReadOnly { get; set; }

    /// <summary>
    /// 是否为 volatile 字段
    /// </summary>
    public bool IsVolatile { get; set; }

    /// <summary>
    /// 默认值
    /// </summary>
    public string Default { get; set; } = string.Empty;

    /// <inheritdoc/>
    public override string ToString() => ToString(context: null);

    /// <summary>
    /// 使用可选上下文生成代码字符串
    /// </summary>
    /// <param name="context">可选源生成器上下文</param>
    /// <returns>生成的代码</returns>
    public string ToString(GeneratorContext? context)
    {
        using var stringStream = new StringWriter();
        using var writer = new IndentedTextWriter(stringStream);
        WriteTo(writer, context);
        return stringStream.ToString();
    }

    /// <inheritdoc/>
    public void WriteTo(IndentedTextWriter writer, GeneratorContext? context = null)
    {
        if (IsConst)
        {
            if (string.IsNullOrWhiteSpace(Default))
            {
                throw new InvalidOperationException(
                    $"Const field '{Name}' must specify a non-empty Default value."
                );
            }
            if (IsStatic || IsReadOnly || IsVolatile || IsRequired || IsUnsafe)
            {
                throw new InvalidOperationException(
                    $"Const field '{Name}' cannot be combined with static, readonly, volatile, required, or unsafe."
                );
            }
        }
        else
        {
            if (IsReadOnly && IsVolatile)
            {
                throw new InvalidOperationException(
                    $"Field '{Name}' cannot be both readonly and volatile."
                );
            }
            if (IsReadOnly && IsRequired)
            {
                throw new InvalidOperationException(
                    $"Field '{Name}' cannot be both readonly and required."
                );
            }
            if (IsStatic && IsRequired)
            {
                throw new InvalidOperationException(
                    $"Field '{Name}' cannot be both static and required."
                );
            }
        }

        writer.WriteLineCollection(Comment.SplitLine());
        writer.WriteLineCollection(Attributes);
        if (AddDefaultAttributes)
            writer.WriteDefaultAttributes(DefaultAttributes, context, isField: true);

        writer.WriteIf(Accessibility.ToCode(), " ");
        writer.WriteIf(IsNew, "new ");
        if (IsConst)
        {
            writer.Write("const ");
        }
        else
        {
            writer.WriteIf(IsStatic, "static ");
            writer.WriteIf(IsRequired, "required ");
            writer.WriteIf(IsReadOnly, "readonly ");
            writer.WriteIf(IsVolatile, "volatile ");
            writer.WriteIf(IsUnsafe, "unsafe ");
        }
        writer.Write(TypeName);
        writer.Write(' ');
        writer.Write(Name);

        if (string.IsNullOrWhiteSpace(Default) is false)
            writer.Write($" = {Default}");

        writer.WriteLine(";");
    }
}
