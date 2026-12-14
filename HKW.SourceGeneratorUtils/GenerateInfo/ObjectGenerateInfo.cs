#nullable enable

using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.IO;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 对象构建信息 (仅用于 RegisterSourceOutput 阶段的代码生成, 切勿直接作为增量管线模型缓存)
/// </summary>
internal class ObjectGenerateInfo
{
    /// <summary>
    /// 初始化对象构建信息
    /// </summary>
    /// <param name="name">名称</param>
    /// <param name="type">对象生成类型</param>
    public ObjectGenerateInfo(string name, ObjectGenerateType type)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Object name cannot be null or whitespace.", nameof(name));

        Name = name;
        GenerateType = type;
    }

    /// <summary>
    /// 注释
    /// </summary>
    public string Comment { get; set; } = string.Empty;

    /// <summary>
    /// 特性
    /// </summary>
    public List<AttributeGenerateInfo>? Attributes { get; set; }

    /// <summary>
    /// 可选实例级默认特性集合 (优先级高于上下文默认特性)
    /// </summary>
    public IReadOnlyList<AttributeGenerateInfo>? DefaultAttributes { get; set; }

    /// <summary>
    /// 添加默认特性
    /// </summary>
    public bool AddDefaultAttributes { get; set; } = true;

    /// <summary>
    /// 是否使用 file 本地类型修饰符 (Enum 不支持该修饰符, 属于模型限制; 尽管 file enum 在 C# 中合法)
    /// </summary>
    public bool IsFile { get; set; }

    /// <summary>
    /// 是否包含 new 修饰符 (用于嵌套类型隐藏基类同名嵌套类型; Enum 不支持该修饰符, 属于模型限制; 尽管 new enum 在 C# 中合法)
    /// </summary>
    public bool IsNew { get; set; }

    /// <summary>
    /// 是否包含 unsafe 修饰符
    /// </summary>
    public bool IsUnsafe { get; set; }

    /// <summary>
    /// 可访问性
    /// </summary>
    public Accessibility Accessibility { get; set; }

    /// <summary>
    /// 名称 (可包含泛型参数, 如 MyType&lt;T&gt;)
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// 生成类型
    /// </summary>
    public ObjectGenerateType GenerateType { get; set; }

    /// <summary>
    /// 主构造函数参数列表 (适用于 C# 12 主构造函数或位置 record / record struct; StaticClass/StaticPartialClass/Interface/PartialInterface 不允许;
    /// Enum 仅允许空参数列表 (视为未指定且不输出参数); 若需调用基类主构造函数可在 Inherits 中直接写 BaseRecord(args))
    /// </summary>
    public List<ParameterGenerateInfo>? PrimaryConstructorParams { get; set; }

    /// <summary>
    /// 构造函数 (Interface/PartialInterface/StaticClass/StaticPartialClass 不允许实例构造函数; 静态构造函数允许)
    /// </summary>
    public List<ConstructorGenerateInfo>? Constructors { get; set; }

    /// <summary>
    /// 成员
    /// </summary>
    public List<IMemberGenerateInfo> Members { get; } = new List<IMemberGenerateInfo>();

    /// <summary>
    /// 嵌套类型集合
    /// </summary>
    public List<ObjectGenerateInfo>? NestedObjects { get; set; }

    /// <summary>
    /// 枚举成员列表 (仅当 GenerateType 为 Enum 时生效)
    /// </summary>
    public List<string>? EnumMembers { get; set; }

    /// <summary>
    /// 继承的基类和实现的接口 (或枚举底层类型, 枚举仅允许指定一个底层类型)
    /// </summary>
    public List<string>? Inherits { get; set; }

    /// <summary>
    /// 泛型约束
    /// </summary>
    public List<GenericConstraintInfo>? Constraints { get; set; }

    /// <summary>
    /// 是否在构造函数, 成员与嵌套类型之间插入空行分隔
    /// </summary>
    public bool SeparateMembersWithBlankLine { get; set; }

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

    /// <summary>
    /// 写入至
    /// </summary>
    /// <param name="writer">写入器</param>
    /// <param name="context">可选源生成器上下文</param>
    public void WriteTo(IndentedTextWriter writer, GeneratorContext? context = null)
    {
        Validate();

        writer.WriteLineCollection(Comment.SplitLine());
        writer.WriteLineCollection(Attributes);
        if (AddDefaultAttributes)
            writer.WriteDefaultAttributes(DefaultAttributes, context);

        if (IsFile)
            writer.Write("file ");
        else
            writer.WriteIf(Accessibility.ToCode(), " ");

        writer.WriteIf(IsNew, "new ");
        writer.WriteIf(IsUnsafe, "unsafe ");
        writer.Write(GenerateType.ToCode());
        writer.Write(' ');
        writer.Write(Name);

        if (GenerateType != ObjectGenerateType.Enum && PrimaryConstructorParams is not null)
        {
            writer.Write('(');
            writer.WriteCollection(PrimaryConstructorParams, ", ");
            writer.Write(')');
        }

        if (Inherits is not null && Inherits.Count > 0)
        {
            writer.Write(" : ");
            writer.WriteCollection(Inherits, ", ");
        }

        writer.WriteLine();

        if (Constraints is not null && Constraints.Count > 0)
        {
            writer.Indent++;
            writer.WriteLineCollection(Constraints);
            writer.Indent--;
        }

        writer.WriteLine("{");
        writer.Indent++;

        if (GenerateType == ObjectGenerateType.Enum)
        {
            if (EnumMembers is not null)
            {
                for (var i = 0; i < EnumMembers.Count; i++)
                {
                    var member = EnumMembers[i].TrimEnd(',');
                    writer.WriteLine(member + ",");
                }
            }
        }
        else
        {
            var hasWrittenItem = false;

            if (Constructors is not null)
            {
                foreach (var ctor in Constructors)
                {
                    if (SeparateMembersWithBlankLine && hasWrittenItem)
                        writer.WriteLineNoTabs(string.Empty);
                    ctor.WriteTo(writer, context);
                    hasWrittenItem = true;
                }
            }

            foreach (var member in Members)
            {
                if (SeparateMembersWithBlankLine && hasWrittenItem)
                    writer.WriteLineNoTabs(string.Empty);
                member.WriteTo(writer, context);
                hasWrittenItem = true;
            }

            if (NestedObjects is not null)
            {
                foreach (var nested in NestedObjects)
                {
                    if (SeparateMembersWithBlankLine && hasWrittenItem)
                        writer.WriteLineNoTabs(string.Empty);
                    nested.WriteTo(writer, context);
                    hasWrittenItem = true;
                }
            }
        }

        writer.Indent--;
        writer.WriteLine("}");
    }

    private void Validate()
    {
        if (GenerateType == ObjectGenerateType.Enum)
        {
            if (
                IsUnsafe
                || IsNew
                || IsFile
                || (PrimaryConstructorParams is not null && PrimaryConstructorParams.Count > 0)
                || (Constructors is not null && Constructors.Count > 0)
                || Members.Count > 0
                || (NestedObjects is not null && NestedObjects.Count > 0)
                || (Constraints is not null && Constraints.Count > 0)
                || (Inherits is not null && Inherits.Count > 1)
            )
            {
                throw new InvalidOperationException(
                    $"Enum '{Name}' cannot declare unsafe, new, or file modifiers, primary constructor parameters, constructors, members, nested types, generic constraints, or multiple base types."
                );
            }
            return;
        }

        if (
            GenerateType == ObjectGenerateType.StaticClass
            || GenerateType == ObjectGenerateType.StaticPartialClass
            || GenerateType == ObjectGenerateType.Interface
            || GenerateType == ObjectGenerateType.PartialInterface
        )
        {
            if (Constructors is not null)
            {
                for (var i = 0; i < Constructors.Count; i++)
                {
                    if (Constructors[i].IsStatic)
                        continue;
                    throw new InvalidOperationException(
                        $"Object '{Name}' of type {GenerateType} cannot declare instance constructors."
                    );
                }
            }
        }

        if (
            (
                GenerateType == ObjectGenerateType.StaticClass
                || GenerateType == ObjectGenerateType.StaticPartialClass
                || GenerateType == ObjectGenerateType.Interface
                || GenerateType == ObjectGenerateType.PartialInterface
            ) && PrimaryConstructorParams is not null
        )
        {
            throw new InvalidOperationException(
                $"Object '{Name}' of type {GenerateType} cannot declare primary constructor parameters."
            );
        }
    }
}

