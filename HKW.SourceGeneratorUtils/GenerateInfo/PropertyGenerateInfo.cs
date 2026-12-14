#nullable enable

using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.IO;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 属性构建信息 (仅用于 RegisterSourceOutput 阶段的代码生成, 切勿直接作为增量管线模型缓存)
/// </summary>
internal class PropertyGenerateInfo : IMemberGenerateInfo
{
    /// <summary>
    /// 使用类型符号与 Get 访问器初始化属性构建信息
    /// </summary>
    /// <param name="type">类型</param>
    /// <param name="name">名称</param>
    /// <param name="getMethod">Get 方法 (允许为 null 以创建仅 set 属性)</param>
    public PropertyGenerateInfo(
        ITypeSymbol type,
        string name,
        PropertyGetMethodGenerateInfo? getMethod = null
    )
        : this(type.GetGlobalFullName(includeNullability: true), name, getMethod) { }

    /// <summary>
    /// 使用类型名称与 Get 访问器初始化属性构建信息
    /// </summary>
    /// <param name="typeName">类型名称</param>
    /// <param name="name">名称</param>
    /// <param name="getMethod">Get 方法 (允许为 null 以创建仅 set 属性)</param>
    public PropertyGenerateInfo(
        string typeName,
        string name,
        PropertyGetMethodGenerateInfo? getMethod = null
    )
    {
        if (string.IsNullOrWhiteSpace(typeName))
            throw new ArgumentException(
                "Property type name cannot be null or whitespace.",
                nameof(typeName)
            );
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException(
                "Property name cannot be null or whitespace.",
                nameof(name)
            );

        TypeName = typeName;
        Name = name;
        GetMethod = getMethod;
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
    /// 是否包含 required 修饰符 (需要 set/init 访问器, 其有效可访问性不得弱于属性, 且不能与 ExpressionBody 同时设置;
    /// 模型不包含所属类型的可访问性, 无法校验 CS9032 required 成员可见性不得低于包含类型, 需由调用方保证)
    /// </summary>
    public bool IsRequired { get; set; }

    /// <summary>
    /// 是只读的 (用于结构体 readonly 属性)
    /// </summary>
    public bool IsReadOnly { get; set; }

    /// <summary>
    /// 是否包含 unsafe 修饰符
    /// </summary>
    public bool IsUnsafe { get; set; }

    /// <summary>
    /// 生成类型
    /// </summary>
    public PropertyGenerateType GenerateType { get; set; }

    /// <summary>
    /// Get 方法
    /// </summary>
    public PropertyGetMethodGenerateInfo? GetMethod { get; set; }

    /// <summary>
    /// Set 方法
    /// </summary>
    public PropertySetMethodGenerateInfo? SetMethod { get; set; }

    /// <summary>
    /// Init 方法 (不能与 SetMethod 同时设置)
    /// </summary>
    public PropertyInitMethodGenerateInfo? InitMethod { get; set; }

    /// <summary>
    /// 默认值 (仅支持初始化器的属性: 至少一个已定义访问器必须为自动实现, 不能与 Abstract 或 ExpressionBody 同时设置)
    /// </summary>
    public string Default { get; set; } = string.Empty;

    /// <summary>
    /// 表达式体属性内容 (非空时直接输出 "=> Expression;" 形式的只读表达式体属性)
    /// </summary>
    public string ExpressionBody { get; set; } = string.Empty;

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

    private void Validate(bool hasExpressionBody)
    {
        if (IsNew && GenerateType == PropertyGenerateType.Override)
        {
            throw new InvalidOperationException(
                $"Property '{Name}' cannot be both new and override."
            );
        }

        if (IsSealed && GenerateType != PropertyGenerateType.Override)
        {
            throw new InvalidOperationException(
                $"Property '{Name}' can only use sealed with Override."
            );
        }

        if (
            IsStatic
            && (
                GenerateType == PropertyGenerateType.Abstract
                || GenerateType == PropertyGenerateType.Virtual
                || GenerateType == PropertyGenerateType.Override
                || IsRequired
                || IsReadOnly
            )
        )
        {
            throw new InvalidOperationException(
                $"Static property '{Name}' cannot be combined with abstract, virtual, override, required, or readonly."
            );
        }

        if (InitMethod is not null && SetMethod is not null)
        {
            throw new InvalidOperationException(
                $"Property '{Name}' cannot define both SetMethod and InitMethod."
            );
        }

        if (GenerateType == PropertyGenerateType.Abstract)
        {
            if (
                hasExpressionBody
                || GetMethod?.IsAuto is false
                || SetMethod?.IsAuto is false
                || InitMethod?.IsAuto is false
            )
                throw new InvalidOperationException(
                    $"Abstract property '{Name}' cannot have an implementation."
                );
            if (string.IsNullOrWhiteSpace(Default) is false)
                throw new InvalidOperationException(
                    $"Abstract property '{Name}' cannot have an initializer."
                );
        }

        if (
            hasExpressionBody
            && (
                SetMethod is not null
                || InitMethod is not null
                || GetMethod?.IsAutoPlaceholder is false
            )
        )
        {
            throw new InvalidOperationException(
                $"Property '{Name}' cannot combine ExpressionBody with a custom getter, setter, or init accessor."
            );
        }
        if (hasExpressionBody && string.IsNullOrWhiteSpace(Default) is false)
        {
            throw new InvalidOperationException(
                $"Property '{Name}' cannot define both ExpressionBody and Default initializer."
            );
        }

        if (
            hasExpressionBody is false
            && GetMethod is null
            && SetMethod is null
            && InitMethod is null
        )
        {
            throw new InvalidOperationException(
                $"Property '{Name}' must define at least one accessor (GetMethod, SetMethod, InitMethod) or ExpressionBody."
            );
        }

        if (string.IsNullOrWhiteSpace(Default) is false)
        {
            var hasAutoAccessor =
                (GetMethod is not null && GetMethod.IsAuto)
                || (SetMethod is not null && SetMethod.IsAuto)
                || (InitMethod is not null && InitMethod.IsAuto);
            if (hasAutoAccessor is false)
            {
                throw new InvalidOperationException(
                    $"Property '{Name}' can only specify Default initializer when at least one defined accessor is auto-implemented."
                );
            }
        }

        if (IsRequired)
        {
            if (hasExpressionBody)
            {
                throw new InvalidOperationException(
                    $"Required property '{Name}' cannot have an ExpressionBody."
                );
            }

            PropertyMethodGenerateInfo? requiredSetter = (PropertyMethodGenerateInfo?)SetMethod
                ?? InitMethod;
            if (requiredSetter is null)
            {
                throw new InvalidOperationException(
                    $"Required property '{Name}' must define a SetMethod or InitMethod accessor."
                );
            }

            if (IsAccessorAtLeastAsAccessible(requiredSetter.Accessibility, Accessibility) is false)
            {
                throw new InvalidOperationException(
                    $"Required property '{Name}' setter or init accessor cannot be less accessible than the property."
                );
            }
        }

        var accessorAccessibilityCount =
            (
                GetMethod is not null && GetMethod.Accessibility != Accessibility.NotApplicable
                    ? 1
                    : 0
            )
            + (
                SetMethod is not null && SetMethod.Accessibility != Accessibility.NotApplicable
                    ? 1
                    : 0
            )
            + (
                InitMethod is not null && InitMethod.Accessibility != Accessibility.NotApplicable
                    ? 1
                    : 0
            );
        if (accessorAccessibilityCount > 0)
        {
            if (GetMethod is null || (SetMethod is null && InitMethod is null))
            {
                throw new InvalidOperationException(
                    $"Property '{Name}' can only specify accessor accessibility when it defines both get and set/init accessors."
                );
            }

            if (accessorAccessibilityCount > 1)
            {
                throw new InvalidOperationException(
                    $"Property '{Name}' cannot specify accessibility on both accessors."
                );
            }

            ValidateAccessorAccessibility(GetMethod, "get");
            ValidateAccessorAccessibility(SetMethod, "set");
            ValidateAccessorAccessibility(InitMethod, "init");
        }
    }

    private void ValidateAccessorAccessibility(
        PropertyMethodGenerateInfo? accessor,
        string accessorName
    )
    {
        if (accessor is null || accessor.Accessibility == Accessibility.NotApplicable)
            return;

        // 属性未显式设置 Accessibility 时无法推断有效可访问性 (例如接口成员默认 public), 不假定为 private,
        // 跳过严格受限比较, 交由编译器或宿主判断
        if (Accessibility == Accessibility.NotApplicable)
            return;

        if (IsAccessorStrictlyMoreRestrictive(accessor.Accessibility, Accessibility) is false)
        {
            throw new InvalidOperationException(
                $"Accessor '{accessorName}' of property '{Name}' must be more restrictive than the property."
            );
        }
    }

    /// <summary>
    /// 判断访问器可访问性是否严格弱于 (可访问域严格小于) 属性可访问性
    /// </summary>
    private static bool IsAccessorStrictlyMoreRestrictive(
        Accessibility accessorAccessibility,
        Accessibility propertyAccessibility
    )
    {
        var effectiveProperty =
            propertyAccessibility == Accessibility.NotApplicable
                ? Accessibility.Private
                : propertyAccessibility;
        return (accessorAccessibility, effectiveProperty) switch
        {
            (Accessibility.Private, Accessibility.ProtectedAndInternal) => true,
            (Accessibility.Private, Accessibility.Protected) => true,
            (Accessibility.Private, Accessibility.Internal) => true,
            (Accessibility.Private, Accessibility.ProtectedOrInternal) => true,
            (Accessibility.Private, Accessibility.Public) => true,
            (Accessibility.ProtectedAndInternal, Accessibility.Protected) => true,
            (Accessibility.ProtectedAndInternal, Accessibility.Internal) => true,
            (Accessibility.ProtectedAndInternal, Accessibility.ProtectedOrInternal) => true,
            (Accessibility.ProtectedAndInternal, Accessibility.Public) => true,
            (Accessibility.Protected, Accessibility.ProtectedOrInternal) => true,
            (Accessibility.Protected, Accessibility.Public) => true,
            (Accessibility.Internal, Accessibility.ProtectedOrInternal) => true,
            (Accessibility.Internal, Accessibility.Public) => true,
            (Accessibility.ProtectedOrInternal, Accessibility.Public) => true,
            _ => false,
        };
    }

    /// <summary>
    /// 判断访问器有效可访问性是否不弱于属性可访问性 (可访问域包含属性可访问域)
    /// </summary>
    private static bool IsAccessorAtLeastAsAccessible(
        Accessibility accessorAccessibility,
        Accessibility propertyAccessibility
    )
    {
        var effectiveProperty =
            propertyAccessibility == Accessibility.NotApplicable
                ? Accessibility.Private
                : propertyAccessibility;
        var effectiveAccessor =
            accessorAccessibility == Accessibility.NotApplicable
                ? effectiveProperty
                : accessorAccessibility;
        return effectiveAccessor == effectiveProperty
            || IsAccessorStrictlyMoreRestrictive(effectiveProperty, effectiveAccessor);
    }

    /// <inheritdoc/>
    public void WriteTo(IndentedTextWriter writer, GeneratorContext? context = null)
    {
        var hasExpressionBody = string.IsNullOrWhiteSpace(ExpressionBody) is false;
        Validate(hasExpressionBody);

        writer.WriteLineCollection(Comment.SplitLine());
        writer.WriteLineCollection(Attributes);
        if (AddDefaultAttributes)
            writer.WriteDefaultAttributes(DefaultAttributes, context);

        writer.WriteIf(Accessibility.ToCode(), " ");
        writer.WriteIf(IsNew, "new ");
        writer.WriteIf(IsStatic, "static ");
        writer.WriteIf(IsSealed, "sealed ");
        writer.WriteIf(IsRequired, "required ");
        writer.WriteIf(IsReadOnly, "readonly ");
        writer.WriteIf(IsUnsafe, "unsafe ");
        writer.WriteIf(GenerateType.ToCode(), " ");
        writer.Write(TypeName);
        writer.Write(' ');
        writer.Write(Name);

        if (hasExpressionBody)
        {
            var expr = ExpressionBody.Trim();
            if (expr.StartsWith("=>", StringComparison.Ordinal) is false)
                expr = "=> " + expr;
            if (expr.EndsWith(";", StringComparison.Ordinal) is false)
                expr += ";";
            writer.Write(' ');
            writer.WriteLine(expr);
            return;
        }

        writer.WriteLine();
        writer.WriteLine("{");
        writer.Indent++;

        GetMethod?.WriteTo(writer);
        if (InitMethod is not null)
            InitMethod.WriteTo(writer);
        else
            SetMethod?.WriteTo(writer);

        writer.Indent--;
        writer.Write("}");

        if (string.IsNullOrWhiteSpace(Default) is false)
        {
            writer.Write($" = {Default}");
            writer.WriteLine(";");
        }
        else
        {
            writer.WriteLine();
        }
    }
}

/// <summary>
/// 属性 Get 方法生成信息
/// </summary>
internal class PropertyGetMethodGenerateInfo : PropertyMethodGenerateInfo
{
    internal bool IsAutoPlaceholder =>
        GenerateType == PropertyMethodGenerateType.Get
        && Accessibility == Accessibility.NotApplicable
        && Attributes is not { Count: > 0 }
        && BodyKind is PropertyAccessorBodyKind.Auto or PropertyAccessorBodyKind.AutoDetect
        && (string.IsNullOrWhiteSpace(Content) || Content.Trim() == ";");

