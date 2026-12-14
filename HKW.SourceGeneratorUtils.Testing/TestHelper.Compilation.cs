#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
#if NETCOREAPP3_0_OR_GREATER || NET5_0_OR_GREATER
using System.Runtime.Loader;
#endif

namespace HKW.SourceGeneratorUtils;

internal static partial class TestHelper
{
    private static readonly Lazy<ImmutableArray<MetadataReference>> DefaultReferencesCache =
        new Lazy<ImmutableArray<MetadataReference>>(BuildDefaultReferences);

    private const string DefaultHostTypeName = "Program";
    private static readonly MemberHost DefaultClassHost = new MemberHost("internal class Program");

    /// <summary>
    /// 方法编译并执行验证 (在 .NET Core 3.0+ / .NET 5+ 自动使用可回收 AssemblyLoadContext 避免内存泄漏)
    /// <para>宿主限制: 生成的成员放在固定的非 partial、非 abstract 普通类宿主 (internal class Program) 中, 不支持 GenerateType 为 Abstract/Override/Partial 的方法或 IsReadOnly (readonly 实例方法仅对结构体成员合法); 这些成员请使用 MethodCompilationInHost 搭配自定义 MemberHost, 或 CompileAndLoadCollectible 搭配自定义宿主源码</para>
    /// <para>异步方法: 返回 Task/Task&lt;T&gt;/ValueTask/ValueTask&lt;T&gt; 的方法会被等待完成并返回结果; 当 T 本身是任务类型 (如 Task&lt;string&gt;) 时直接返回任务对象以便调用方自行等待; 非泛型 Task/ValueTask 等待后返回 default(T)</para>
    /// <para>异常: 同步方法体抛出的异常会拆包 TargetInvocationException, 通过 ExceptionDispatchInfo 保留原始异常类型、消息与堆栈; 异步方法的异常由等待操作原样抛出</para>
    /// <para>泛型方法: 不支持开放泛型方法定义, 将抛出带说明的 GenerateInfoException; 请使用 CompileAndLoadCollectible 与反射 MakeGenericMethod 调用泛型方法</para>
    /// <para>注意: 临时加载的程序集在方法返回时即触发卸载, 返回值类型 T 应为宿主已加载的共享类型</para>
    /// </summary>
    /// <typeparam name="T">返回值类型</typeparam>
    /// <param name="generateInfo">方法构建信息</param>
    /// <param name="inputs">参数</param>
    /// <returns>返回值</returns>
    /// <exception cref="GenerateInfoException">方法未找到、为开放泛型方法、默认宿主不支持该生成类型或反射校验失败时抛出</exception>
    public static T MethodCompilation<T>(MethodGenerateInfo generateInfo, params object?[] inputs)
    {
        return MethodCompilation<T>(generateInfo, context: null, inputs);
    }

