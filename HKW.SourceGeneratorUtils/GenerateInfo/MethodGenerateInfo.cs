#nullable enable

using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.IO;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 方法构建信息 (仅用于 RegisterSourceOutput 阶段的代码生成, 切勿直接作为增量管线模型缓存)
/// </summary>
internal class MethodGenerateInfo : IMemberGenerateInfo
{
    /// <summary>
    /// 使用返回类型符号与单段方法体初始化方法构建信息
    /// </summary>
    /// <param name="type">返回类型</param>
    /// <param name="name">名称</param>
    /// <param name="content">方法体内容</param>
    public MethodGenerateInfo(ITypeSymbol type, string name, string content = "")
        : this(type.GetGlobalFullName(includeNullability: true), name, content) { }

    /// <summary>
    /// 使用返回类型名称与单段方法体初始化方法构建信息
    /// </summary>
    /// <param name="typeName">返回类型名称</param>
    /// <param name="name">名称</param>
    /// <param name="content">方法体内容</param>
    public MethodGenerateInfo(string typeName, string name, string content = "")
    {
        if (string.IsNullOrWhiteSpace(typeName))
            throw new ArgumentException(
                "Method return type name cannot be null or whitespace.",
                nameof(typeName)
            );
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Method name cannot be null or whitespace.", nameof(name));

        TypeName = typeName;
        Name = name;
        if (string.IsNullOrWhiteSpace(content) is false)
            Contents.Add(content);
    }

    /// <summary>
    /// 使用返回类型符号与多行方法体初始化方法构建信息
    /// </summary>
    /// <param name="type">返回类型</param>
    /// <param name="name">名称</param>
    /// <param name="contents">方法体内容集合</param>
    public MethodGenerateInfo(ITypeSymbol type, string name, IEnumerable<string> contents)
        : this(type.GetGlobalFullName(includeNullability: true), name, contents) { }