    /// <summary>
    /// 初始化属性 Get 方法生成信息
    /// </summary>
    /// <param name="content">内容</param>
    /// <param name="bodyKind">访问器体类型</param>
    public PropertyGetMethodGenerateInfo(
        string content = ";",
        PropertyAccessorBodyKind bodyKind = PropertyAccessorBodyKind.AutoDetect
    )
        : base(content, PropertyMethodGenerateType.Get, bodyKind) { }

    /// <summary>
    /// 创建自动实现 get; 访问器
    /// </summary>
    /// <returns>Get 访问器构建信息</returns>
    public static PropertyGetMethodGenerateInfo Auto()
    {
        return new PropertyGetMethodGenerateInfo(";", PropertyAccessorBodyKind.Auto);
    }

    /// <summary>
    /// 创建表达式体 get =&gt; expr; 访问器
    /// </summary>
    /// <param name="expression">表达式内容 (可不带 =&gt; 与 ;)</param>
    /// <returns>Get 访问器构建信息</returns>
    public static PropertyGetMethodGenerateInfo Expression(string expression)
    {
        return new PropertyGetMethodGenerateInfo(expression, PropertyAccessorBodyKind.Expression);
    }

    /// <summary>
    /// 创建块体 get { ... } 访问器
    /// </summary>
    /// <param name="statements">内部语句</param>
    /// <returns>Get 访问器构建信息</returns>
    public static PropertyGetMethodGenerateInfo Block(string statements)
    {
        return new PropertyGetMethodGenerateInfo(statements, PropertyAccessorBodyKind.Block);
    }
}

/// <summary>
/// 属性 Set 方法生成信息
/// </summary>
internal class PropertySetMethodGenerateInfo : PropertyMethodGenerateInfo
{
    /// <summary>
    /// 初始化属性 Set 方法生成信息
    /// </summary>
    /// <param name="content">内容</param>
    /// <param name="bodyKind">访问器体类型</param>
    public PropertySetMethodGenerateInfo(
        string content = ";",
        PropertyAccessorBodyKind bodyKind = PropertyAccessorBodyKind.AutoDetect
    )
        : base(content, PropertyMethodGenerateType.Set, bodyKind) { }