    /// <summary>
    /// 方法编译并执行验证
    /// <para>宿主限制、异步等待、异常拆包与泛型方法限制同 MethodCompilation&lt;T&gt;(MethodGenerateInfo, params object?[]): 固定非 partial 非 abstract 普通类宿主, 不支持 Abstract/Override/Partial/readonly 方法</para>
    /// <para>异步方法会被等待 (T 为任务类型时直接返回任务对象); 同步方法体异常拆包 TargetInvocationException; 开放泛型方法抛 GenerateInfoException</para>
    /// <para>注意: 临时加载的程序集在方法返回时即触发卸载, 返回值类型 T 应为宿主已加载的共享类型</para>
    /// </summary>
    /// <typeparam name="T">返回值类型</typeparam>
    /// <param name="generateInfo">方法构建信息</param>
    /// <param name="context">可选源生成器上下文</param>
    /// <param name="inputs">参数</param>
    /// <returns>返回值</returns>
    /// <exception cref="GenerateInfoException">方法未找到、为开放泛型方法、默认宿主不支持该生成类型或反射校验失败时抛出</exception>
    public static T MethodCompilation<T>(
        MethodGenerateInfo generateInfo,
        GeneratorContext? context,
        params object?[] inputs
    )
    {
        if (generateInfo is null)
            throw new ArgumentNullException(nameof(generateInfo));
        ValidateDefaultMethodHost(generateInfo);
        var fullInfo = DefaultClassHost.Wrap(generateInfo.ToString(context));
        var options = generateInfo.IsUnsafe
            ? new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true)
            : null;
        using var scope = CompileMember(nameof(MethodCompilation), fullInfo, options, generateInfo);
        return ExecuteMethodCompilation<T>(
            generateInfo,
            scope.Assembly,
            DefaultHostTypeName,
            checkTypes: false,
            inputs
        );
    }

    /// <summary>
    /// 编译并读取属性, 不执行赋值
    /// <para>宿主限制: 属性放在固定的非 partial、非 abstract 普通类宿主 (internal class Program) 中, 不支持 GenerateType 为 Abstract/Override/Partial 的属性或 IsReadOnly (readonly 仅对结构体成员合法); 这类属性请使用 PropertyCompilationInHost 搭配自定义 MemberHost, 或 CompileAndLoadCollectible 搭配自定义宿主源码</para>
    /// </summary>
    /// <exception cref="GenerateInfoException">属性未找到、默认宿主不支持该生成类型或反射校验失败时抛出</exception>
    public static T PropertyCompilation<T>(PropertyGenerateInfo generateInfo) =>
        CompileProperty<T>(generateInfo, null, false, null);

    /// <summary>
    /// 编译并写入属性后读取, 显式 null 也会写入
    /// <para>宿主限制同 PropertyCompilation&lt;T&gt;(PropertyGenerateInfo): 固定非 partial 非 abstract 普通类宿主, 不支持 Abstract/Override/Partial/readonly 属性</para>
    /// </summary>
    public static T PropertyCompilation<T>(PropertyGenerateInfo generateInfo, object? input) =>
        CompileProperty<T>(generateInfo, null, true, input);

    /// <summary>
    /// 使用指定上下文编译并读取属性
    /// <para>宿主限制同 PropertyCompilation&lt;T&gt;(PropertyGenerateInfo): 固定非 partial 非 abstract 普通类宿主, 不支持 Abstract/Override/Partial/readonly 属性</para>
    /// </summary>
    public static T PropertyCompilation<T>(
        GeneratorContext? readContext,
        PropertyGenerateInfo generateInfo
    ) => CompileProperty<T>(generateInfo, readContext, false, null);

    /// <summary>
    /// 使用指定上下文编译并写入属性后读取
    /// <para>宿主限制同 PropertyCompilation&lt;T&gt;(PropertyGenerateInfo): 固定非 partial 非 abstract 普通类宿主, 不支持 Abstract/Override/Partial/readonly 属性</para>
    /// </summary>
    public static T PropertyCompilation<T>(
        PropertyGenerateInfo generateInfo,
        GeneratorContext? context,
        object? input
    ) => CompileProperty<T>(generateInfo, context, true, input);

    private static T CompileProperty<T>(
        PropertyGenerateInfo generateInfo,
        GeneratorContext? context,
        bool assign,
        object? input
    )
    {
        if (generateInfo is null)
            throw new ArgumentNullException(nameof(generateInfo));
        ValidateDefaultPropertyHost(generateInfo);
        var fullInfo = DefaultClassHost.Wrap(generateInfo.ToString(context));
        var options = generateInfo.IsUnsafe
            ? new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true)
            : null;
        using var scope = CompileMember(
            nameof(PropertyCompilation),
            fullInfo,
            options,
            generateInfo
        );
        var assembly = scope.Assembly;
        var typeInfo = FindHostType(assembly, DefaultHostTypeName);
        var property = typeInfo.GetProperty(
            generateInfo.Name.GetIdentifierValue(),
            AllDeclaredMemberFlags
        )
            ?? throw new GenerateInfoException(
                $"Property '{generateInfo.Name}' was not found on compiled type."
            );
        CheckMember(generateInfo, property, checkTypes: false);
        var obj = generateInfo.IsStatic ? null : CreateHostInstance(assembly, typeInfo);
        if (assign)
            property.SetValue(obj, input);
        return (T)property.GetValue(obj)!;
    }

    /// <summary>
    /// 编译并读取字段, 不执行赋值
    /// <para>宿主限制: 字段放在固定的非 partial、非 abstract 普通类宿主 (internal class Program) 中; 支持 const/static/readonly/volatile/required/unsafe 字段; new 字段若无基类同名成员会产生 CS0109 警告, 建议用 FieldCompilationInHost 提供基类宿主</para>
    /// </summary>
    /// <exception cref="GenerateInfoException">字段未找到或反射校验失败时抛出</exception>
    public static T FieldCompilation<T>(FieldGenerateInfo generateInfo) =>
        CompileField<T>(generateInfo, null, false, null);

    /// <summary>
    /// 编译并写入字段后读取, 显式 null 也会写入
    /// <para>宿主限制同 FieldCompilation&lt;T&gt;(FieldGenerateInfo): 固定非 partial 非 abstract 普通类宿主</para>
    /// </summary>
    public static T FieldCompilation<T>(FieldGenerateInfo generateInfo, object? input) =>
        CompileField<T>(generateInfo, null, true, input);

    /// <summary>
    /// 使用指定上下文编译并读取字段
    /// <para>宿主限制同 FieldCompilation&lt;T&gt;(FieldGenerateInfo): 固定非 partial 非 abstract 普通类宿主</para>
    /// </summary>
    public static T FieldCompilation<T>(
        GeneratorContext? readContext,
        FieldGenerateInfo generateInfo
    ) => CompileField<T>(generateInfo, readContext, false, null);

    /// <summary>
    /// 使用指定上下文编译并写入字段后读取
    /// <para>宿主限制同 FieldCompilation&lt;T&gt;(FieldGenerateInfo): 固定非 partial 非 abstract 普通类宿主</para>
    /// </summary>
    public static T FieldCompilation<T>(
        FieldGenerateInfo generateInfo,
        GeneratorContext? context,
        object? input
    ) => CompileField<T>(generateInfo, context, true, input);

    private static T CompileField<T>(
        FieldGenerateInfo generateInfo,
        GeneratorContext? context,
        bool assign,
        object? input
    )
    {
        if (generateInfo is null)
            throw new ArgumentNullException(nameof(generateInfo));
        var fullInfo = DefaultClassHost.Wrap(generateInfo.ToString(context));
        var options = generateInfo.IsUnsafe
            ? new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true)
            : null;
        using var scope = CompileMember(nameof(FieldCompilation), fullInfo, options, generateInfo);
        var assembly = scope.Assembly;
        var typeInfo = FindHostType(assembly, DefaultHostTypeName);
        var field = typeInfo.GetField(
            generateInfo.Name.GetIdentifierValue(),
            AllDeclaredMemberFlags
        )
            ?? throw new GenerateInfoException(
                $"Field '{generateInfo.Name}' was not found on compiled type."
            );
        CheckMember(generateInfo, field, checkTypes: false);
        var obj = generateInfo.IsStatic ? null : CreateHostInstance(assembly, typeInfo);
        if (assign)
            field.SetValue(obj, input);
        return (T)field.GetValue(obj)!;
    }

    /// <summary>
    /// 编译源代码并加载内存程序集
    /// </summary>
    /// <param name="assemblyName">程序集名称</param>
    /// <param name="source">源代码</param>
    /// <param name="additionalReferences">附加元数据引用</param>
    /// <param name="parseOptions">可选语法解析选项</param>
    /// <param name="compilationOptions">可选编译选项</param>
    /// <returns>已加载的程序集</returns>
    public static Assembly CompileAndLoad(
        string assemblyName,
        string source,
        IEnumerable<MetadataReference>? additionalReferences = null,
        CSharpParseOptions? parseOptions = null,
        CSharpCompilationOptions? compilationOptions = null
    )
    {
        var bytes = CompileToBytes(
            assemblyName,
            source,
            additionalReferences,
            parseOptions,
            compilationOptions
        );
        return Assembly.Load(bytes);
    }

    /// <summary>
    /// 编译源代码并加载到可释放作用域 (在 .NET Core 3.0+ / .NET 5+ 使用可卸载 AssemblyLoadContext)
    /// </summary>
    /// <param name="assemblyName">程序集名称</param>
    /// <param name="source">源代码</param>
    /// <param name="additionalReferences">附加元数据引用</param>
    /// <param name="parseOptions">可选语法解析选项</param>
    /// <param name="compilationOptions">可选编译选项</param>
    /// <returns>包含已加载程序集的可释放作用域</returns>
    public static LoadedAssemblyScope CompileAndLoadCollectible(
        string assemblyName,
        string source,
        IEnumerable<MetadataReference>? additionalReferences = null,
        CSharpParseOptions? parseOptions = null,
        CSharpCompilationOptions? compilationOptions = null
    )
    {
        var bytes = CompileToBytes(
            assemblyName,
            source,
            additionalReferences,
            parseOptions,
            compilationOptions
        );
        return LoadCollectible(assemblyName, bytes);
    }

    /// <summary>
    /// 使用方法编译并在自定义宿主中执行验证
    /// <para>宿主包装由 host 的 MemberHost 提供, 支持 partial 类、派生类、结构体等自定义宿主; 成员代码原样放入宿主类型体, Prelude 可声明基类、using 或其他 partial 部分</para>
    /// <para>异步等待、异常拆包与泛型方法限制与 MethodCompilation 一致; 反射校验使用完整类型检查 (不依赖声明位置的语义绑定)</para>
    /// </summary>
    /// <typeparam name="T">返回值类型</typeparam>
    /// <param name="generateInfo">方法构建信息</param>
    /// <param name="host">自定义成员宿主</param>
    /// <param name="inputs">参数</param>
    /// <returns>返回值</returns>
    public static T MethodCompilationInHost<T>(
        MethodGenerateInfo generateInfo,
        MemberHost host,
        params object?[] inputs
    )
    {
        if (generateInfo is null)
            throw new ArgumentNullException(nameof(generateInfo));
        if (host is null)
            throw new ArgumentNullException(nameof(host));
        var source = host.Wrap(generateInfo.ToString(context: null));
        var options = generateInfo.IsUnsafe
            ? new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true)
            : null;
        using var scope = CompileMemberInHost(nameof(MethodCompilationInHost), source, options);
        return ExecuteMethodCompilation<T>(
            generateInfo,
            scope.Assembly,
            host.TypeName,
            checkTypes: true,
            inputs
        );
    }

    /// <summary>
    /// 在自定义宿主中编译并读取属性, 不执行赋值
    /// </summary>
    /// <typeparam name="T">属性类型</typeparam>
    /// <param name="generateInfo">属性构建信息</param>
    /// <param name="host">自定义成员宿主</param>
    /// <returns>属性值</returns>
    public static T PropertyCompilationInHost<T>(PropertyGenerateInfo generateInfo, MemberHost host) =>
        CompilePropertyInHost<T>(generateInfo, host, assign: false, input: null);

    /// <summary>
    /// 在自定义宿主中编译并写入属性后读取, 显式 null 也会写入
    /// </summary>
    /// <typeparam name="T">属性类型</typeparam>
    /// <param name="generateInfo">属性构建信息</param>
    /// <param name="host">自定义成员宿主</param>
    /// <param name="input">写入值</param>
    /// <returns>属性值</returns>
    public static T PropertyCompilationInHost<T>(
        PropertyGenerateInfo generateInfo,
        MemberHost host,
        object? input
    ) => CompilePropertyInHost<T>(generateInfo, host, assign: true, input);

    /// <summary>
    /// 在自定义宿主中编译并读取字段, 不执行赋值
    /// </summary>
    /// <typeparam name="T">字段类型</typeparam>
    /// <param name="generateInfo">字段构建信息</param>
    /// <param name="host">自定义成员宿主</param>
    /// <returns>字段值</returns>
    public static T FieldCompilationInHost<T>(FieldGenerateInfo generateInfo, MemberHost host) =>
        CompileFieldInHost<T>(generateInfo, host, assign: false, input: null);

    /// <summary>
    /// 在自定义宿主中编译并写入字段后读取, 显式 null 也会写入
    /// </summary>
    /// <typeparam name="T">字段类型</typeparam>
    /// <param name="generateInfo">字段构建信息</param>
    /// <param name="host">自定义成员宿主</param>
    /// <param name="input">写入值</param>
    /// <returns>字段值</returns>
    public static T FieldCompilationInHost<T>(
        FieldGenerateInfo generateInfo,
        MemberHost host,
        object? input
    ) => CompileFieldInHost<T>(generateInfo, host, assign: true, input);

    private static T CompilePropertyInHost<T>(
        PropertyGenerateInfo generateInfo,
        MemberHost host,
        bool assign,
        object? input
    )
    {
        if (generateInfo is null)
            throw new ArgumentNullException(nameof(generateInfo));
        if (host is null)
            throw new ArgumentNullException(nameof(host));
        var source = host.Wrap(generateInfo.ToString(context: null));
        var options = generateInfo.IsUnsafe
            ? new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true)
            : null;
        using var scope = CompileMemberInHost(nameof(PropertyCompilationInHost), source, options);
        var assembly = scope.Assembly;
        var typeInfo = FindHostType(assembly, host.TypeName);
        var property = typeInfo.GetProperty(
            generateInfo.Name.GetIdentifierValue(),
            AllDeclaredMemberFlags
        )
            ?? throw new GenerateInfoException(
                $"Property '{generateInfo.Name}' was not found on compiled type '{host.TypeName}'."
            );
        CheckMember(generateInfo, property, checkTypes: true);
        var obj = generateInfo.IsStatic ? null : CreateHostInstance(assembly, typeInfo);
        if (assign)
            property.SetValue(obj, input);
        return (T)property.GetValue(obj)!;
    }

    private static T CompileFieldInHost<T>(
        FieldGenerateInfo generateInfo,
        MemberHost host,
        bool assign,
        object? input
    )
    {
        if (generateInfo is null)
            throw new ArgumentNullException(nameof(generateInfo));
        if (host is null)
            throw new ArgumentNullException(nameof(host));
        var source = host.Wrap(generateInfo.ToString(context: null));
        var options = generateInfo.IsUnsafe
            ? new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true)
            : null;
        using var scope = CompileMemberInHost(nameof(FieldCompilationInHost), source, options);
        var assembly = scope.Assembly;
        var typeInfo = FindHostType(assembly, host.TypeName);
        var field = typeInfo.GetField(
            generateInfo.Name.GetIdentifierValue(),
            AllDeclaredMemberFlags
        )
            ?? throw new GenerateInfoException(
                $"Field '{generateInfo.Name}' was not found on compiled type '{host.TypeName}'."
            );
        CheckMember(generateInfo, field, checkTypes: true);
        var obj = generateInfo.IsStatic ? null : CreateHostInstance(assembly, typeInfo);
        if (assign)
            field.SetValue(obj, input);
        return (T)field.GetValue(obj)!;
    }

    private static LoadedAssemblyScope CompileMember(
        string name,
        string source,
        CSharpCompilationOptions? options,
        IMemberGenerateInfo expected
    )
    {
        var compilation = CreateCompilation(name, source, compilationOptions: options);
        var bytes = CompileToBytes(compilation, expected);
        return LoadCollectible(name, bytes);
    }

    private static LoadedAssemblyScope CompileMemberInHost(
        string name,
        string source,
        CSharpCompilationOptions? options
    )
    {
        var compilation = CreateCompilation(name, source, compilationOptions: options);
        var bytes = CompileToBytes(compilation, expected: null);
        return LoadCollectible(name, bytes);
    }

    private static void ValidateDefaultMethodHost(MethodGenerateInfo generateInfo)
    {
        if (
            generateInfo.GenerateType == MethodGenerateType.Abstract
            || generateInfo.GenerateType == MethodGenerateType.Override
            || generateInfo.GenerateType == MethodGenerateType.Partial
        )
        {
            throw new GenerateInfoException(
                $"MethodCompilation uses a fixed non-partial, non-abstract class host and cannot compile method '{generateInfo.Name}' with GenerateType={generateInfo.GenerateType}. Use MethodCompilationInHost with a custom MemberHost or CompileAndLoadCollectible with custom host source."
            );
        }
        if (generateInfo.IsReadOnly)
        {
            throw new GenerateInfoException(
                $"MethodCompilation uses a class host, but readonly instance methods are only valid in structs ('{generateInfo.Name}'). Use MethodCompilationInHost with a struct MemberHost."
            );
        }
    }

    private static void ValidateDefaultPropertyHost(PropertyGenerateInfo generateInfo)
    {
        if (
            generateInfo.GenerateType == PropertyGenerateType.Abstract
            || generateInfo.GenerateType == PropertyGenerateType.Override
            || generateInfo.GenerateType == PropertyGenerateType.Partial
        )
        {
            throw new GenerateInfoException(
                $"PropertyCompilation uses a fixed non-partial, non-abstract class host and cannot compile property '{generateInfo.Name}' with GenerateType={generateInfo.GenerateType}. Use PropertyCompilationInHost with a custom MemberHost or CompileAndLoadCollectible with custom host source."
            );
        }
        if (generateInfo.IsReadOnly)
        {
            throw new GenerateInfoException(
                $"PropertyCompilation uses a class host, but readonly instance properties are only valid in structs ('{generateInfo.Name}'). Use PropertyCompilationInHost with a struct MemberHost."
            );
        }
    }

    private static T ExecuteMethodCompilation<T>(
        MethodGenerateInfo generateInfo,
        Assembly assembly,
        string hostTypeName,
        bool checkTypes,
        object?[] inputs
    )
    {
        var typeInfo = FindHostType(assembly, hostTypeName);
        var methodName = StripGenericArguments(generateInfo.Name).GetIdentifierValue();
        var method = typeInfo.GetMethod(methodName, AllDeclaredMemberFlags)
            ?? throw new GenerateInfoException(
                $"Method '{methodName}' was not found on compiled type '{hostTypeName}'."
            );
        if (method.IsGenericMethodDefinition || method.ContainsGenericParameters)
        {
            throw new GenerateInfoException(
                $"Method '{generateInfo.Name}' is an open generic method definition. MethodCompilation does not support generic methods; use CompileAndLoadCollectible and invoke the method via MakeGenericMethod with explicit type arguments instead."
            );
        }
        CheckMember(generateInfo, method, checkTypes);
        var obj = method.IsStatic ? null : CreateHostInstance(assembly, typeInfo);
        object? result;
        try
        {
            result = method.Invoke(obj, inputs);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            // 拆包反射异常并保留原始异常类型、消息与堆栈
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
        return AwaitResultIfNeeded<T>(generateInfo, method, result);
    }

    private static T AwaitResultIfNeeded<T>(
        MethodGenerateInfo generateInfo,
        MethodInfo method,
        object? result
    )
    {
        if (result is null)
            return default!;
        if (IsTaskLikeType(method.ReturnType) is false && IsTaskLikeType(result.GetType()) is false)
            return (T)result;

        // 调用方显式期望任务类型 (如 Task<string>) 时直接返回任务对象, 保留原有Task<T>写法
        if (IsTaskLikeType(typeof(T)) && typeof(T).IsAssignableFrom(result.GetType()))
            return (T)result;

        Task task;
        if (result is Task directTask)
        {
            task = directTask;
        }
        else
        {
            var resultType = result.GetType();
            var asTask = resultType.GetMethod(
                "AsTask",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                Type.EmptyTypes,
                null
            );
            if (asTask is null || asTask.Invoke(result, null) is not Task convertedTask)
            {
                throw new GenerateInfoException(
                    $"Method '{generateInfo.Name}' returned async result type '{resultType.FullName}' which could not be awaited. Supported async return types are Task, Task<T>, ValueTask and ValueTask<T>."
                );
            }
            task = convertedTask;
        }

        task.GetAwaiter().GetResult();

        // 声明的异步返回类型不是 Task<T>/ValueTask<T> 时没有可提取的结果
        // (async Task 的运行时任务类型可能是内部 Task<VoidTaskResult>, 不能按运行时 Result 判断)
        if (IsGenericTaskLikeType(method.ReturnType) is false)
            return default!;

        var resultProperty = task.GetType().GetProperty(
            "Result",
            BindingFlags.Public | BindingFlags.Instance
        );
        if (resultProperty is null)
            return default!;
        var value = resultProperty.GetValue(task);
        if (value is null)
            return default!;
        return (T)value;
    }

    private static bool IsGenericTaskLikeType(Type type)
    {
        if (typeof(Task).IsAssignableFrom(type))
            return type.IsGenericType;
        return type.IsGenericType
            && string.Equals(
                type.GetGenericTypeDefinition().FullName,
                "System.Threading.Tasks.ValueTask`1",
                StringComparison.Ordinal
            );
    }

    private static bool IsTaskLikeType(Type type)
    {
        if (typeof(Task).IsAssignableFrom(type))
            return true;
        if (
            string.Equals(
                type.FullName,
                "System.Threading.Tasks.ValueTask",
                StringComparison.Ordinal
            )
        )
            return true;
        return type.IsGenericType
            && string.Equals(
                type.GetGenericTypeDefinition().FullName,
                "System.Threading.Tasks.ValueTask`1",
                StringComparison.Ordinal
            );
    }

    private static Type FindHostType(Assembly assembly, string typeName)
    {
        var type = assembly.GetType(typeName);
        if (type is not null)
            return type;
        foreach (var defined in assembly.DefinedTypes)
        {
            if (defined.Name == typeName)
                return defined.AsType();
        }
        throw new GenerateInfoException(
            $"Host type '{typeName}' was not found in the compiled assembly. Ensure MemberHost.TypeName matches the host type declaration."
        );
    }

    private static object? CreateHostInstance(Assembly assembly, Type typeInfo)
    {
        // 结构体宿主没有构造函数, 使用 Activator 创建装箱实例; 类宿主保持原有 Assembly.CreateInstance 行为
        if (typeInfo.IsValueType)
            return Activator.CreateInstance(typeInfo);
        return assembly.CreateInstance(typeInfo.FullName!);
    }

    private static LoadedAssemblyScope LoadCollectible(string assemblyName, byte[] bytes)
    {
#if NETCOREAPP3_0_OR_GREATER || NET5_0_OR_GREATER
        var loadContext = new CollectibleAssemblyLoadContext(assemblyName);
        using var ms = new MemoryStream(bytes, writable: false);
        var assembly = loadContext.LoadFromStream(ms);
        return new LoadedAssemblyScope(assembly, loadContext);
#else
        return new LoadedAssemblyScope(Assembly.Load(bytes));
#endif
    }

    private static byte[] CompileToBytes(
        string assemblyName,
        string source,
        IEnumerable<MetadataReference>? additionalReferences,
        CSharpParseOptions? parseOptions,
        CSharpCompilationOptions? compilationOptions
    )
    {
        var compilation = CreateCompilation(
            assemblyName,
            source,
            additionalReferences,
            parseOptions,
            compilationOptions
        );
        return CompileToBytes(compilation, null);
    }

    private static byte[] CompileToBytes(
        CSharpCompilation compilation,
        IMemberGenerateInfo? expected
    )
    {
        DiagnosticException.ThrowIfErrors(compilation.GetDiagnostics(CancellationToken.None));
        if (expected is not null)
            CheckDeclaredTypes(compilation, expected);

        using var ms = new MemoryStream();
        var emitResult = compilation.Emit(ms, cancellationToken: CancellationToken.None);
        if (emitResult.Success is false)
            DiagnosticException.ThrowIfErrors(emitResult.Diagnostics);

        return ms.ToArray();
    }

    private static ImmutableArray<MetadataReference> BuildDefaultReferences()
    {
        var builder = ImmutableArray.CreateBuilder<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (
                var path in tpa.Split(
                    new[] { Path.PathSeparator },
                    StringSplitOptions.RemoveEmptyEntries
                )
            )
            {
                if (seen.Add(path) && File.Exists(path))
                    builder.Add(MetadataReference.CreateFromFile(path));
            }
        }

        if (builder.Count == 0)
        {
            var corePath = typeof(object).Assembly.Location;
            if (string.IsNullOrEmpty(corePath) is false && seen.Add(corePath))
                builder.Add(MetadataReference.CreateFromFile(corePath));
        }

        return builder.ToImmutable();
    }

