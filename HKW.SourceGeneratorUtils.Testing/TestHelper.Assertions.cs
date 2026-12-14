#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace HKW.SourceGeneratorUtils;

internal static partial class TestHelper
{
    /// <summary>
    /// 验证生成的方法是否与构建信息一致
    /// <para>反射可校验项: 名称、泛型参数名称/数量与泛型约束 (类型参数特性、约束类型、IsUnmanaged 特性)、static、async (AsyncStateMachineAttribute 或 AsyncIteratorStateMachineAttribute)、abstract/virtual/override 与 sealed (IsFinal 双向对应)、返回类型、可访问性、参数名称/类型/修饰</para>
    /// <para>隐式接口实现方法在元数据中为 virtual final, 按普通非虚成员校验 (允许 None 且不视为 sealed 或 virtual); 重写方法允许 abstract override 形态 (与属性一致)</para>
    /// <para>泛型约束比较说明: class/class?/struct/unmanaged/new()/类型约束/notnull 均参与比较; notnull 与无约束在运行时元数据中没有区别, 仅校验不存在其他运行时约束</para>
    /// <para>反射无法观察的项: new、unsafe 修饰、readonly 结构体方法修饰 (编译器会给不修改 this 的结构体成员也标记 IsReadOnlyAttribute), 以及重写方法的泛型约束 (约束继承自基方法, C# 不允许重写方法重复声明, 因此 Override 不比较约束); 这些由生成文本与编译测试覆盖</para>
    /// </summary>
    /// <param name="generateInfo">方法构建信息</param>
    /// <param name="methodInfo">反射方法信息</param>
    /// <exception cref="GenerateInfoException">方法信息不匹配时抛出</exception>
    public static void GenerateInfoCheck(MethodGenerateInfo generateInfo, MethodInfo methodInfo) =>
        CheckMember(generateInfo, methodInfo, checkTypes: true);

    private static void CheckMember(
        MethodGenerateInfo generateInfo,
        MethodInfo methodInfo,
        bool checkTypes
    )
    {
        var expectedName = StripGenericArguments(generateInfo.Name).GetIdentifierValue();
        if (expectedName != methodInfo.Name)
            throw new GenerateInfoException("Method name does not match.");
        CheckGenericParameters(generateInfo, methodInfo);
        if (generateInfo.IsStatic != methodInfo.IsStatic)
            throw new GenerateInfoException("Method static modifier does not match.");
        if (checkTypes && TypeNameEquals(generateInfo.TypeName, methodInfo.ReturnType) is false)
            throw new GenerateInfoException("Method return type does not match.");
        if (AccessibilityEquals(generateInfo.Accessibility, methodInfo) is false)
            throw new GenerateInfoException("Method accessibility does not match.");
        if (
            MethodGenerateTypeEquals(generateInfo.GenerateType, generateInfo.IsSealed, methodInfo)
            is false
        )
            throw new GenerateInfoException("Method generation type does not match.");
        var isAsync =
            HasCustomAttribute(
                methodInfo,
                "System.Runtime.CompilerServices.AsyncStateMachineAttribute"
            )
            || HasCustomAttribute(
                methodInfo,
                "System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute"
            );
        if (isAsync != generateInfo.IsAsync)
            throw new GenerateInfoException("Method async modifier does not match.");

        var expectedParameters = generateInfo.Params ?? new List<ParameterGenerateInfo>();
        var actualParameters = methodInfo.GetParameters();

        if (expectedParameters.Count != actualParameters.Length)
            throw new GenerateInfoException("Method parameter count does not match.");

        foreach (
            var (expected, actual) in expectedParameters.Zip(actualParameters, (e, a) => (e, a))
        )
        {
            if (expected.Name.GetIdentifierValue() != actual.Name)
                throw new GenerateInfoException(
                    $"Method parameter name does not match: {expected.Name}."
                );
            if (checkTypes && TypeNameEquals(expected.TypeName, actual.ParameterType) is false)
                throw new GenerateInfoException(
                    $"Method parameter type does not match: {expected.Name}."
                );
            if (ParameterGenerateTypeEquals(expected.GenerateType, actual) is false)
                throw new GenerateInfoException(
                    $"Method parameter generation type does not match: {expected.Name}."
                );
        }
    }

    /// <summary>
    /// 验证生成的属性是否与构建信息一致
    /// <para>反射可校验项: 名称、类型、static、required (RequiredMemberAttribute 双向)、生成类型对应的 abstract/virtual/override 访问器元数据与 sealed (访问器 IsFinal 双向)、get/set/init 访问器存在性/可访问性/种类</para>
    /// <para>隐式接口实现访问器在元数据中为 virtual final, 按普通非虚访问器校验 (允许 None 且不视为 sealed 或 virtual)</para>
    /// <para>反射无法观察的项: new、unsafe 修饰、只读结构体属性修饰、初始化器 Default 的值与表达式、Partial 的 partial 元数据 (Partial 跳过 virtual/abstract 校验); 这些由生成文本与编译测试覆盖</para>
    /// </summary>
    /// <param name="generateInfo">属性构建信息</param>
    /// <param name="propertyInfo">反射属性信息</param>
    /// <exception cref="GenerateInfoException">属性信息不匹配时抛出</exception>
    public static void GenerateInfoCheck(
        PropertyGenerateInfo generateInfo,
        PropertyInfo propertyInfo
    ) => CheckMember(generateInfo, propertyInfo, checkTypes: true);