    /// <summary>
    /// 创建自动实现 set; 访问器
    /// </summary>
    /// <returns>Set 访问器构建信息</returns>
    public static PropertySetMethodGenerateInfo Auto()
    {
        return new PropertySetMethodGenerateInfo(";", PropertyAccessorBodyKind.Auto);
    }

    /// <summary>
    /// 创建表达式体 set =&gt; expr; 访问器
    /// </summary>
    /// <param name="expression">表达式内容 (可不带 =&gt; 与 ;)</param>
    /// <returns>Set 访问器构建信息</returns>
    public static PropertySetMethodGenerateInfo Expression(string expression)
    {
        return new PropertySetMethodGenerateInfo(expression, PropertyAccessorBodyKind.Expression);
    }

    /// <summary>
    /// 创建块体 set { ... } 访问器
    /// </summary>
    /// <param name="statements">内部语句</param>
    /// <returns>Set 访问器构建信息</returns>
    public static PropertySetMethodGenerateInfo Block(string statements)
    {
        return new PropertySetMethodGenerateInfo(statements, PropertyAccessorBodyKind.Block);
    }
}

/// <summary>
/// 属性 Init 方法生成信息
/// </summary>
internal class PropertyInitMethodGenerateInfo : PropertyMethodGenerateInfo
{
    /// <summary>
    /// 初始化属性 Init 方法生成信息
    /// </summary>
    /// <param name="content">内容</param>
    /// <param name="bodyKind">访问器体类型</param>
    public PropertyInitMethodGenerateInfo(
        string content = ";",
        PropertyAccessorBodyKind bodyKind = PropertyAccessorBodyKind.AutoDetect
    )
        : base(content, PropertyMethodGenerateType.Init, bodyKind) { }