#if NETCOREAPP3_0_OR_GREATER || NET5_0_OR_GREATER
    private sealed class CollectibleAssemblyLoadContext : AssemblyLoadContext
    {
        public CollectibleAssemblyLoadContext(string name)
            : base(name, isCollectible: true) { }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            return null;
        }
    }
#endif
}

/// <summary>
/// 成员编译宿主声明, 用于为 MethodCompilationInHost/PropertyCompilationInHost/FieldCompilationInHost 提供自定义宿主 (partial 类、派生类、结构体等)
/// </summary>
internal sealed class MemberHost
{
    /// <summary>
    /// 初始化成员编译宿主
    /// </summary>
    /// <param name="declaration">宿主类型声明 (不含类型体), 例如 "internal partial class Program" 或 "internal class Program : Base"</param>
    /// <param name="prelude">宿主前的顶层源码, 例如 using、基类或其他 partial 部分; 可为空</param>
    /// <param name="typeName">反射查找的宿主类型名称, 默认 "Program"</param>
    /// <exception cref="ArgumentException">declaration 或 typeName 为空白时抛出</exception>
    public MemberHost(string declaration, string prelude = "", string typeName = "Program")
    {
        if (string.IsNullOrWhiteSpace(declaration))
            throw new ArgumentException(
                "Host declaration cannot be null or whitespace.",
                nameof(declaration)
            );
        if (string.IsNullOrWhiteSpace(typeName))
            throw new ArgumentException(
                "Host type name cannot be null or whitespace.",
                nameof(typeName)
            );
        Declaration = declaration.Trim();
        Prelude = prelude ?? string.Empty;
        TypeName = typeName.Trim();
    }