/// <summary>
/// 构造函数构建信息 (仅用于 RegisterSourceOutput 阶段的代码生成, 切勿直接作为增量管线模型缓存)
/// </summary>
internal class ConstructorGenerateInfo
{
    /// <summary>
    /// 初始化构造函数构建信息
    /// </summary>
    /// <param name="name">名称 (若包含泛型参数如 MyType&lt;T&gt; 将自动剥离)</param>
    /// <param name="params">参数</param>
    public ConstructorGenerateInfo(string name, params ParameterGenerateInfo[] @params)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException(
                "Constructor name cannot be null or whitespace.",
                nameof(name)
            );

        Name = name;
        Params = new List<ParameterGenerateInfo>(@params);
    }

    /// <summary>
    /// 注释
    /// </summary>
    public string Comment { get; set; } = string.Empty;

    /// <summary>
    /// 特性
    /// </summary>
    public List<AttributeGenerateInfo>? Attributes { get; set; }

    /// <summary>
    /// 可选实例级默认特性集合 (优先级高于上下文默认特性)
    /// </summary>
    public IReadOnlyList<AttributeGenerateInfo>? DefaultAttributes { get; set; }

    /// <summary>
    /// 添加默认特性
    /// </summary>
    public bool AddDefaultAttributes { get; set; } = true;

    /// <summary>
    /// 名称
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// 是否为静态构造函数
    /// </summary>
    public bool IsStatic { get; set; }

    /// <summary>
    /// 可访问性
    /// </summary>
    public Accessibility Accessibility { get; set; }

    /// <summary>
    /// 参数
    /// </summary>
    public List<ParameterGenerateInfo> Params { get; }

    /// <summary>
    /// 构造函数初始化器, 如 this(...) 或 base(...)
    /// </summary>
    public string Initializer { get; set; } = string.Empty;

    /// <summary>
    /// 内容
    /// </summary>
    public List<string> Contents { get; set; } = new List<string>();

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

    /// <summary>
    /// 写入至
    /// </summary>
    /// <param name="writer">写入器</param>
    /// <param name="context">可选源生成器上下文</param>
    public void WriteTo(IndentedTextWriter writer, GeneratorContext? context = null)
    {
        writer.WriteLineCollection(Comment.SplitLine());
        writer.WriteLineCollection(Attributes);
        if (AddDefaultAttributes)
            writer.WriteDefaultAttributes(DefaultAttributes, context);

        if (IsStatic)
            writer.Write("static ");
        else
            writer.WriteIf(Accessibility.ToCode(), " ");

        writer.Write(StripGenericArguments(Name));
        writer.Write('(');
        if (IsStatic is false)
            writer.WriteCollection(Params, ", ");
        writer.Write(')');

        if (IsStatic is false && string.IsNullOrWhiteSpace(Initializer) is false)
        {
            writer.Write(" : ");
            writer.Write(Initializer);
        }

        writer.WriteLine();

        writer.WriteLine("{");
        writer.Indent++;
        writer.WriteCodeLines(Contents);
        writer.Indent--;
        writer.WriteLine("}");
    }

    private static string StripGenericArguments(string name)
    {
        var angleIndex = name.IndexOf('<');
        return angleIndex >= 0 ? name.Substring(0, angleIndex).Trim() : name;
    }
}