    /// <summary>
    /// 创建自动实现 init; 访问器
    /// </summary>
    /// <returns>Init 访问器构建信息</returns>
    public static PropertyInitMethodGenerateInfo Auto()
    {
        return new PropertyInitMethodGenerateInfo(";", PropertyAccessorBodyKind.Auto);
    }

    /// <summary>
    /// 创建表达式体 init =&gt; expr; 访问器
    /// </summary>
    /// <param name="expression">表达式内容 (可不带 =&gt; 与 ;)</param>
    /// <returns>Init 访问器构建信息</returns>
    public static PropertyInitMethodGenerateInfo Expression(string expression)
    {
        return new PropertyInitMethodGenerateInfo(expression, PropertyAccessorBodyKind.Expression);
    }

    /// <summary>
    /// 创建块体 init { ... } 访问器
    /// </summary>
    /// <param name="statements">内部语句</param>
    /// <returns>Init 访问器构建信息</returns>
    public static PropertyInitMethodGenerateInfo Block(string statements)
    {
        return new PropertyInitMethodGenerateInfo(statements, PropertyAccessorBodyKind.Block);
    }
}

/// <summary>
/// 属性访问器体输出模式
/// </summary>
internal enum PropertyAccessorBodyKind
{
    /// <summary>
    /// 自动识别 (空白或 ";" 为自动实现, "=>" 开头为表达式体, 单个顶层 "{ ... }" 原样输出, 其余自动包裹大括号)
    /// </summary>
    AutoDetect,

