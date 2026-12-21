#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// ITypeSymbol 扩展方法
/// </summary>
internal static class ITypeSymbolExtensions
{
    private static readonly SymbolDisplayFormat FullyQualifiedNullableFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
            SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions
                | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
        );

    private static readonly SymbolDisplayFormat ErrorMessageNullableFormat =
        SymbolDisplayFormat.CSharpErrorMessageFormat.WithMiscellaneousOptions(
            SymbolDisplayFormat.CSharpErrorMessageFormat.MiscellaneousOptions
                | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
        );

    /// <summary>
    /// 是否为指定特殊类型
    /// </summary>
    /// <param name="symbol">符号类型</param>
    /// <param name="specialType">特殊类型</param>
    /// <returns>是否为特殊类型</returns>
    public static bool IsSpecialType(this ITypeSymbol symbol, SpecialType specialType)
    {
        return symbol.SpecialType == specialType;
    }

    /// <summary>
    /// 是否为可空值类型 (System.Nullable&lt;T&gt;)
    /// </summary>
    /// <param name="symbol">类型符号</param>
    /// <returns>是否为 Nullable&lt;T&gt;</returns>
    public static bool IsNullableValueType(this ITypeSymbol symbol)
    {
        return symbol is INamedTypeSymbol named
            && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
    }

    /// <summary>
    /// 是否为可空类型 (包含可空值类型 Nullable&lt;T&gt; 与显式标注的引用可空类型 T?)
    /// </summary>
    /// <param name="symbol">类型符号</param>
    /// <returns>是否为可空类型</returns>
    public static bool IsNullableType(this ITypeSymbol symbol)
    {
        return symbol.NullableAnnotation == NullableAnnotation.Annotated
            || symbol.IsNullableValueType();
    }

    /// <summary>
    /// 拆包可空类型 (若是 Nullable&lt;T&gt; 返回 T; 若 removeNullableAnnotation 为 true 则同时移除引用类型的可空注解)
    /// </summary>
    /// <param name="symbol">类型符号</param>
    /// <param name="removeNullableAnnotation">是否同时移除引用类型的 NullableAnnotation.Annotated</param>
    /// <returns>拆包后的类型符号</returns>
    public static ITypeSymbol UnwrapNullable(
        this ITypeSymbol symbol,
        bool removeNullableAnnotation = false
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));

        if (
            symbol is INamedTypeSymbol named
            && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
        )
            return named.TypeArguments[0];

        if (removeNullableAnnotation && symbol.NullableAnnotation == NullableAnnotation.Annotated)
            return symbol.WithNullableAnnotation(NullableAnnotation.NotAnnotated);

        return symbol;
    }

    /// <summary>
    /// 获取类型所属命名空间字符串, 位于全局命名空间时返回 null
    /// </summary>
    /// <param name="symbol">类型符号</param>
    /// <returns>命名空间或 null</returns>
    public static string? GetNamespaceOrNull(this ITypeSymbol symbol)
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));

        return symbol.ContainingNamespace is null || symbol.ContainingNamespace.IsGlobalNamespace
            ? null
            : symbol.ContainingNamespace.ToDisplayString();
    }

    /// <summary>
    /// 尝试提取类型自身或其实现的接口/基类匹配指定泛型定义时的闭合类型实参列表
    /// </summary>
    /// <param name="symbol">类型符号</param>
    /// <param name="genericTypeFullName">泛型类型或接口全名 (例如 System.Collections.Generic.IEnumerable&lt;T&gt; 或 System.Collections.Generic.IEnumerable`1)</param>
    /// <param name="typeArguments">闭合的类型实参列表</param>
    /// <returns>是否匹配成功</returns>
    public static bool TryGetGenericTypeArguments(
        this ITypeSymbol symbol,
        string genericTypeFullName,
        out ImmutableArray<ITypeSymbol> typeArguments
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));
        if (genericTypeFullName is null)
            throw new ArgumentNullException(nameof(genericTypeFullName));

        var normalized = NormalizeTypeNameForComparison(genericTypeFullName, out var isGlobal);

        if (
            symbol is INamedTypeSymbol namedSelf
            && MatchesTypeName(namedSelf, normalized, isGlobal)
        )
        {
            typeArguments = namedSelf.TypeArguments;
            return true;
        }

        var matchedBase = GetBaseTypeCore(symbol, normalized, isGlobal);
        if (matchedBase is not null)
        {
            typeArguments = matchedBase.TypeArguments;
            return true;
        }

        var interfaces = symbol.AllInterfaces;
        for (var i = 0; i < interfaces.Length; i++)
        {
            if (MatchesTypeName(interfaces[i], normalized, isGlobal))
            {
                typeArguments = interfaces[i].TypeArguments;
                return true;
            }
        }

        typeArguments = ImmutableArray<ITypeSymbol>.Empty;
        return false;
    }

    /// <summary>
    /// 按符号匹配尝试提取类型自身或其实现的接口/基类匹配指定泛型定义时的闭合类型实参列表
    /// </summary>
    /// <param name="symbol">类型符号</param>
    /// <param name="genericTypeSymbol">目标泛型类型或接口定义符号</param>
    /// <param name="typeArguments">闭合的类型实参列表</param>
    /// <returns>是否匹配成功</returns>
    public static bool TryGetGenericTypeArguments(
        this ITypeSymbol symbol,
        INamedTypeSymbol genericTypeSymbol,
        out ImmutableArray<ITypeSymbol> typeArguments
    )
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));
        if (genericTypeSymbol is null)
            throw new ArgumentNullException(nameof(genericTypeSymbol));

        var matchedBase = GetBaseType(symbol, genericTypeSymbol);
        if (matchedBase is not null)
        {
            typeArguments = matchedBase.TypeArguments;
            return true;
        }

        if (
            symbol is INamedTypeSymbol namedSelf
            && MatchesNamedTypeSymbol(namedSelf, genericTypeSymbol)
        )
        {
            typeArguments = namedSelf.TypeArguments;
            return true;
        }

        var matchedInterface = GetInterface(symbol, genericTypeSymbol);
        if (matchedInterface is not null)
        {
            typeArguments = matchedInterface.TypeArguments;
            return true;
        }

        typeArguments = ImmutableArray<ITypeSymbol>.Empty;
        return false;
    }

    /// <summary>
    /// 获取接口
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="interfaceFullName">接口全名</param>
    /// <returns>接口</returns>
    public static INamedTypeSymbol? GetInterface(this ITypeSymbol symbol, string interfaceFullName)
    {
        var normalized = NormalizeTypeNameForComparison(interfaceFullName, out var isGlobal);
        var interfaces = symbol.AllInterfaces;
        for (var i = 0; i < interfaces.Length; i++)
        {
            if (MatchesTypeName(interfaces[i], normalized, isGlobal))
                return interfaces[i];
        }
        return null;
    }

    /// <summary>
    /// 按符号匹配获取接口 (推荐热路径使用, 避免字符串分配)
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="interfaceSymbol">目标接口符号 (可为开放泛型定义或封闭泛型)</param>
    /// <returns>匹配的接口符号</returns>
    public static INamedTypeSymbol? GetInterface(
        this ITypeSymbol symbol,
        INamedTypeSymbol interfaceSymbol
    )
    {
        if (interfaceSymbol is null)
            throw new ArgumentNullException(nameof(interfaceSymbol));

        var matchOriginalDefinition =
            interfaceSymbol.IsUnboundGenericType
            || SymbolEqualityComparer.Default.Equals(
                interfaceSymbol,
                interfaceSymbol.OriginalDefinition
            );
        var targetDefinition = interfaceSymbol.OriginalDefinition;
        var interfaces = symbol.AllInterfaces;
        for (var i = 0; i < interfaces.Length; i++)
        {
            var iface = interfaces[i];
            if (SymbolEqualityComparer.Default.Equals(iface, interfaceSymbol))
                return iface;
            if (
                matchOriginalDefinition
                && SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, targetDefinition)
            )
                return iface;
        }
        return null;
    }

    /// <summary>
    /// 实现接口
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="interfaceFullName">接口全名</param>
    /// <returns>是否实现</returns>
    public static bool HasInterface(this ITypeSymbol symbol, string interfaceFullName)
    {
        return GetInterface(symbol, interfaceFullName) is not null;
    }

    /// <summary>
    /// 按符号匹配判断是否实现接口
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="interfaceSymbol">目标接口符号</param>
    /// <returns>是否实现</returns>
    public static bool HasInterface(this ITypeSymbol symbol, INamedTypeSymbol interfaceSymbol)
    {
        return GetInterface(symbol, interfaceSymbol) is not null;
    }

    /// <summary>
    /// 是否为 Task 或 ValueTask 及其泛型版本
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <returns>是否为任务类型</returns>
    public static bool IsTaskLike(this ITypeSymbol symbol)
    {
        var currentType = symbol;
        while (currentType is not null)
        {
            if (
                IsSystemThreadingTasksType(
                    currentType,
                    "Task",
                    "Task`1",
                    "ValueTask",
                    "ValueTask`1"
                )
            )
                return true;
            currentType = currentType.BaseType;
        }
        return false;
    }

    /// <summary>
    /// 获取任务返回值类型
    /// </summary>
    /// <param name="symbol">符号</param>
    /// <param name="includeValueTask">是否同时支持 ValueTask&lt;T&gt;</param>
    /// <returns>如果类型是 Task&lt;T&gt; (或 ValueTask&lt;T&gt;) 则返回任务返回值类型, 否则返回 null</returns>
    public static ITypeSymbol? GetTaskResult(this ITypeSymbol symbol, bool includeValueTask = true)
    {
        var currentType = symbol;
        while (currentType is not null)
        {
            if (currentType is INamedTypeSymbol named && named.TypeArguments.Length == 1)
            {
                if (IsSystemThreadingTasksType(named, "Task`1"))
                    return named.TypeArguments[0];
                if (includeValueTask && IsSystemThreadingTasksType(named, "ValueTask`1"))
                    return named.TypeArguments[0];
            }
            currentType = currentType.BaseType;
        }
        return null;
    }

    /// <summary>
    /// 获取点替换为下划线的唯一全名 (包含嵌套类型, 泛型参数, 数组, 指针与特殊类型, 并净化非法文件名/标识符字符)
    /// <para>仅当类型带有显式可空引用注解 (NullableAnnotation.Annotated) 时追加 _Nullable 后缀, 非可空与未注解类型保持原有命名</para>
    /// </summary>
    /// <param name="typeSymbol">符号类型</param>
    /// <returns>净化后的下划线全名</returns>
    public static string GetUnderlineFullName(this ITypeSymbol typeSymbol)
    {
        if (typeSymbol is null)
            throw new ArgumentNullException(nameof(typeSymbol));

        var name = GetUnderlineFullNameCore(typeSymbol);
        // dynamic 本身即包含可空语义, 不追加后缀以避免不必要的命名变化
        return
            typeSymbol.NullableAnnotation == NullableAnnotation.Annotated
            && typeSymbol is not IDynamicTypeSymbol
            ? name + NullableUnderlineSuffix
            : name;
    }

    private const string NullableUnderlineSuffix = "_Nullable";

    private static string GetUnderlineFullNameCore(ITypeSymbol typeSymbol)
    {
        if (typeSymbol is IArrayTypeSymbol arrayType)
        {
            var rankSuffix = arrayType.Rank > 1 ? $"_Array{arrayType.Rank}D" : "_Array";
            return arrayType.ElementType.GetUnderlineFullName() + rankSuffix;
        }

        if (typeSymbol is IPointerTypeSymbol pointerType)
            return pointerType.PointedAtType.GetUnderlineFullName() + "_Ptr";

        if (typeSymbol is IDynamicTypeSymbol)
            return "dynamic";

        if (typeSymbol is ITypeParameterSymbol typeParam)
            return SanitizeNameSegment(typeParam.Name);

        if (typeSymbol is IFunctionPointerTypeSymbol fnPtr)
        {
            var sig = fnPtr.Signature;
            var fnParts = new List<string>(sig.Parameters.Length + 2) { "FnPtr" };
            for (var i = 0; i < sig.Parameters.Length; i++)
                fnParts.Add(sig.Parameters[i].Type.GetUnderlineFullName());
            fnParts.Add(sig.ReturnType.GetUnderlineFullName());
            return string.Join("_", fnParts);
        }

        var parts = new List<string>();
        if (
            typeSymbol.ContainingNamespace is not null
            && typeSymbol.ContainingNamespace.IsGlobalNamespace is false
        )
        {
            parts.Add(
                SanitizeNameSegment(
                    typeSymbol.ContainingNamespace.ToDisplayString().ReplaceDotToUnderline()
                )
            );
        }

        var containingTypes = new Stack<INamedTypeSymbol>();
        var currentContaining = typeSymbol.ContainingType;
        while (currentContaining is not null)
        {
            containingTypes.Push(currentContaining);
            currentContaining = currentContaining.ContainingType;
        }

        while (containingTypes.Count > 0)
            parts.Add(FormatSingleTypeUnderlineName(containingTypes.Pop()));

        parts.Add(FormatSingleTypeUnderlineName(typeSymbol));
        return string.Join("_", parts);
    }

    /// <summary>
    /// 获取可用于 SourceProductionContext.AddSource 的安全 HintName, 仅截断可读前缀
    /// <para>按区分大小写的原始类型身份追加确定性摘要, 降低净化或忽略大小写造成的冲突风险, 但不能排除哈希碰撞</para>
    /// <para>类型身份仅对显式可空引用注解 (NullableAnnotation.Annotated) 编码, NullableAnnotation.None 与 NotAnnotated 归一化为不编码,
    /// 因此仅在可空引用注解上不同的类型 (如 IEnumerable&lt;string&gt; 与 IEnumerable&lt;string?&gt;) 会得到不同的确定性摘要与 HintName,
    /// 同一逻辑类型不因符号来源或 nullable 上下文不同产生不同摘要; 值类型不编码可空注解, 既有非空类型摘要保持稳定</para>
    /// </summary>
    /// <param name="typeSymbol">类型符号</param>
    /// <param name="suffix">文件名后缀, 默认为 .g.cs</param>
    /// <param name="maxLength">最大总长度 (不含路径), 默认为 120, 最小为后缀长度加 16</param>
    /// <returns>安全的 HintName</returns>
    public static string GetSafeHintName(
        this ITypeSymbol typeSymbol,
        string suffix = ".g.cs",
        int maxLength = 120
    )
    {
        if (typeSymbol is null)
            throw new ArgumentNullException(nameof(typeSymbol));

        var identity = new StringBuilder();
        AppendTypeIdentity(identity, typeSymbol);
        return GeneratorHelper.CreateSafeHintName(
            typeSymbol.GetUnderlineFullName(),
            identity.ToString(),
            suffix,
            maxLength
        );
    }

    private static void AppendTypeIdentity(StringBuilder identity, ITypeSymbol type)
    {
        switch (type)
        {
            case INamedTypeSymbol named:
                if (named.ContainingType is not null)
                    AppendTypeIdentity(identity, named.ContainingType);
                else
                    AppendNamespace(identity, named.ContainingNamespace);

                // 元数据名称包含泛型元数, 长度前缀保留原始名称的分段边界
                AppendSegment(identity, 'T', named.MetadataName);
                if (named.IsUnboundGenericType)
                    identity.Append("<>");
                else if (named.TypeArguments.Length > 0)
                {
                    identity.Append('<');
                    foreach (var argument in named.TypeArguments)
                    {
                        AppendTypeIdentity(identity, argument);
                        identity.Append(';');
                    }
                    identity.Append('>');
                }
                break;
            case IArrayTypeSymbol array:
                identity.Append(array.IsSZArray ? 'Z' : 'A').Append(array.Rank).Append(':');
                AppendTypeIdentity(identity, array.ElementType);
                break;
            case IPointerTypeSymbol pointer:
                identity.Append('*');
                AppendTypeIdentity(identity, pointer.PointedAtType);
                break;
            case IFunctionPointerTypeSymbol function:
                var signature = function.Signature;
                identity.Append('F').Append((int)signature.CallingConvention).Append('(');
                foreach (var convention in signature.UnmanagedCallingConventionTypes)
                {
                    AppendTypeIdentity(identity, convention);
                    identity.Append(';');
                }
                foreach (var parameter in signature.Parameters)
                {
                    identity.Append((int)parameter.RefKind).Append(':');
                    AppendTypeIdentity(identity, parameter.Type);
                    identity.Append(';');
                }
                identity.Append(')').Append((int)signature.RefKind).Append(':');
                AppendTypeIdentity(identity, signature.ReturnType);
                break;
            case ITypeParameterSymbol parameter:
                identity
                    .Append('P')
                    .Append((int)parameter.TypeParameterKind)
                    .Append(':')
                    .Append(parameter.Ordinal);
                // 声明文档标识包含类型元数及方法签名, 避免沿所属类型递归回到当前参数
                if (parameter.ContainingSymbol?.OriginalDefinition is ISymbol owner)
                {
                    AppendSegment(
                        identity,
                        'O',
                        owner.GetDocumentationCommentId()
                            ?? owner.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                    );
                }
                AppendSegment(identity, 'V', parameter.Name);
                break;
            default:
                AppendSegment(identity, 'S', type.TypeKind.ToString());
                break;
        }

        AppendNullableAnnotation(identity, type);

        static void AppendNamespace(StringBuilder builder, INamespaceSymbol? ns)
        {
            if (ns is null || ns.IsGlobalNamespace)
                return;
            AppendNamespace(builder, ns.ContainingNamespace);
            AppendSegment(builder, 'N', ns.MetadataName);
        }

        static void AppendSegment(StringBuilder builder, char kind, string name) =>
            builder.Append(kind).Append(name.Length).Append(':').Append(name);
    }

    private static void AppendNullableAnnotation(StringBuilder identity, ITypeSymbol type)
    {
        // 仅编码显式可空注解; None 与 NotAnnotated 归一化为不编码, 避免同一逻辑类型因符号来源或 nullable 上下文产生不同摘要
        if (type.NullableAnnotation != NullableAnnotation.Annotated)
            return;

        // 可空引用注解仅对引用类型与类型参数有意义; 值类型不参与身份, 保持既有摘要固定值
        if (type.IsReferenceType is false && type is not ITypeParameterSymbol)
            return;

        identity.Append('@').Append((int)NullableAnnotation.Annotated);
    }

    /// <summary>
    /// 是否匹配指定类型名称
    /// </summary>
    /// <param name="typeSymbol">符号类型</param>
    /// <param name="typeFullName">类型全名</param>
    /// <returns>是否匹配</returns>
    public static bool IsName(this ITypeSymbol typeSymbol, string typeFullName)
    {
        if (typeSymbol.Name == typeFullName)
            return true;

        var normalized = NormalizeTypeNameForComparison(typeFullName, out var isGlobal);
        return MatchesTypeName(typeSymbol, normalized, isGlobal);
    }

    /// <summary>
    /// 获取名称
    /// </summary>
    /// <param name="typeSymbol">符号类型</param>
    /// <returns>名称</returns>
    public static string GetName(this ITypeSymbol typeSymbol)
    {
        return typeSymbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
    }

    /// <summary>
    /// 获取全名称
    /// </summary>
    /// <param name="typeSymbol">符号类型</param>
    /// <param name="global">是否带 global:: 前缀</param>
    /// <param name="includeNullability">是否保留可空引用类型注解</param>
    /// <returns>名称</returns>
    public static string GetFullName(
        this ITypeSymbol typeSymbol,
        bool global = false,
        bool includeNullability = false
    )
    {
        if (global)
        {
            return typeSymbol.ToDisplayString(
                includeNullability
                    ? FullyQualifiedNullableFormat
                    : SymbolDisplayFormat.FullyQualifiedFormat
            );
        }

        return typeSymbol.ToDisplayString(
            includeNullability
                ? ErrorMessageNullableFormat
                : SymbolDisplayFormat.CSharpErrorMessageFormat
        );
    }

    /// <summary>
    /// 获取全局全名称
    /// </summary>
    /// <param name="typeSymbol">符号类型</param>
    /// <param name="includeNullability">是否保留可空引用类型注解</param>
    /// <returns>名称</returns>
    public static string GetGlobalFullName(
        this ITypeSymbol typeSymbol,
        bool includeNullability = true
    )
    {
        return typeSymbol.ToDisplayString(
            includeNullability
                ? FullyQualifiedNullableFormat
                : SymbolDisplayFormat.FullyQualifiedFormat
        );
    }

    /// <summary>
    /// 查找继承链中匹配指定名称的闭合基类 (含自身, 未找到时返回 null)
    /// </summary>
    /// <param name="typeSymbol">符号类型</param>
    /// <param name="baseTypeFullName">基类全名 (支持泛型定义或闭合泛型名)</param>
    /// <returns>匹配的基类符号, 或 null</returns>
    public static INamedTypeSymbol? GetBaseType(
        this ITypeSymbol typeSymbol,
        string baseTypeFullName
    )
    {
        if (typeSymbol is null)
            throw new ArgumentNullException(nameof(typeSymbol));
        if (baseTypeFullName is null)
            throw new ArgumentNullException(nameof(baseTypeFullName));

        var normalized = NormalizeTypeNameForComparison(baseTypeFullName, out var isGlobal);
        return GetBaseTypeCore(typeSymbol, normalized, isGlobal);
    }

    private static INamedTypeSymbol? GetBaseTypeCore(
        ITypeSymbol typeSymbol,
        string normalized,
        bool isGlobal
    )
    {
        var currentType = typeSymbol;
        while (currentType is not null)
        {
            if (
                currentType is INamedTypeSymbol named
                && MatchesTypeName(named, normalized, isGlobal)
            )
                return named;
            currentType = currentType.BaseType;
        }
        return null;
    }

    /// <summary>
    /// 按符号匹配查找继承链中的闭合基类 (含自身, 支持开放泛型定义, 未找到时返回 null)
    /// </summary>
    /// <param name="typeSymbol">符号类型</param>
    /// <param name="baseTypeSymbol">基类符号</param>
    /// <returns>匹配的基类符号, 或 null</returns>
    public static INamedTypeSymbol? GetBaseType(
        this ITypeSymbol typeSymbol,
        INamedTypeSymbol baseTypeSymbol
    )
    {
        if (typeSymbol is null)
            throw new ArgumentNullException(nameof(typeSymbol));
        if (baseTypeSymbol is null)
            throw new ArgumentNullException(nameof(baseTypeSymbol));

        var currentType = typeSymbol;
        while (currentType is not null)
        {
            if (
                currentType is INamedTypeSymbol named
                && MatchesNamedTypeSymbol(named, baseTypeSymbol)
            )
                return named;
            currentType = currentType.BaseType;
        }
        return null;
    }

    private static bool MatchesNamedTypeSymbol(INamedTypeSymbol candidate, INamedTypeSymbol target)
    {
        if (SymbolEqualityComparer.Default.Equals(candidate, target))
            return true;

        var matchOriginalDefinition =
            target.IsUnboundGenericType
            || SymbolEqualityComparer.Default.Equals(target, target.OriginalDefinition);
        return matchOriginalDefinition
            && SymbolEqualityComparer.Default.Equals(
                candidate.OriginalDefinition,
                target.OriginalDefinition
            );
    }

    /// <summary>
    /// 继承自基类类型
    /// </summary>
    /// <param name="typeSymbol">符号类型</param>
    /// <param name="baseTypeFullName">基类全名</param>
    /// <returns>是否继承自</returns>
    public static bool InheritedFrom(this ITypeSymbol typeSymbol, string baseTypeFullName)
    {
        return GetBaseType(typeSymbol, baseTypeFullName) is not null;
    }

    /// <summary>
    /// 按符号匹配判断是否继承自指定基类
    /// </summary>
    /// <param name="typeSymbol">符号类型</param>
    /// <param name="baseTypeSymbol">基类符号</param>
    /// <returns>是否继承自</returns>
    public static bool InheritedFrom(this ITypeSymbol typeSymbol, INamedTypeSymbol baseTypeSymbol)
    {
        return GetBaseType(typeSymbol, baseTypeSymbol) is not null;
    }

    internal static string NormalizeTypeNameForComparison(string typeFullName, out bool isGlobal)
    {
        isGlobal = typeFullName.IsGlobalName();
        return typeFullName.Replace('+', '.');
    }

    internal static bool MatchesTypeName(
        ITypeSymbol typeSymbol,
        string normalizedTypeFullName,
        bool isGlobal
    )
    {
        // 热路径: 不含泛型尖括号时直接按 MetadataName + 外层类型 + 命名空间逆向无分配比对
        var hasGenericBrackets = normalizedTypeFullName.IndexOf('<') >= 0;
        if (hasGenericBrackets is false && typeSymbol is INamedTypeSymbol namedSymbol)
        {
            var expectedWithoutGlobal = isGlobal
                ? normalizedTypeFullName.Substring(GeneratorHelper.GlobalPrefix.Length)
                : normalizedTypeFullName;

            if (MatchesMetadataPath(namedSymbol, expectedWithoutGlobal))
                return true;

            if (
                namedSymbol.OriginalDefinition is INamedTypeSymbol origNamed
                && ReferenceEquals(origNamed, namedSymbol) is false
                && MatchesMetadataPath(origNamed, expectedWithoutGlobal)
            )
                return true;
        }

        if (typeSymbol.GetFullName(isGlobal, includeNullability: false) == normalizedTypeFullName)
            return true;

        var original = typeSymbol.OriginalDefinition;
        if (
            original is not null
            && ReferenceEquals(original, typeSymbol) is false
            && original.GetFullName(isGlobal, includeNullability: false) == normalizedTypeFullName
        )
            return true;

        return false;
    }

    private static bool MatchesMetadataPath(INamedTypeSymbol named, string expected)
    {
        var end = expected.Length;

        // 1. 自内向外严格按 MetadataName 比对类型链 (泛型类型必须带 `N 元数据后缀, 避免与同名非泛型类型碰撞)
        INamedTypeSymbol? currentType = named;
        while (currentType is not null)
        {
            if (TryMatchTrailingSegment(expected, ref end, currentType.MetadataName) is false)
                return false;

            currentType = currentType.ContainingType;
            if (currentType is not null)
            {
                if (end <= 0 || expected[end - 1] != '.')
                    return false;
                end--;
            }
        }

        // 2. 自内向外比对命名空间链
        var currentNs = named.ContainingNamespace;
        while (currentNs is not null && currentNs.IsGlobalNamespace is false)
        {
            if (end <= 0 || expected[end - 1] != '.')
                return false;
            end--;

            if (TryMatchTrailingSegment(expected, ref end, currentNs.Name) is false)
                return false;

            currentNs = currentNs.ContainingNamespace;
        }

        return end == 0;
    }

    private static bool TryMatchTrailingSegment(string full, ref int end, string segment)
    {
        var start = end - segment.Length;
        if (start < 0)
            return false;

        if (string.CompareOrdinal(full, start, segment, 0, segment.Length) != 0)
            return false;

        end = start;
        return true;
    }

    private static string FormatSingleTypeUnderlineName(ITypeSymbol typeSymbol)
    {
        var cleanName = SanitizeNameSegment(typeSymbol.Name);
        if (typeSymbol is INamedTypeSymbol named && named.TypeArguments.Length > 0)
        {
            var args = string.Join(
                "_",
                named.TypeArguments.Select(static a => a.GetUnderlineFullName())
            );
            return $"{cleanName}_Of_{args}";
        }
        return cleanName;
    }

    private static string SanitizeNameSegment(string segment)
    {
        if (string.IsNullOrEmpty(segment))
            return "_";

        StringBuilder? sb = null;
        for (var i = 0; i < segment.Length; i++)
        {
            var ch = segment[i];
            var isValid = char.IsLetterOrDigit(ch) || ch == '_';
            if (isValid is false)
            {
                if (sb is null)
                {
                    sb = new StringBuilder(segment.Length);
                    sb.Append(segment, 0, i);
                }
                sb.Append('_');
            }
            else if (sb is not null)
            {
                sb.Append(ch);
            }
        }

        return sb is null ? segment : sb.ToString();
    }

    internal static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return "_";

        StringBuilder? sb = null;
        for (var i = 0; i < name!.Length; i++)
        {
            var ch = name[i];
            var isInvalid =
                ch == '<'
                || ch == '>'
                || ch == ':'
                || ch == '"'
                || ch == '/'
                || ch == '\\'
                || ch == '|'
                || ch == '?'
                || ch == '*'
                || char.IsControl(ch);
            if (isInvalid)
            {
                if (sb is null)
                {
                    sb = new StringBuilder(name.Length);
                    sb.Append(name, 0, i);
                }
                sb.Append('_');
            }
            else if (sb is not null)
            {
                sb.Append(ch);
            }
        }

        return sb is null ? name : sb.ToString();
    }

    private static bool IsSystemThreadingTasksType(
        ITypeSymbol symbol,
        params string[] metadataNames
    )
    {
        var original = symbol.OriginalDefinition as INamedTypeSymbol;
        if (original is null)
            return false;

        var matchedName = false;
        foreach (var metadataName in metadataNames)
        {
            if (original.MetadataName == metadataName)
            {
                matchedName = true;
                break;
            }
        }
        if (matchedName is false)
            return false;

        if (original.ContainingType is not null)
            return false;

        var ns1 = original.ContainingNamespace;
        if (ns1 is null || ns1.IsGlobalNamespace || ns1.Name != "Tasks")
            return false;
        var ns2 = ns1.ContainingNamespace;
        if (ns2 is null || ns2.IsGlobalNamespace || ns2.Name != "Threading")
            return false;
        var ns3 = ns2.ContainingNamespace;
        if (ns3 is null || ns3.IsGlobalNamespace || ns3.Name != "System")
            return false;

        return ns3.ContainingNamespace is null || ns3.ContainingNamespace.IsGlobalNamespace;
    }
}
