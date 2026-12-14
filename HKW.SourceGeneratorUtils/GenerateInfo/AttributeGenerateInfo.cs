#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 特性构建信息 (仅用于 RegisterSourceOutput 阶段的代码生成, 切勿直接作为增量管线模型缓存)
/// </summary>
internal class AttributeGenerateInfo
{
    private string _rawText = string.Empty;
    private string _typeName = string.Empty;
    private List<string>? _arguments;

    /// <summary>
    /// 使用原始特性文本或特性类型名称初始化 (自动识别是否已包含方括号)
    /// </summary>
    /// <param name="typeNameOrRaw">特性类型名称或已带方括号的完整特性字符串</param>
    public AttributeGenerateInfo(string typeNameOrRaw)
    {
        if (string.IsNullOrWhiteSpace(typeNameOrRaw))
            throw new ArgumentException("Attribute name cannot be null or whitespace.", nameof(typeNameOrRaw));

        var trimmed = typeNameOrRaw.Trim();
        if (trimmed.StartsWith("[", StringComparison.Ordinal) && trimmed.EndsWith("]", StringComparison.Ordinal))
        {
            _rawText = trimmed;
        }
        else
        {
            _typeName = trimmed;
        }
    }

    /// <summary>
    /// 使用特性类型名称与实参表达式初始化
    /// </summary>
    /// <param name="typeName">特性类型名称 (不含方括号)</param>
    /// <param name="arguments">位置参数或命名参数表达式 (例如 "\"abc\"", "Name = \"x\"")</param>
    public AttributeGenerateInfo(string typeName, params string[] arguments)
    {
        if (string.IsNullOrWhiteSpace(typeName))
            throw new ArgumentException("Attribute type name cannot be null or whitespace.", nameof(typeName));

        _typeName = typeName.Trim();
        if (arguments is not null && arguments.Length > 0)
            _arguments = new List<string>(arguments);
    }

    /// <summary>
    /// 使用特性类型符号与实参表达式初始化
    /// </summary>
    /// <param name="type">特性类型符号</param>
    /// <param name="arguments">位置参数或命名参数表达式</param>
    public AttributeGenerateInfo(ITypeSymbol type, params string[] arguments)
        : this(type.GetGlobalFullName(includeNullability: false), arguments) { }

    /// <summary>
    /// 直接从已带方括号的原始特性字符串创建实例
    /// </summary>
    /// <param name="rawAttribute">原始特性文本, 例如 [global::System.Obsolete]</param>
    /// <returns>特性构建信息</returns>
    public static AttributeGenerateInfo FromRaw(string rawAttribute)
    {
        if (string.IsNullOrWhiteSpace(rawAttribute))
            throw new ArgumentException("Raw attribute text cannot be null or whitespace.", nameof(rawAttribute));

        var trimmed = rawAttribute.Trim();
        if (trimmed.StartsWith("[", StringComparison.Ordinal) is false)
            trimmed = "[" + trimmed + "]";
        return new AttributeGenerateInfo(trimmed);
    }

    /// <summary>
    /// 原始完整特性文本 (含方括号, 非空时优先直接输出)
    /// </summary>
    public string RawText
    {
        get => _rawText;
        set => _rawText = value ?? string.Empty;
    }

    /// <summary>
    /// 特性类型名称 (不含方括号; 设置非空值时将自动清空 RawText 以避免旧原始文本覆盖修改)
    /// </summary>
    public string TypeName
    {
        get => _typeName;
        set
        {
            _typeName = value ?? string.Empty;
            if (string.IsNullOrWhiteSpace(_typeName) is false)
                _rawText = string.Empty;
        }
    }

    /// <summary>
    /// 特性实参表达式集合 (位置参数或 Name = Value 命名参数)
    /// </summary>
    /// <exception cref="InvalidOperationException">当实例由原始文本初始化且未设置 TypeName 时尝试赋值非空实参</exception>
    public List<string>? Arguments
    {
        get => _arguments;
        set
        {
            if (
                value is not null
                && value.Count > 0
                && string.IsNullOrWhiteSpace(_typeName)
                && string.IsNullOrWhiteSpace(_rawText) is false
            )
            {
                throw new InvalidOperationException(
                    "Cannot assign Arguments when AttributeGenerateInfo is initialized with RawText without TypeName. Set TypeName first."
                );
            }

            _arguments = value;
            if (value is not null && string.IsNullOrWhiteSpace(_typeName) is false)
                _rawText = string.Empty;
        }
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        if (string.IsNullOrWhiteSpace(_rawText) is false)
            return _rawText;

        if (_arguments is null || _arguments.Count == 0)
            return $"[{_typeName}]";

        return $"[{_typeName}({string.Join(", ", _arguments)})]";
    }
}