    /// <summary>
    /// 自动实现 (输出 ";")
    /// </summary>
    Auto,

    /// <summary>
    /// 表达式体 (自动补齐 "=>" 与 ";")
    /// </summary>
    Expression,

    /// <summary>
    /// 语句块 (始终用 "{ ... }" 包裹 Content)
    /// </summary>
    Block,
}

/// <summary>
/// 属性方法生成信息
/// </summary>
internal class PropertyMethodGenerateInfo
{
    /// <summary>
    /// 初始化属性方法生成信息
    /// </summary>
    /// <param name="content">内容</param>
    /// <param name="generateType">生成类型</param>
    /// <param name="bodyKind">访问器体模式</param>
    public PropertyMethodGenerateInfo(
        string content,
        PropertyMethodGenerateType generateType,
        PropertyAccessorBodyKind bodyKind = PropertyAccessorBodyKind.AutoDetect
    )
    {
        Content = content ?? string.Empty;
        GenerateType = generateType;
        BodyKind = bodyKind;
    }

    /// <summary>
    /// 特性
    /// </summary>
    public List<AttributeGenerateInfo>? Attributes { get; set; }

    /// <summary>
    /// 可访问性 (设置时必须同时定义 get 与 set/init 两个访问器, 仅能设置一个访问器, 且访问器可访问性必须严格比属性更受限;
    /// 属性未设置 Accessibility 时不假定为 private, 跳过该严格比较并交由编译器或宿主判断)
    /// </summary>
    public Accessibility Accessibility { get; set; }

