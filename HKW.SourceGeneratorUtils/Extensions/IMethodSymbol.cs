#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// IMethodSymbol 扩展方法
/// </summary>
internal static class IMethodSymbolExtensions
{
    /// <summary>
    /// 沿重写链回溯至最初声明的虚/抽象方法定义 (非重写方法返回其原始定义)
    /// </summary>
    /// <param name="methodSymbol">方法符号</param>
    /// <returns>最初声明的方法定义</returns>
    public static IMethodSymbol GetBaseDefinition(this IMethodSymbol methodSymbol)
    {
        if (methodSymbol is null)
            throw new ArgumentNullException(nameof(methodSymbol));

        var current = methodSymbol;
        while (current.IsOverride && current.OverriddenMethod is not null)
            current = current.OverriddenMethod;
        return current.OriginalDefinition;
    }

    /// <summary>
    /// 构建无参调用语句 (支持仅有可选参数或 params 参数的方法)
    /// </summary>
    /// <param name="methodSymbol">方法</param>
    /// <param name="source">调用源对象或类型表达式</param>
    /// <returns>调用语句</returns>
    /// <exception cref="ArgumentNullException">methodSymbol 为 null</exception>
    /// <exception cref="ArgumentException">方法存在必填参数</exception>
    public static string BuildInvocationStatement(
        this IMethodSymbol methodSymbol,
        string? source = null
    )
    {
        return BuildInvocationStatement(
            methodSymbol,
            source,
            Array.Empty<string>(),
            typeArguments: null,
            awaitTask: true,
            configureAwaitFalse: false,
            includeInModifier: false
        );
    }

    /// <summary>
    /// 构建带参调用语句 (自动适配 ref/out/ref readonly, 可选参数与 params 可变参数; 默认不对 in 与 ref readonly 参数强制添加 in 修饰符以兼容字面量与右值)
    /// </summary>
    /// <param name="methodSymbol">方法</param>
    /// <param name="source">调用源对象或类型表达式, 为空时直接调用方法名</param>
    /// <param name="parameters">实参表达式数组</param>
    /// <returns>调用语句</returns>
    /// <exception cref="ArgumentNullException">methodSymbol 或 parameters 为 null</exception>
    /// <exception cref="ArgumentException">实参数量不在方法可接受范围内</exception>
    public static string BuildInvocationStatement(
        this IMethodSymbol methodSymbol,
        string? source,
        params string[] parameters
    )
    {
        if (parameters is null)
            throw new ArgumentNullException(nameof(parameters));

        return BuildInvocationStatement(
            methodSymbol,
            source,
            (IReadOnlyList<string>)parameters,
            typeArguments: null,
            awaitTask: true,
            configureAwaitFalse: false,
            includeInModifier: false
        );
    }