    /// <summary>
    /// 宿主类型声明 (不含类型体)
    /// </summary>
    public string Declaration { get; }

    /// <summary>
    /// 宿主前的顶层源码 (基类、using、其他 partial 部分等)
    /// </summary>
    public string Prelude { get; }

    /// <summary>
    /// 反射查找的宿主类型名称
    /// </summary>
    public string TypeName { get; }

    internal string Wrap(string memberSource)
    {
        var builder = new StringBuilder();
        if (string.IsNullOrWhiteSpace(Prelude) is false)
            builder.Append(Prelude).Append("\r\n");
        builder
            .Append(Declaration)
            .Append("\r\n{\r\n")
            .Append(memberSource)
            .Append("\r\n}\r\n");
        return builder.ToString();
    }
}


/// <summary>
/// 已加载内存程序集作用域 (Dispose 时在支持的运行时上卸载可回收 AssemblyLoadContext)
/// </summary>
internal sealed class LoadedAssemblyScope : IDisposable
{
#if NETCOREAPP3_0_OR_GREATER || NET5_0_OR_GREATER
    private AssemblyLoadContext? _loadContext;

    internal LoadedAssemblyScope(Assembly assembly, AssemblyLoadContext loadContext)
    {
        Assembly = assembly;
        _loadContext = loadContext;
    }
#else
    internal LoadedAssemblyScope(Assembly assembly)
    {
        Assembly = assembly;
    }
#endif

    /// <summary>
    /// 已加载的程序集
    /// </summary>
    public Assembly Assembly { get; }

    /// <summary>
    /// 是否支持可回收卸载
    /// </summary>
    public bool IsCollectible
    {
        get
        {
#if NETCOREAPP3_0_OR_GREATER || NET5_0_OR_GREATER
            return _loadContext is not null && _loadContext.IsCollectible;
#else
            return false;
#endif
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
#if NETCOREAPP3_0_OR_GREATER || NET5_0_OR_GREATER
        if (_loadContext is not null)
        {
            _loadContext.Unload();
            _loadContext = null;
        }
#endif
    }
}