    /// <summary>
    /// 生成类型
    /// </summary>
    public PropertyMethodGenerateType GenerateType { get; set; }

    /// <summary>
    /// 访问器体输出模式
    /// </summary>
    public PropertyAccessorBodyKind BodyKind { get; set; }

    /// <summary>
    /// 内容 (支持 ";", "=> expr;", "{ ... }" 或直接语句体)
    /// </summary>
    public string Content { get; set; }

    internal bool IsAuto =>
        BodyKind == PropertyAccessorBodyKind.Auto
        || (
            BodyKind == PropertyAccessorBodyKind.AutoDetect
            && (string.IsNullOrWhiteSpace(Content) || Content.Trim() == ";")
        );

    /// <inheritdoc/>
    public override string ToString()
    {
        using var stringStream = new StringWriter();
        using var writer = new IndentedTextWriter(stringStream);
        WriteTo(writer);
        return stringStream.ToString();
    }

    /// <summary>
    /// 写入至指定写入器
    /// </summary>
    /// <param name="writer">写入器</param>
    public void WriteTo(IndentedTextWriter writer)
    {
        writer.WriteLineCollection(Attributes);
        writer.WriteIf(Accessibility.ToCode(), " ");
        writer.Write(GenerateType.ToCode());

        if (IsAuto)
        {
            writer.WriteLine(";");
            return;
        }

        var trimmed = (Content ?? string.Empty).Trim();

        if (BodyKind == PropertyAccessorBodyKind.Expression)
        {
            WriteExpressionAccessor(writer, trimmed);
            return;
        }

        if (BodyKind == PropertyAccessorBodyKind.Block)
        {
            WriteWrappedBlock(writer, Content ?? string.Empty);
            return;
        }

        if (trimmed.StartsWith("=>", StringComparison.Ordinal))
        {
            WriteExpressionAccessor(writer, trimmed);
        }
        else if (IsSingleWrappedBlock(trimmed))
        {
            writer.WriteLine();
            writer.WriteCodeLines(Content ?? string.Empty);
        }
        else
        {
            WriteWrappedBlock(writer, Content ?? string.Empty);
        }
    }

    private static void WriteExpressionAccessor(IndentedTextWriter writer, string trimmed)
    {
        var expr = trimmed;
        if (expr.StartsWith("=>", StringComparison.Ordinal) is false)
            expr = "=> " + expr;
        if (expr.EndsWith(";", StringComparison.Ordinal) is false)
            expr += ";";
        writer.Write(' ');
        writer.WriteLine(expr);
    }

    private static void WriteWrappedBlock(IndentedTextWriter writer, string content)
    {
        writer.WriteLine();
        writer.WriteLine("{");
        writer.Indent++;
        if (string.IsNullOrEmpty(content) is false)
            writer.WriteCodeLines(content);
        writer.Indent--;
        writer.WriteLine("}");
    }