    private static void CheckMember(
        PropertyGenerateInfo generateInfo,
        PropertyInfo propertyInfo,
        bool checkTypes
    )
    {
        var getMethod = propertyInfo.GetGetMethod(nonPublic: true);
        var setMethod = propertyInfo.GetSetMethod(nonPublic: true);

        if (generateInfo.Name.GetIdentifierValue() != propertyInfo.Name)
            throw new GenerateInfoException("Property name does not match.");
        var isRequired = HasCustomAttribute(
            propertyInfo,
            "System.Runtime.CompilerServices.RequiredMemberAttribute"
        );
        if (isRequired != generateInfo.IsRequired)
            throw new GenerateInfoException("Property required modifier does not match.");
        if (checkTypes && TypeNameEquals(generateInfo.TypeName, propertyInfo.PropertyType) is false)
            throw new GenerateInfoException("Property type does not match.");

        var expectGetter =
            generateInfo.GetMethod is not null
            || string.IsNullOrWhiteSpace(generateInfo.ExpressionBody) is false;

        if (expectGetter && getMethod is null)
            throw new GenerateInfoException("Property does not contain a get accessor.");
        if (expectGetter is false && getMethod is not null)
            throw new GenerateInfoException("Property should not contain a get accessor.");

        var accessorForStaticCheck = getMethod ?? setMethod;
        if (accessorForStaticCheck is null)
            throw new GenerateInfoException("Property does not contain any accessor.");
        if (generateInfo.IsStatic != accessorForStaticCheck.IsStatic)
            throw new GenerateInfoException("Property static modifier does not match.");

        if (expectGetter && getMethod is not null)
        {
            var getterAccessibility = generateInfo.GetMethod is null
                ? generateInfo.Accessibility
                : GetEffectiveAccessibility(
                    generateInfo.Accessibility,
                    generateInfo.GetMethod.Accessibility
                );
            if (AccessibilityEquals(getterAccessibility, getMethod) is false)
                throw new GenerateInfoException(
                    "Property get accessor accessibility does not match."
                );
        }

        var effectiveSetterInfo = (PropertyMethodGenerateInfo?)generateInfo.InitMethod
            ?? generateInfo.SetMethod;
        var expectSetter =
            effectiveSetterInfo is not null
            && string.IsNullOrWhiteSpace(generateInfo.ExpressionBody);

        if (expectSetter is false && setMethod is not null)
            throw new GenerateInfoException("Property should not contain a set accessor.");
        if (expectSetter && setMethod is null)
            throw new GenerateInfoException("Property does not contain a set accessor.");
        if (expectSetter && setMethod is not null && effectiveSetterInfo is not null)
        {
            if (
                AccessibilityEquals(
                    GetEffectiveAccessibility(
                        generateInfo.Accessibility,
                        effectiveSetterInfo.Accessibility
                    ),
                    setMethod
                )
                is false
            )
                throw new GenerateInfoException(
                    "Property set accessor accessibility does not match."
                );

            var isInitOnly = IsInitOnlySetter(setMethod);
            var expectInitOnly =
                effectiveSetterInfo.GenerateType == PropertyMethodGenerateType.Init;
            if (isInitOnly != expectInitOnly)
                throw new GenerateInfoException("Property set/init accessor kind does not match.");
        }

        CheckPropertyGenerationType(generateInfo, getMethod, setMethod);
    }

    /// <summary>
    /// 验证生成的字段是否与构建信息一致
    /// <para>反射可校验项: 名称、const (IsLiteral 与 IsConst 严格双向对应, 防止 const 冒充 static 或 static 冒充 const)、static、readonly (IsInitOnly)、volatile (IsVolatile modreq)、required (RequiredMemberAttribute 双向)、类型、可访问性</para>
    /// <para>反射无法观察的项: new、unsafe 修饰与初始化器 (含 const 值) 的 Default 表达式/值; 这些由生成文本与 FieldCompilation 编译执行测试覆盖</para>
    /// </summary>
    /// <param name="generateInfo">字段构建信息</param>
    /// <param name="fieldInfo">反射字段信息</param>
    /// <exception cref="GenerateInfoException">字段信息不匹配时抛出</exception>
    public static void GenerateInfoCheck(FieldGenerateInfo generateInfo, FieldInfo fieldInfo) =>
        CheckMember(generateInfo, fieldInfo, checkTypes: true);