    /// <summary>
    /// 构建完整调用语句 (支持泛型类型实参, ref/out/ref readonly 自动修饰, 可选 in 修饰符, 可选参数, params 及 await / ConfigureAwait(false) 控制)
    /// </summary>
    /// <param name="methodSymbol">方法</param>
    /// <param name="source">调用源对象或类型表达式, 为空时直接调用方法名</param>
    /// <param name="parameters">实参表达式列表</param>
    /// <param name="typeArguments">可选泛型类型实参列表</param>
    /// <param name="awaitTask">对于 Task/ValueTask 返回值是否自动添加 await 前缀</param>
    /// <param name="configureAwaitFalse">当 awaitTask 为 true 且返回 Task/ValueTask 时是否追加 .ConfigureAwait(false)</param>
    /// <param name="includeInModifier">对于 in 与 ref readonly 参数是否显式添加 in 修饰符 (默认 false 以兼容字面量与右值表达式; 显式开启时保留实参已有的 ref/in 前缀)</param>
    /// <returns>调用语句</returns>
    /// <exception cref="ArgumentNullException">methodSymbol 为 null</exception>
    /// <exception cref="ArgumentException">实参数量或泛型实参数量不合法</exception>
    public static string BuildInvocationStatement(
        this IMethodSymbol methodSymbol,
        string? source,
        IReadOnlyList<string>? parameters,
        IReadOnlyList<string>? typeArguments = null,
        bool awaitTask = true,
        bool configureAwaitFalse = false,
        bool includeInModifier = false
    )
    {
        if (methodSymbol is null)
            throw new ArgumentNullException(nameof(methodSymbol));

        var actualParams = parameters ?? Array.Empty<string>();
        var methodParams = methodSymbol.Parameters;
        // 未归约扩展方法的第一个参数是 this 接收者, 已由 source 表达, 不参与实参计数与格式化
        var paramOffset =
            methodSymbol.IsExtensionMethod && methodSymbol.MethodKind != MethodKind.ReducedExtension
                ? 1
                : 0;
        var paramCount = methodParams.Length - paramOffset;
        var hasParams = paramCount > 0 && methodParams[methodParams.Length - 1].IsParams;
        var requiredCount = 0;
        for (var i = 0; i < paramCount; i++)
        {
            var parameter = methodParams[i + paramOffset];
            if (parameter.IsOptional is false && parameter.IsParams is false)
                requiredCount = i + 1;
        }

        if (actualParams.Count < requiredCount)
        {
            throw new ArgumentException(
                $"Method '{methodSymbol.Name}' requires at least {requiredCount} parameters, but received {actualParams.Count}.",
                nameof(parameters)
            );
        }

        if (hasParams is false && actualParams.Count > paramCount)
        {
            throw new ArgumentException(
                $"Method '{methodSymbol.Name}' accepts at most {paramCount} parameters, but received {actualParams.Count}.",
                nameof(parameters)
            );
        }

        var genericSuffix = string.Empty;
        if (typeArguments is not null && typeArguments.Count > 0)
        {
            if (methodSymbol.Arity != typeArguments.Count)
            {
                throw new ArgumentException(
                    $"Method '{methodSymbol.Name}' expects {methodSymbol.Arity} type arguments, but received {typeArguments.Count}.",
                    nameof(typeArguments)
                );
            }
            genericSuffix = $"<{string.Join(", ", typeArguments)}>";
        }

        var formattedArgs = new string[actualParams.Count];
        for (var i = 0; i < actualParams.Count; i++)
        {
            var arg = actualParams[i];
            if (i < paramCount && methodParams[i + paramOffset].IsParams is false)
            {
                formattedArgs[i] = FormatArgumentWithRefKind(
                    arg,
                    methodParams[i + paramOffset].RefKind,
                    includeInModifier
                );
            }
            else
            {
                formattedArgs[i] = arg;
            }
        }

        var isTask = methodSymbol.ReturnType.IsTaskLike();
        var useAwait = awaitTask && isTask;
        var prefix = useAwait ? "await " : string.Empty;
        var target = string.IsNullOrWhiteSpace(source) ? string.Empty : source + ".";
        var methodName = methodSymbol.Name.EscapeIdentifierIfKeyword();
        var suffix = useAwait && configureAwaitFalse ? ".ConfigureAwait(false)" : string.Empty;
        return $"{prefix}{target}{methodName}{genericSuffix}({string.Join(", ", formattedArgs)}){suffix};";
    }

    private static string FormatArgumentWithRefKind(
        string argument,
        RefKind refKind,
        bool includeInModifier
    )
    {
        var trimmed = argument.TrimStart();
        switch (refKind)
        {
            case RefKind.Ref:
                return HasModifierPrefix(trimmed, "ref") ? argument : "ref " + argument;
            case RefKind.Out:
                return HasModifierPrefix(trimmed, "out") ? argument : "out " + argument;
            case RefKind.In:
                if (includeInModifier is false)
                    return argument;
                if (HasModifierPrefix(trimmed, "ref") || HasModifierPrefix(trimmed, "in"))
                    return argument;
                return "in " + argument;
            case RefKind.RefReadOnlyParameter:
                if (includeInModifier is false)
                    return argument;
                if (HasModifierPrefix(trimmed, "ref") || HasModifierPrefix(trimmed, "in"))
                    return argument;
                return "in " + argument;
            default:
                return argument;
        }
    }

    private static bool HasModifierPrefix(string trimmed, string modifier)
    {
        return trimmed.Length > modifier.Length
            && trimmed.StartsWith(modifier, StringComparison.Ordinal)
            && char.IsWhiteSpace(trimmed[modifier.Length]);
    }
}