    private static bool IsSingleWrappedBlock(string trimmed)
    {
        if (trimmed.Length < 2 || trimmed[0] != '{' || trimmed[trimmed.Length - 1] != '}')
            return false;

        var depth = 0;
        var i = 0;
        var length = trimmed.Length;

        while (i < length)
        {
            var c = trimmed[i];
            var next = i + 1 < length ? trimmed[i + 1] : '\0';

            // 单行注释
            if (c == '/' && next == '/')
            {
                i += 2;
                while (i < length && trimmed[i] != '\n')
                    i++;
                continue;
            }

            // 块注释
            if (c == '/' && next == '*')
            {
                i += 2;
                while (i + 1 < length && (trimmed[i] != '*' || trimmed[i + 1] != '/'))
                    i++;
                i += 2;
                continue;
            }

            // 字符字面量
            if (c == '\'')
            {
                i = SkipCharLiteral(trimmed, i);
                continue;
            }

            // 字符串字面量 (普通 / 逐字 @"" / 内插 $"" / @$"" / $@"" / 原始 """...""" / $$"""...""")
            if (TrySkipStringLiteral(trimmed, ref i))
                continue;

            if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth < 0)
                    return false;
                if (depth == 0 && i < length - 1)
                    return false;
            }

            i++;
        }