    private static void CheckMember(
        FieldGenerateInfo generateInfo,
        FieldInfo fieldInfo,
        bool checkTypes
    )
    {
        if (generateInfo.Name.GetIdentifierValue() != fieldInfo.Name)
            throw new GenerateInfoException("Field name does not match.");
        if (generateInfo.IsConst != fieldInfo.IsLiteral)
            throw new GenerateInfoException("Field const modifier does not match.");
        if (generateInfo.IsConst is false)
        {
            if (generateInfo.IsStatic != fieldInfo.IsStatic)
                throw new GenerateInfoException("Field static modifier does not match.");
        }
        if (generateInfo.IsReadOnly != fieldInfo.IsInitOnly)
            throw new GenerateInfoException("Field readonly modifier does not match.");
        var isVolatile = HasRequiredModifier(
            fieldInfo,
            "System.Runtime.CompilerServices.IsVolatile"
        );
        if (isVolatile != generateInfo.IsVolatile)
            throw new GenerateInfoException("Field volatile modifier does not match.");
        var isRequired = HasCustomAttribute(
            fieldInfo,
            "System.Runtime.CompilerServices.RequiredMemberAttribute"
        );
        if (isRequired != generateInfo.IsRequired)
            throw new GenerateInfoException("Field required modifier does not match.");
        if (checkTypes && TypeNameEquals(generateInfo.TypeName, fieldInfo.FieldType) is false)
            throw new GenerateInfoException("Field type does not match.");
        if (AccessibilityEquals(generateInfo.Accessibility, fieldInfo) is false)
            throw new GenerateInfoException("Field accessibility does not match.");
    }

    private static bool IsInitOnlySetter(MethodInfo setMethod)
    {
        var requiredModifiers = setMethod.ReturnParameter.GetRequiredCustomModifiers();
        foreach (var modifier in requiredModifiers)
        {
            if (modifier.FullName == "System.Runtime.CompilerServices.IsExternalInit")
                return true;
        }
        return false;
    }

    private static Accessibility GetEffectiveAccessibility(
        Accessibility memberAccessibility,
        Accessibility accessorAccessibility
    )
    {
        return accessorAccessibility == Accessibility.NotApplicable
            ? memberAccessibility
            : accessorAccessibility;
    }

    private static bool AccessibilityEquals(Accessibility accessibility, MethodInfo methodInfo)
    {
        return accessibility switch
        {
            Accessibility.Public => methodInfo.IsPublic,
            Accessibility.Private => methodInfo.IsPrivate,
            Accessibility.Internal => methodInfo.IsAssembly,
            Accessibility.Protected => methodInfo.IsFamily,
            Accessibility.ProtectedAndInternal => methodInfo.IsFamilyAndAssembly,
            Accessibility.ProtectedOrInternal => methodInfo.IsFamilyOrAssembly,
            _ => methodInfo.DeclaringType is { IsInterface: true }
                ? methodInfo.IsPublic
                : methodInfo.IsPrivate,
        };
    }

    private static bool AccessibilityEquals(Accessibility accessibility, FieldInfo fieldInfo)
    {
        return accessibility switch
        {
            Accessibility.Public => fieldInfo.IsPublic,
            Accessibility.Private => fieldInfo.IsPrivate,
            Accessibility.Internal => fieldInfo.IsAssembly,
            Accessibility.Protected => fieldInfo.IsFamily,
            Accessibility.ProtectedAndInternal => fieldInfo.IsFamilyAndAssembly,
            Accessibility.ProtectedOrInternal => fieldInfo.IsFamilyOrAssembly,
            _ => fieldInfo.IsPrivate,
        };
    }

    private static bool MethodGenerateTypeEquals(
        MethodGenerateType generateType,
        bool isSealed,
        MethodInfo methodInfo
    )
    {
        var isImplicitInterfaceImplementation = IsImplicitInterfaceImplementation(methodInfo);
        // sealed 双向校验: 期望 sealed 必须 IsFinal; 期望非 sealed 必须未标记 final
        // (隐式接口实现与结构体 override 由编译器隐式标记 final, 允许期望非 sealed, 但不得期望 sealed)
        var effectivelyFinal = methodInfo.IsFinal && isImplicitInterfaceImplementation is false;
        if (isSealed != effectivelyFinal)
        {
            if (isSealed || IsImplicitlySealedValueTypeOverride(methodInfo) is false)
                return false;
        }

        return generateType switch
        {
            MethodGenerateType.Abstract => methodInfo.IsAbstract,
            MethodGenerateType.Virtual => methodInfo.IsVirtual
                && methodInfo.IsAbstract is false
                && isImplicitInterfaceImplementation is false
                && methodInfo.GetBaseDefinition().DeclaringType == methodInfo.DeclaringType,
            MethodGenerateType.Override => methodInfo.IsVirtual
                && isImplicitInterfaceImplementation is false
                && methodInfo.GetBaseDefinition().DeclaringType != methodInfo.DeclaringType,
            MethodGenerateType.Partial => true,
            MethodGenerateType.None => methodInfo.IsAbstract is false
                && (methodInfo.IsVirtual is false || isImplicitInterfaceImplementation),
            _ => false,
        };
    }