/// <summary>
/// 对象类型
/// </summary>
internal enum ObjectGenerateType
{
    /// <summary>
    /// 类
    /// </summary>
    Class,

    /// <summary>
    /// 静态类
    /// </summary>
    StaticClass,

    /// <summary>
    /// 部分类
    /// </summary>
    PartialClass,

    /// <summary>
    /// 静态部分类
    /// </summary>
    StaticPartialClass,

    /// <summary>
    /// 抽象类
    /// </summary>
    AbstractClass,

    /// <summary>
    /// 抽象部分类
    /// </summary>
    AbstractPartialClass,

    /// <summary>
    /// 密封类
    /// </summary>
    SealedClass,

    /// <summary>
    /// 密封部分类
    /// </summary>
    SealedPartialClass,

    /// <summary>
    /// 结构体
    /// </summary>
    Struct,

    /// <summary>
    /// 部分结构体
    /// </summary>
    PartialStruct,

    /// <summary>
    /// 只读结构体
    /// </summary>
    ReadOnlyStruct,

    /// <summary>
    /// 只读部分结构体
    /// </summary>
    ReadOnlyPartialStruct,

    /// <summary>
    /// 引用结构体
    /// </summary>
    RefStruct,

    /// <summary>
    /// 部分引用结构体
    /// </summary>
    PartialRefStruct,

    /// <summary>
    /// 只读引用结构体
    /// </summary>
    ReadOnlyRefStruct,

    /// <summary>
    /// 只读部分引用结构体
    /// </summary>
    ReadOnlyPartialRefStruct,

    /// <summary>
    /// 记录
    /// </summary>
    Record,

    /// <summary>
    /// 部分记录
    /// </summary>
    PartialRecord,

    /// <summary>
    /// 抽象记录
    /// </summary>
    AbstractRecord,

    /// <summary>
    /// 抽象部分记录
    /// </summary>
    AbstractPartialRecord,

    /// <summary>
    /// 密封记录
    /// </summary>
    SealedRecord,

    /// <summary>
    /// 密封部分记录
    /// </summary>
    SealedPartialRecord,

    /// <summary>
    /// 记录结构体
    /// </summary>
    RecordStruct,

    /// <summary>
    /// 部分记录结构体
    /// </summary>
    PartialRecordStruct,

    /// <summary>
    /// 只读记录结构体
    /// </summary>
    ReadOnlyRecordStruct,

    /// <summary>
    /// 只读部分记录结构体
    /// </summary>
    ReadOnlyPartialRecordStruct,

    /// <summary>
    /// 接口
    /// </summary>
    Interface,

    /// <summary>
    /// 部分接口
    /// </summary>
    PartialInterface,

    /// <summary>
    /// 枚举
    /// </summary>
    Enum,
}