        return depth == 0;
    }

    private static int SkipCharLiteral(string text, int start)
    {
        var i = start + 1;
        while (i < text.Length)
        {
            if (text[i] == '\\')
            {
                i += 2;
                continue;
            }
            if (text[i] == '\'')
                return i + 1;
            i++;
        }
        return text.Length;
    }

    private static bool TrySkipStringLiteral(string text, ref int index)
    {
        var length = text.Length;
        var start = index;
        var dollarCount = 0;
        var isVerbatim = false;

        while (start < length)
        {
            var ch = text[start];
            if (ch == '$')
            {
                dollarCount++;
                start++;
            }
            else if (ch == '@' && isVerbatim is false)
            {
                isVerbatim = true;
                start++;
            }
            else
            {
                break;
            }
        }

        if (start >= length || text[start] != '"')
            return false;

        // 原始字符串字面量 (三个及以上连续引号, 且不含 @)
        var quoteCount = 0;
        while (start + quoteCount < length && text[start + quoteCount] == '"')
            quoteCount++;

        if (isVerbatim is false && quoteCount >= 3)
        {
            index = SkipRawStringLiteral(text, start + quoteCount, quoteCount, dollarCount);
            return true;
        }

        if (isVerbatim)
        {
            index = SkipVerbatimStringLiteral(text, start + 1, isInterpolated: dollarCount > 0);
            return true;
        }

        index = SkipNormalStringLiteral(text, start + 1, isInterpolated: dollarCount > 0);
        return true;
    }

    private static int SkipNormalStringLiteral(string text, int i, bool isInterpolated)
    {
        while (i < text.Length)
        {
            var ch = text[i];
            if (ch == '\\')
            {
                i += 2;
                continue;
            }
            if (isInterpolated && ch == '{')
            {
                if (i + 1 < text.Length && text[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }
                i = SkipInterpolationHole(text, i + 1, braceDepth: 1);
                continue;
            }
            if (ch == '"')
                return i + 1;
            i++;
        }
        return text.Length;
    }

    private static int SkipVerbatimStringLiteral(string text, int i, bool isInterpolated)
    {
        while (i < text.Length)
        {
            var ch = text[i];
            if (ch == '"')
            {
                if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            if (isInterpolated && ch == '{')
            {
                if (i + 1 < text.Length && text[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }
                i = SkipInterpolationHole(text, i + 1, braceDepth: 1);
                continue;
            }
            i++;
        }
        return text.Length;
    }

    private static int SkipRawStringLiteral(
        string text,
        int i,
        int quoteDelimiterLength,
        int dollarCount
    )
    {
        var length = text.Length;
        while (i < length)
        {
            var ch = text[i];
            if (dollarCount > 0 && ch == '{')
            {
                var openCount = 0;
                while (i + openCount < length && text[i + openCount] == '{')
                    openCount++;

                if (openCount >= dollarCount)
                {
                    i = SkipRawInterpolationHole(text, i + openCount, dollarCount);
                    continue;
                }
                i += openCount;
                continue;
            }

            if (ch == '"')
            {
                var closeCount = 0;
                while (i + closeCount < length && text[i + closeCount] == '"')
                    closeCount++;

                if (closeCount >= quoteDelimiterLength)
                    return i + closeCount;
                i += closeCount;
                continue;
            }

            i++;
        }
        return length;
    }

    private static int SkipInterpolationHole(string text, int i, int braceDepth)
    {
        var length = text.Length;
        while (i < length && braceDepth > 0)
        {
            var ch = text[i];
            var next = i + 1 < length ? text[i + 1] : '\0';
            if (ch == '/' && next == '/')
            {
                i += 2;
                while (i < length && text[i] != '\n')
                    i++;
                continue;
            }
            if (ch == '/' && next == '*')
            {
                i += 2;
                while (i + 1 < length && (text[i] != '*' || text[i + 1] != '/'))
                    i++;
                i += 2;
                continue;
            }
            if (ch == '\'')
            {
                i = SkipCharLiteral(text, i);
                continue;
            }
            if (TrySkipStringLiteral(text, ref i))
                continue;

            if (ch == '{')
                braceDepth++;
            else if (ch == '}')
                braceDepth--;

            i++;
        }
        return i;
    }

    private static int SkipRawInterpolationHole(string text, int i, int requiredCloseBraces)
    {
        var length = text.Length;
        var nestedBraceDepth = 0;
        while (i < length)
        {
            var ch = text[i];
            var next = i + 1 < length ? text[i + 1] : '\0';
            if (ch == '/' && next == '/')
            {
                i += 2;
                while (i < length && text[i] != '\n')
                    i++;
                continue;
            }
            if (ch == '/' && next == '*')
            {
                i += 2;
                while (i + 1 < length && (text[i] != '*' || text[i + 1] != '/'))
                    i++;
                i += 2;
                continue;
            }
            if (ch == '\'')
            {
                i = SkipCharLiteral(text, i);
                continue;
            }
            if (TrySkipStringLiteral(text, ref i))
                continue;

            if (ch == '{')
            {
                nestedBraceDepth++;
                i++;
                continue;
            }

            if (ch == '}')
            {
                if (nestedBraceDepth > 0)
                {
                    nestedBraceDepth--;
                    i++;
                    continue;
                }

                var closeCount = 0;
                while (i + closeCount < length && text[i + closeCount] == '}')
                    closeCount++;

                i += closeCount;
                if (closeCount >= requiredCloseBraces)
                    return i;
                continue;
            }
            i++;
        }
        return length;
    }
}

/// <summary>
/// 属性生成类型
/// </summary>
internal enum PropertyGenerateType
{
    /// <summary>
    /// 普通
    /// </summary>
    None,

    /// <summary>
    /// 部分属性
    /// </summary>
    Partial,

    /// <summary>
    /// 虚属性
    /// </summary>
    Virtual,

    /// <summary>
    /// 重写属性
    /// </summary>
    Override,

    /// <summary>
    /// 抽象属性
    /// </summary>
    Abstract,
}

/// <summary>
/// 属性方法生成类型
/// </summary>
internal enum PropertyMethodGenerateType
{
    /// <summary>
    /// Get 方法
    /// </summary>
    Get,

    /// <summary>
    /// Set 方法
    /// </summary>
    Set,

    /// <summary>
    /// Init 方法
    /// </summary>
    Init,
}