    private static bool IsImplicitInterfaceImplementation(MethodInfo methodInfo)
    {
        // 隐式接口实现成员反射为 IsVirtual=true, IsFinal=true, 且基准定义就是声明类型自身;
        // 通过接口映射确认, 避免把 sealed 类中的 virtual 方法误判为普通成员
        if (methodInfo.IsVirtual is false || methodInfo.IsFinal is false || methodInfo.IsAbstract)
            return false;
        var declaringType = methodInfo.DeclaringType;
        if (declaringType is null || declaringType.IsInterface)
            return false;
        if (methodInfo.GetBaseDefinition().DeclaringType != declaringType)
            return false;

        foreach (var interfaceType in declaringType.GetInterfaces())
        {
            InterfaceMapping map;
            try
            {
                map = declaringType.GetInterfaceMap(interfaceType);
            }
            catch (ArgumentException)
            {
                continue;
            }
            catch (NotSupportedException)
            {
                continue;
            }
            foreach (var targetMethod in map.TargetMethods)
            {
                if (
                    targetMethod is not null
                    && targetMethod.MetadataToken == methodInfo.MetadataToken
                    && targetMethod.Module == methodInfo.Module
                )
                    return true;
            }
        }
        return false;
    }

    private static bool IsImplicitlySealedValueTypeOverride(MethodInfo accessor)
    {
        return accessor.DeclaringType is { IsValueType: true }
            && accessor.IsVirtual
            && accessor.GetBaseDefinition().DeclaringType != accessor.DeclaringType;
    }

    private static bool HasCustomAttribute(MemberInfo member, string attributeFullName)
    {
        foreach (var attribute in member.GetCustomAttributesData())
        {
            if (
                string.Equals(
                    attribute.AttributeType.FullName,
                    attributeFullName,
                    StringComparison.Ordinal
                )
            )
                return true;
        }
        return false;
    }