    /// <summary>
    /// 使用返回类型名称与多行方法体初始化方法构建信息
    /// </summary>
    /// <param name="typeName">返回类型名称</param>
    /// <param name="name">名称</param>
    /// <param name="contents">方法体内容集合</param>
    public MethodGenerateInfo(string typeName, string name, IEnumerable<string> contents)
    {
        if (string.IsNullOrWhiteSpace(typeName))
            throw new ArgumentException(
                "Method return type name cannot be null or whitespace.",
                nameof(typeName)
            );
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Method name cannot be null or whitespace.", nameof(name));
        if (contents is null)
            throw new ArgumentNullException(nameof(contents));

        TypeName = typeName;
        Name = name;
        Contents.AddRange(contents);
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
    /// 是否包含 new 修饰符 (不能与 Override 同时设置)
    /// </summary>
    public bool IsNew { get; set; }

    /// <inheritdoc/>
    public bool IsStatic { get; set; }

    /// <summary>
    /// 是否包含 sealed 修饰符 (必须与 Override 搭配使用)
    /// </summary>
    public bool IsSealed { get; set; }

    /// <summary>
    /// 是否包含 readonly 修饰符 (用于结构体只读实例方法)
    /// </summary>
    public bool IsReadOnly { get; set; }

    /// <summary>
    /// 是否包含 unsafe 修饰符
    /// </summary>
    public bool IsUnsafe { get; set; }

    /// <summary>
    /// 是否包含 async 修饰符
    /// </summary>
    public bool IsAsync { get; set; }

    /// <summary>
    /// 表达式体方法内容 (非空时输出 "=> Expression;" 形式)
    /// </summary>
    public string ExpressionBody { get; set; } = string.Empty;

    /// <summary>
    /// 参数
    /// </summary>
    public List<ParameterGenerateInfo>? Params { get; set; }

    /// <summary>
    /// 泛型约束
    /// </summary>
    public List<GenericConstraintInfo>? Constraints { get; set; }

    /// <summary>
    /// 方法体内容
    /// </summary>
    public List<string> Contents { get; set; } = new List<string>();

    /// <summary>
    /// 生成类型
    /// </summary>
    public MethodGenerateType GenerateType { get; set; }

    /// <summary>
    /// 控制分部方法是否输出方法体, 为 null 时根据 Contents 和 ExpressionBody 自动判断.
    /// 显式指定 false 时不能提供非空正文.
    /// </summary>
    public bool? HasBody { get; set; }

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
        var hasExpressionBody = string.IsNullOrWhiteSpace(ExpressionBody) is false;

        if (IsNew && GenerateType == MethodGenerateType.Override)
        {
            throw new InvalidOperationException(
                $"Method '{Name}' cannot be both new and override."
            );
        }

        if (IsSealed && GenerateType != MethodGenerateType.Override)
        {
            throw new InvalidOperationException(
                $"Method '{Name}' can only use sealed with Override."
            );
        }

        if (
            IsStatic
            && (
                GenerateType == MethodGenerateType.Abstract
                || GenerateType == MethodGenerateType.Virtual
                || GenerateType == MethodGenerateType.Override
                || IsReadOnly
            )
        )
        {
            throw new InvalidOperationException(
                $"Static method '{Name}' cannot be combined with abstract, virtual, override, or readonly."
            );
        }

        if (IsAsync && GenerateType == MethodGenerateType.Abstract)
        {
            throw new InvalidOperationException(
                $"Method '{Name}' cannot be both async and abstract."
            );
        }

        if (hasExpressionBody && GenerateType == MethodGenerateType.Abstract)
        {
            throw new InvalidOperationException(
                $"Abstract method '{Name}' cannot have an ExpressionBody."
            );
        }

        var hasContent = Contents.Exists(content => string.IsNullOrWhiteSpace(content) is false);
        if (GenerateType == MethodGenerateType.Abstract && hasContent)
        {
            throw new InvalidOperationException(
                $"Abstract method '{Name}' cannot have a method body."
            );
        }

        if (hasExpressionBody && hasContent)
            throw new InvalidOperationException(
                $"Method '{Name}' cannot combine ExpressionBody and Contents."
            );

        if (HasBody is false && (hasExpressionBody || hasContent))
            throw new InvalidOperationException(
                $"Method '{Name}' cannot specify a body when HasBody is false."
            );

        var emitBody = ShouldEmitBody(hasExpressionBody);
        if (IsAsync && emitBody is false)
            throw new InvalidOperationException($"Async method '{Name}' must have a body.");

        writer.WriteLineCollection(Comment.SplitLine());
        writer.WriteLineCollection(Attributes);
        if (AddDefaultAttributes)
            writer.WriteDefaultAttributes(DefaultAttributes, context);

        writer.WriteIf(Accessibility.ToCode(), " ");
        writer.WriteIf(IsNew, "new ");
        writer.WriteIf(IsStatic, "static ");
        writer.WriteIf(IsSealed, "sealed ");
        writer.WriteIf(IsReadOnly, "readonly ");
        writer.WriteIf(IsUnsafe, "unsafe ");
        writer.WriteIf(IsAsync && GenerateType == MethodGenerateType.Partial, "async ");
        writer.WriteIf(GenerateType.ToCode(), " ");
        writer.WriteIf(IsAsync && GenerateType != MethodGenerateType.Partial, "async ");
        writer.Write(TypeName);
        writer.Write(' ');
        writer.Write(Name);
        writer.Write('(');
        writer.WriteCollection(Params, ", ");
        writer.Write(')');

        var hasConstraints = Constraints is not null && Constraints.Count > 0;

        if (emitBody is false)
        {
            if (hasConstraints)
            {
                writer.WriteLine();
                writer.Indent++;
                WriteConstraints(writer, appendSemicolonToLast: true);
                writer.Indent--;
            }
            else
            {
                writer.WriteLine(';');
            }
            return;
        }

        if (hasExpressionBody)
        {
            var expr = ExpressionBody.Trim();
            if (expr.StartsWith("=>", StringComparison.Ordinal) is false)
                expr = "=> " + expr;
            if (expr.EndsWith(";", StringComparison.Ordinal) is false)
                expr += ";";

            if (hasConstraints)
            {
                writer.WriteLine();
                writer.Indent++;
                WriteConstraints(writer, appendSemicolonToLast: false);
                writer.WriteLine(expr);
                writer.Indent--;
            }
            else
            {
                writer.Write(' ');
                writer.WriteLine(expr);
            }
            return;
        }

        writer.WriteLine();
        if (hasConstraints)
        {
            writer.Indent++;
            WriteConstraints(writer, appendSemicolonToLast: false);
            writer.Indent--;
        }

        writer.WriteLine("{");
        writer.Indent++;
        writer.WriteCodeLines(Contents);
        writer.Indent--;
        writer.WriteLine("}");
    }

    private bool ShouldEmitBody(bool hasExpressionBody)
    {
        if (GenerateType == MethodGenerateType.Abstract)
            return false;

        if (GenerateType == MethodGenerateType.Partial)
            return HasBody ?? (hasExpressionBody || Contents.Count > 0);

        return true;
    }

    private void WriteConstraints(IndentedTextWriter writer, bool appendSemicolonToLast)
    {
        if (Constraints is null || Constraints.Count == 0)
            return;

        for (var i = 0; i < Constraints.Count; i++)
        {
            var text = Constraints[i].ToString();
            if (appendSemicolonToLast && i == Constraints.Count - 1)
                writer.WriteLine(text + ";");
            else
                writer.WriteLine(text);
        }
    }
}

/// <summary>
/// 方法生成类型
/// </summary>
internal enum MethodGenerateType
{
    /// <summary>
    /// 无
    /// </summary>
    None,

    /// <summary>
    /// 部分
    /// </summary>
    Partial,

    /// <summary>
    /// 重写
    /// </summary>
    Override,

    /// <summary>
    /// 抽象
    /// </summary>
    Abstract,

    /// <summary>
    /// 虚
    /// </summary>
    Virtual,
}
