#nullable enable

using System;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// IParameterSymbol 扩展方法
/// </summary>
internal static class IParameterSymbolExtensions
{
    /// <summary>
    /// 将参数的显式默认值格式化为合法的 C# 字面量表达式 (要求 parameter.HasExplicitDefaultValue 为 true)
    /// </summary>
    /// <param name="parameter">参数符号</param>
    /// <returns>C# 字面量字符串; 若无显式默认值则返回空字符串</returns>
    public static string FormatDefaultValue(this IParameterSymbol parameter)
    {
        if (parameter is null)
            throw new ArgumentNullException(nameof(parameter));
        if (parameter.HasExplicitDefaultValue is false)
            return string.Empty;

        var value = parameter.ExplicitDefaultValue;
        var type = parameter.Type;
        if (value is null)
            return type.IsValueType && type.IsNullableValueType() is false ? "default" : "null";

        var unwrapped = type.UnwrapNullable();
        if (unwrapped.TypeKind == TypeKind.Enum)
        {
            var enumTypeName = unwrapped.GetGlobalFullName(includeNullability: false);
            var formattedNumber = SymbolDisplay.FormatPrimitive(
                value,
                quoteStrings: false,
                useHexadecimalNumbers: false
            );
            return $"({enumTypeName})({formattedNumber})";
        }

        if (unwrapped.SpecialType == SpecialType.System_IntPtr)
        {
            var formattedPtr = SymbolDisplay.FormatPrimitive(
                value,
                quoteStrings: false,
                useHexadecimalNumbers: false
            ) ?? "0";
            return $"(nint)({formattedPtr})";
        }

        if (unwrapped.SpecialType == SpecialType.System_UIntPtr)
        {
            var formattedUPtr = SymbolDisplay.FormatPrimitive(
                value,
                quoteStrings: false,
                useHexadecimalNumbers: false
            ) ?? "0";
            return $"(nuint)({formattedUPtr})";
        }

        if (value is float f)
        {
            if (float.IsNaN(f))
                return "float.NaN";
            if (float.IsPositiveInfinity(f))
                return "float.PositiveInfinity";
            if (float.IsNegativeInfinity(f))
                return "float.NegativeInfinity";
            return f.ToString("G9", CultureInfo.InvariantCulture) + "f";
        }

        if (value is double d)
        {
            if (double.IsNaN(d))
                return "double.NaN";
            if (double.IsPositiveInfinity(d))
                return "double.PositiveInfinity";
            if (double.IsNegativeInfinity(d))
                return "double.NegativeInfinity";
            return d.ToString("G17", CultureInfo.InvariantCulture) + "d";
        }

        if (value is decimal dec)
            return dec.ToString(CultureInfo.InvariantCulture) + "m";
        if (value is long l)
        {
            return l == long.MinValue
                ? "long.MinValue"
                : l.ToString(CultureInfo.InvariantCulture) + "L";
        }
        if (value is ulong ul)
            return ul.ToString(CultureInfo.InvariantCulture) + "UL";
        if (value is uint ui)
            return ui.ToString(CultureInfo.InvariantCulture) + "U";

        return SymbolDisplay.FormatPrimitive(
            value,
            quoteStrings: true,
            useHexadecimalNumbers: false
        ) ?? "default";
    }

    /// <summary>
    /// 从 IParameterSymbol 直接构建 ParameterGenerateInfo (自动保留类型, 可空注解, this/ref/out/in/params 修饰符与显式默认值)
    /// </summary>
    /// <param name="parameter">参数符号</param>
    /// <param name="overrideName">可选覆盖参数名</param>
    /// <param name="includeNullability">是否保留类型可空引用注解</param>
    /// <param name="preserveExtensionThis">当参数为扩展方法首参时是否保留 this 修饰符 (生成非扩展包装方法时可传 false)</param>
    /// <returns>参数构建信息</returns>
    public static ParameterGenerateInfo ToGenerateInfo(
        this IParameterSymbol parameter,
        string? overrideName = null,
        bool includeNullability = true,
        bool preserveExtensionThis = false
    )
    {
        if (parameter is null)
            throw new ArgumentNullException(nameof(parameter));

        var rawName = string.IsNullOrWhiteSpace(overrideName) ? parameter.Name : overrideName!;
        var normalizedName = rawName.StartsWith("@", StringComparison.Ordinal)
            ? rawName
            : rawName.EscapeIdentifierIfKeyword();
        var info = new ParameterGenerateInfo(
            parameter.Type.GetGlobalFullName(includeNullability),
            normalizedName
        );

        if (
            preserveExtensionThis
            && parameter.Ordinal == 0
            && parameter.ContainingSymbol is IMethodSymbol { IsExtensionMethod: true } method
            && method.MethodKind != MethodKind.ReducedExtension
        )
        {
            info.GenerateType = ParameterGenerateType.This;
        }
        else if (parameter.IsParams)
        {
            info.GenerateType = ParameterGenerateType.Params;
        }
        else
        {
            info.GenerateType = parameter.RefKind switch
            {
                RefKind.Ref => ParameterGenerateType.Ref,
                RefKind.Out => ParameterGenerateType.Out,
                RefKind.In => ParameterGenerateType.In,
                RefKind.RefReadOnlyParameter => ParameterGenerateType.In,
                _ => ParameterGenerateType.None,
            };
        }

        if (parameter.HasExplicitDefaultValue)
            info.Default = parameter.FormatDefaultValue();

        return info;
    }
}