    private static bool HasRequiredModifier(FieldInfo fieldInfo, string modifierFullName)
    {
        foreach (var modifier in fieldInfo.GetRequiredCustomModifiers())
        {
            if (string.Equals(modifier.FullName, modifierFullName, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static List<string> ParseGenericParameterNames(string name)
    {
        var result = new List<string>();
        var open = name.IndexOf('<');
        if (open < 0)
            return result;
        var close = name.LastIndexOf('>');
        if (close <= open)
            return result;
        foreach (var token in SplitTopLevelByComma(name.Substring(open + 1, close - open - 1)))
        {
            var trimmed = token.Trim();
            if (trimmed.Length > 0)
                result.Add(trimmed);
        }
        return result;
    }

    private static IEnumerable<string> SplitTopLevelByComma(string text)
    {
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '<' || ch == '[' || ch == '(')
                depth++;
            else if (ch == '>' || ch == ']' || ch == ')')
                depth--;
            else if (ch == ',' && depth == 0)
            {
                yield return text.Substring(start, i - start);
                start = i + 1;
            }
        }
        yield return text.Substring(start);
    }

    private static void CheckGenericParameters(
        MethodGenerateInfo generateInfo,
        MethodInfo methodInfo
    )
    {
        var genericNames = ParseGenericParameterNames(generateInfo.Name);
        var hasConstraints =
            generateInfo.Constraints is not null && generateInfo.Constraints.Count > 0;
        if (genericNames.Count == 0)
        {
            if (hasConstraints)
                throw new GenerateInfoException(
                    "Method generic constraints were specified, but the method name is not generic."
                );
            if (methodInfo.IsGenericMethod)
                throw new GenerateInfoException("Method generic arity does not match.");
            return;
        }

        if (methodInfo.IsGenericMethod is false)
            throw new GenerateInfoException("Method generic arity does not match.");

        var actualParameters = methodInfo.GetGenericArguments();
        if (actualParameters.Length != genericNames.Count)
            throw new GenerateInfoException("Method generic arity does not match.");

        // 已构造的泛型方法无法反射获取形参约束, 只校验元数
        if (methodInfo.IsGenericMethodDefinition is false)
            return;

        for (var i = 0; i < genericNames.Count; i++)
        {
            if (genericNames[i].GetIdentifierValue() != actualParameters[i].Name)
                throw new GenerateInfoException(
                    $"Method generic parameter name does not match: {genericNames[i]}."
                );
        }

        // 重写方法的泛型约束继承自基方法, C# 不允许重写方法重复声明约束, 不参与比较
        if (generateInfo.GenerateType == MethodGenerateType.Override)
            return;

        CheckGenericConstraints(generateInfo, actualParameters);
    }

    private static void CheckGenericConstraints(
        MethodGenerateInfo generateInfo,
        Type[] actualParameters
    )
    {
        var expectedByParameter = new Dictionary<string, ExpectedConstraints>(
            StringComparer.Ordinal
        );
        foreach (var actual in actualParameters)
            expectedByParameter.Add(actual.Name, new ExpectedConstraints());

        if (generateInfo.Constraints is not null)
        {
            foreach (var constraint in generateInfo.Constraints)
            {
                var genericName = constraint.GenericName.GetIdentifierValue();
                if (expectedByParameter.TryGetValue(genericName, out var expected) is false)
                    throw new GenerateInfoException(
                        $"Method generic constraint references unknown type parameter '{constraint.GenericName}'."
                    );
                if (string.IsNullOrWhiteSpace(constraint.Constraint))
                    throw new GenerateInfoException(
                        $"Method generic constraint for '{constraint.GenericName}' is empty."
                    );

                foreach (var token in SplitTopLevelByComma(constraint.Constraint))
                {
                    var trimmed = token.Trim();
                    if (trimmed.Length == 0)
                        continue;
                    switch (trimmed)
                    {
                        case "class":
                        case "class?":
                            expected.HasClass = true;
                            break;
                        case "struct":
                            expected.HasStruct = true;
                            break;
                        case "unmanaged":
                            expected.HasUnmanaged = true;
                            break;
                        case "new()":
                            expected.HasNew = true;
                            break;
                        case "notnull":
                            // notnull 在运行时元数据中没有独立约束, 只要求不存在其他运行时约束
                            break;
                        default:
                            expected.TypeConstraints.Add(trimmed.TrimEnd('?'));
                            break;
                    }
                }
            }
        }

        foreach (var actual in actualParameters)
        {
            var expected = expectedByParameter[actual.Name];
            var flags = actual.GenericParameterAttributes;
            var actualIsValueType =
                (flags & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0;
            var actualUnmanaged = HasCustomAttribute(
                actual,
                "System.Runtime.CompilerServices.IsUnmanagedAttribute"
            );
            var actualStruct = actualIsValueType && actualUnmanaged is false;
            var actualClass = (flags & GenericParameterAttributes.ReferenceTypeConstraint) != 0;
            var actualNew = (flags & GenericParameterAttributes.DefaultConstructorConstraint) != 0;

            if (
                actualUnmanaged != expected.HasUnmanaged
                || actualStruct != expected.HasStruct
                || actualClass != expected.HasClass
            )
                throw new GenerateInfoException(
                    $"Method generic constraints for type parameter '{actual.Name}' do not match."
                );

            // struct/unmanaged 会隐式附带 DefaultConstructorConstraint, 仅在非值类型约束时比较 new()
            if (actualIsValueType is false && actualNew != expected.HasNew)
                throw new GenerateInfoException(
                    $"Method generic constraints for type parameter '{actual.Name}' do not match."
                );

            var actualTypeConstraints = new List<Type>();
            foreach (var constraintType in actual.GetGenericParameterConstraints())
            {
                if (
                    constraintType.FullName == "System.ValueType"
                    && constraintType.IsGenericType is false
                )
                    continue;
                actualTypeConstraints.Add(constraintType);
            }

            if (actualTypeConstraints.Count != expected.TypeConstraints.Count)
                throw new GenerateInfoException(
                    $"Method generic constraints for type parameter '{actual.Name}' do not match."
                );

            var used = new bool[actualTypeConstraints.Count];
            foreach (var expectedTypeName in expected.TypeConstraints)
            {
                var matched = false;
                for (var i = 0; i < actualTypeConstraints.Count; i++)
                {
                    if (used[i])
                        continue;
                    if (TypeNameEquals(expectedTypeName, actualTypeConstraints[i]))
                    {
                        used[i] = true;
                        matched = true;
                        break;
                    }
                }
                if (matched is false)
                    throw new GenerateInfoException(
                        $"Method generic constraints for type parameter '{actual.Name}' do not match."
                    );
            }
        }
    }

    private static void CheckPropertyGenerationType(
        PropertyGenerateInfo generateInfo,
        MethodInfo? getMethod,
        MethodInfo? setMethod
    )
    {
        var accessors = new List<MethodInfo>(2);
        if (getMethod is not null)
            accessors.Add(getMethod);
        if (setMethod is not null)
            accessors.Add(setMethod);

        foreach (var accessor in accessors)
        {
            var isImplicitInterfaceImplementation = IsImplicitInterfaceImplementation(accessor);
            var effectivelyFinal = accessor.IsFinal && isImplicitInterfaceImplementation is false;
            if (effectivelyFinal != generateInfo.IsSealed)
            {
                if (
                    generateInfo.IsSealed is false
                    && (
                        IsImplicitlySealedValueTypeOverride(accessor)
                        || isImplicitInterfaceImplementation
                    )
                )
                    continue;
                throw new GenerateInfoException("Property sealed modifier does not match.");
            }
        }

        switch (generateInfo.GenerateType)
        {
            case PropertyGenerateType.Partial:
                // partial 无独立运行时元数据, 也不限制成对访问器的 virtual/abstract 形态
                return;
            case PropertyGenerateType.Abstract:
                foreach (var accessor in accessors)
                {
                    if (accessor.IsAbstract is false)
                        throw new GenerateInfoException("Property generation type does not match.");
                }
                return;
            case PropertyGenerateType.Virtual:
                foreach (var accessor in accessors)
                {
                    if (
                        accessor.IsVirtual is false
                        || accessor.IsAbstract
                        || IsImplicitInterfaceImplementation(accessor)
                        || accessor.GetBaseDefinition().DeclaringType != accessor.DeclaringType
                    )
                        throw new GenerateInfoException("Property generation type does not match.");
                }
                return;
            case PropertyGenerateType.Override:
                foreach (var accessor in accessors)
                {
                    if (
                        accessor.IsVirtual is false
                        || IsImplicitInterfaceImplementation(accessor)
                        || accessor.GetBaseDefinition().DeclaringType == accessor.DeclaringType
                    )
                        throw new GenerateInfoException("Property generation type does not match.");
                }
                return;
            case PropertyGenerateType.None:
                foreach (var accessor in accessors)
                {
                    if (
                        accessor.IsAbstract
                        || (
                            accessor.IsVirtual
                            && IsImplicitInterfaceImplementation(accessor) is false
                        )
                    )
                        throw new GenerateInfoException("Property generation type does not match.");
                }
                return;
            default:
                throw new GenerateInfoException("Property generation type does not match.");
        }
    }

    private sealed class ExpectedConstraints
    {
        public bool HasClass { get; set; }

        public bool HasStruct { get; set; }

        public bool HasUnmanaged { get; set; }

        public bool HasNew { get; set; }

        public List<string> TypeConstraints { get; } = new List<string>();
    }

    private static bool ParameterGenerateTypeEquals(
        ParameterGenerateType generateType,
        ParameterInfo parameterInfo
    )
    {
        return generateType switch
        {
            ParameterGenerateType.Ref => parameterInfo.ParameterType.IsByRef
                && parameterInfo.IsIn is false
                && parameterInfo.IsOut is false,
            ParameterGenerateType.Out => parameterInfo.IsOut,
            ParameterGenerateType.In => parameterInfo.IsIn && parameterInfo.IsOut is false,
            ParameterGenerateType.Params => parameterInfo.ParameterType.IsByRef is false
                && parameterInfo.GetCustomAttribute<ParamArrayAttribute>() is not null,
            _ => parameterInfo.ParameterType.IsByRef is false,
        };
    }

    internal static void CheckDeclaredTypes(
        CSharpCompilation compilation,
        IMemberGenerateInfo expected
    )
    {
        var tree = compilation.SyntaxTrees.Single();
        var model = compilation.GetSemanticModel(tree);
        var host = tree.GetCompilationUnitRoot().Members.OfType<ClassDeclarationSyntax>().Single();
        var member = host.Members.Single();
        switch (member)
        {
            case FieldDeclarationSyntax field:
                var variable = field.Declaration.Variables.Single();
                CheckType(
                    expected.TypeName,
                    field.Declaration.Type,
                    (model.GetDeclaredSymbol(variable) as IFieldSymbol)?.Type
                );
                break;
            case PropertyDeclarationSyntax property:
                CheckType(
                    expected.TypeName,
                    property.Type,
                    model.GetDeclaredSymbol(property)?.Type
                );
                break;
            case MethodDeclarationSyntax method when expected is MethodGenerateInfo info:
                var symbol = model.GetDeclaredSymbol(method);
                CheckType(info.TypeName, method.ReturnType, symbol?.ReturnType);
                if ((info.Params?.Count ?? 0) != method.ParameterList.Parameters.Count)
                    throw new GenerateInfoException("Method parameter count does not match.");
                for (var i = 0; i < method.ParameterList.Parameters.Count; i++)
                    CheckType(
                        info.Params![i].TypeName,
                        method.ParameterList.Parameters[i].Type!,
                        symbol?.Parameters[i].Type
                    );
                break;
            default:
                throw new GenerateInfoException("Unexpected member declaration.");
        }

        void CheckType(string text, TypeSyntax position, ITypeSymbol? actual)
        {
            // 在声明位置独立绑定期望类型, 保留别名和泛型参数的作用域
            var syntax = SyntaxFactory.ParseTypeName(text);
            var bound = model
                .GetSpeculativeTypeInfo(
                    position.SpanStart,
                    syntax,
                    SpeculativeBindingOption.BindAsTypeOrNamespace
                )
                .Type;
            if (
                bound is null
                || bound.TypeKind == TypeKind.Error
                || (syntax.ContainsDiagnostics && bound.SpecialType != SpecialType.System_Void)
            )
                throw new GenerateInfoException($"Cannot bind expected type '{text}'.");
            // C# 恒等转换允许元组元素名称不同, 不接受数值提升或可空值转换
            if (
                actual is null
                || (
                    SymbolEqualityComparer.Default.Equals(bound, actual) is false
                    && compilation.ClassifyConversion(bound, actual).IsIdentity is false
                )
            )
                throw new GenerateInfoException(
                    $"Expected type '{text}' does not match declared type '{actual}'."
                );
        }
    }

    internal static bool TypeNameEquals(string typeName, Type type)
    {
        if (type.IsByRef)
            type = type.GetElementType()!;

        var expectedTypeName = NormalizeTypeName(typeName);
        if (type.IsGenericParameter)
        {
            var strippedParam = expectedTypeName.EndsWith("?", StringComparison.Ordinal)
                ? expectedTypeName.Substring(0, expectedTypeName.Length - 1).Trim()
                : expectedTypeName;
            return strippedParam.GetIdentifierValue() == type.Name;
        }

        if (TypeNameMatchesDirect(expectedTypeName, type))
            return true;

        // 对包含嵌套可空引用类型注解的类型名 (如 List<string?>, Dictionary<string, int?[]?>) 按结构剥离引用类型 '?'
        var withoutRefNullability = StripReferenceNullability(expectedTypeName, type);
        if (
            withoutRefNullability != expectedTypeName
            && TypeNameMatchesDirect(withoutRefNullability, type)
        )
            return true;

        return MatchesStructuredType(SyntaxFactory.ParseTypeName(expectedTypeName), type);
    }

    private static bool MatchesStructuredType(TypeSyntax syntax, Type type)
    {
        if (syntax.ContainsDiagnostics)
            return false;
        if (syntax is NullableTypeSyntax nullable)
        {
            if (Nullable.GetUnderlyingType(type) is Type valueType)
                return TypeNameEquals(nullable.ElementType.ToString(), valueType);
            return type.IsValueType is false
                && TypeNameEquals(nullable.ElementType.ToString(), type);
        }
        if (syntax is ArrayTypeSyntax array)
        {
            foreach (var rank in array.RankSpecifiers)
            {
                if (type.IsArray is false || type.GetArrayRank() != rank.Rank)
                    return false;
                type = type.GetElementType()!;
            }
            return TypeNameEquals(array.ElementType.ToString(), type);
        }
        if (type.IsGenericType is false)
            return false;
        var arguments = type.GetGenericArguments();
        if (syntax is TupleTypeSyntax tuple)
        {
            var index = 0;
            while (
                type.IsGenericType
                && type.Assembly == typeof(ValueTuple<>).Assembly
                && type.Namespace == "System"
                && type.Name.StartsWith("ValueTuple`", StringComparison.Ordinal)
            )
            {
                arguments = type.GetGenericArguments();
                for (var i = 0; i < Math.Min(7, arguments.Length); i++)
                {
                    if (
                        index >= tuple.Elements.Count
                        || TypeNameEquals(tuple.Elements[index++].Type.ToString(), arguments[i])
                            is false
                    )
                        return false;
                }
                if (arguments.Length < 8)
                    return index == tuple.Elements.Count;
                type = arguments[7];
            }
            return false;
        }
        var simple = syntax is QualifiedNameSyntax qualified ? qualified.Right : syntax;
        if (simple is not GenericNameSyntax generic || generic.Arity != arguments.Length)
            return false;
        if (type.Name != generic.Identifier.ValueText + "`" + generic.Arity)
            return false;
        if (syntax is QualifiedNameSyntax name && name.Left.ToString() != type.Namespace)
            return false;
        for (var i = 0; i < arguments.Length; i++)
        {
            if (
                TypeNameEquals(generic.TypeArgumentList.Arguments[i].ToString(), arguments[i])
                is false
            )
                return false;
        }
        return true;
    }

    private static bool TypeNameMatchesDirect(string expectedTypeName, Type type)
    {
        if (type == typeof(object) && expectedTypeName == "dynamic")
            return true;
        if (type == typeof(IntPtr) && expectedTypeName == "nint")
            return true;
        if (type == typeof(UIntPtr) && expectedTypeName == "nuint")
            return true;

        return expectedTypeName == type.Name
            || (expectedTypeName.IndexOf('@') >= 0 && expectedTypeName == type.GetFullName())
            || expectedTypeName == type.FullName?.Replace('+', '.')
            || expectedTypeName == GetCSharpTypeName(type, fullyQualified: false)
            || expectedTypeName == GetCSharpTypeName(type, fullyQualified: true)
            || expectedTypeName == GetCSharpTypeName(type, fullyQualified: true, useAliases: false);
    }

    private static string NormalizeTypeName(string typeName)
    {
        return typeName.Replace("global::", string.Empty).Trim();
    }

    private static string StripReferenceNullability(string expected, Type actual)
    {
        if (actual.IsByRef)
            actual = actual.GetElementType()!;

        var working = expected.Trim();

        // 锯齿数组维度与末尾引用类型 '?' (例如 string?[]?[,]? 需剥离各维度后的 '?' 再剥离元素类型 '?')
        if (actual.IsArray)
        {
            var elementType = actual;
            var arrayRankCount = 0;
            while (elementType.IsArray)
            {
                arrayRankCount++;
                elementType = elementType.GetElementType()!;
            }

            var rankSuffixes = new Stack<string>();
            var remaining = working;
            for (var r = 0; r < arrayRankCount; r++)
            {
                if (remaining.EndsWith("?", StringComparison.Ordinal))
                    remaining = remaining.Substring(0, remaining.Length - 1).Trim();

                var lastOpenBracket = remaining.LastIndexOf('[');
                if (lastOpenBracket > 0 && remaining.EndsWith("]", StringComparison.Ordinal))
                {
                    rankSuffixes.Push(remaining.Substring(lastOpenBracket));
                    remaining = remaining.Substring(0, lastOpenBracket).Trim();
                }
                else
                {
                    return working;
                }
            }

            var strippedElem = StripReferenceNullability(remaining, elementType);
            var arrSb = new StringBuilder(strippedElem);
            while (rankSuffixes.Count > 0)
                arrSb.Append(rankSuffixes.Pop());
            return arrSb.ToString();
        }

        // Nullable<T> 值类型保留末尾 '?'
        if (Nullable.GetUnderlyingType(actual) is not null)
            return working;

        // 引用类型或泛型类型参数末尾 '?' 剥离
        if (
            (actual.IsValueType is false || actual.IsGenericParameter)
            && working.EndsWith("?", StringComparison.Ordinal)
        )
        {
            working = working.Substring(0, working.Length - 1).Trim();
        }

        if (actual.IsGenericType is false)
            return working;

        var openAngle = working.IndexOf('<');
        var closeAngle = working.LastIndexOf('>');
        if (openAngle <= 0 || closeAngle != working.Length - 1)
            return working;

        var prefix = working.Substring(0, openAngle);
        var argsContent = working.Substring(openAngle + 1, closeAngle - openAngle - 1);
        var argTexts = SplitTopLevelGenericArguments(argsContent);
        var actualArgs = actual.GetGenericArguments();

        if (argTexts.Count == 0 || argTexts.Count > actualArgs.Length)
            return working;

        var offset = actualArgs.Length - argTexts.Count;
        var sb = new StringBuilder(working.Length);
        sb.Append(prefix);
        sb.Append('<');
        for (var i = 0; i < argTexts.Count; i++)
        {
            if (i > 0)
                sb.Append(", ");
            sb.Append(StripReferenceNullability(argTexts[i], actualArgs[offset + i]));
        }
        sb.Append('>');
        return sb.ToString();
    }

    private static List<string> SplitTopLevelGenericArguments(string argsContent)
    {
        var result = new List<string>();
        var depth = 0;
        var start = 0;

        for (var i = 0; i < argsContent.Length; i++)
        {
            var ch = argsContent[i];
            if (ch == '<' || ch == '[')
            {
                depth++;
            }
            else if (ch == '>' || ch == ']')
            {
                depth--;
            }
            else if (ch == ',' && depth == 0)
            {
                result.Add(argsContent.Substring(start, i - start).Trim());
                start = i + 1;
            }
        }

        if (start < argsContent.Length)
            result.Add(argsContent.Substring(start).Trim());

        return result;
    }

    private static string GetCSharpTypeName(Type type, bool fullyQualified, bool useAliases = true)
    {
        if (type.IsGenericParameter)
            return type.Name;

        if (useAliases && NameByType.TryGetValue(type, out var alias))
            return alias;

        if (type.IsByRef)
            return GetCSharpTypeName(type.GetElementType()!, fullyQualified, useAliases);

        if (type.IsPointer)
            return GetCSharpTypeName(type.GetElementType()!, fullyQualified, useAliases) + "*";

        if (type.IsArray)
        {
            var suffixes = new List<string>();
            var element = type;
            while (element.IsArray)
            {
                var rank = element.GetArrayRank();
                var commas = rank > 1 ? new string(',', rank - 1) : string.Empty;
                suffixes.Add($"[{commas}]");
                element = element.GetElementType()!;
            }

            var arraySb = new StringBuilder(GetCSharpTypeName(element, fullyQualified, useAliases));
            for (var i = 0; i < suffixes.Count; i++)
                arraySb.Append(suffixes[i]);
            return arraySb.ToString();
        }

        if (Nullable.GetUnderlyingType(type) is { } underlyingType)
            return $"{GetCSharpTypeName(underlyingType, fullyQualified, useAliases)}?";

        if (type.IsGenericType is false)
            return fullyQualified ? type.FullName?.Replace('+', '.') ?? type.Name : type.Name;

        var chain = new Stack<Type>();
        var current = type;
        while (current is not null)
        {
            chain.Push(current);
            current = current.DeclaringType;
        }

        var allArgs = type.GetGenericArguments();
        var argOffset = 0;
        var sb = new StringBuilder();

        if (fullyQualified && string.IsNullOrEmpty(type.Namespace) is false)
        {
            sb.Append(type.Namespace);
            sb.Append('.');
        }

        var firstSegment = true;
        while (chain.Count > 0)
        {
            var segment = chain.Pop();
            if (firstSegment is false)
                sb.Append('.');
            firstSegment = false;

            var segName = segment.Name;
            var tickIndex = segName.IndexOf('`');
            var ownArity = 0;
            if (tickIndex >= 0)
            {
                int.TryParse(segName.Substring(tickIndex + 1), out ownArity);
                segName = segName.Substring(0, tickIndex);
            }

            sb.Append(segName);
            if (ownArity > 0 && argOffset + ownArity <= allArgs.Length)
            {
                sb.Append('<');
                for (var i = 0; i < ownArity; i++)
                {
                    if (i > 0)
                        sb.Append(", ");
                    sb.Append(
                        GetCSharpTypeName(allArgs[argOffset + i], fullyQualified, useAliases)
                    );
                }
                sb.Append('>');
                argOffset += ownArity;
            }
        }

        return sb.ToString();
    }
}
