#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace HKW.SourceGeneratorUtils;

internal static partial class TestHelper
{
    /// <summary>
    /// 创建测试用 CSharpCompilation
    /// </summary>
    /// <param name="assemblyName">程序集名称</param>
    /// <param name="source">源代码</param>
    /// <param name="additionalReferences">附加元数据引用</param>
    /// <param name="parseOptions">可选语法解析选项</param>
    /// <param name="compilationOptions">可选编译选项 (为空时默认生成动态链接库)</param>
    /// <param name="fixedAssemblyName">是否保留原名而不追加随机后缀</param>
    /// <param name="references">替代宿主引用的基础集合, null 使用宿主引用, 空集合表示无基础引用</param>
    /// <returns>编译对象</returns>
    public static CSharpCompilation CreateCompilation(
        string assemblyName,
        string source,
        IEnumerable<MetadataReference>? additionalReferences = null,
        CSharpParseOptions? parseOptions = null,
        CSharpCompilationOptions? compilationOptions = null,
        bool fixedAssemblyName = false,
        IEnumerable<MetadataReference>? references = null
    )
    {
        return CreateCompilation(
            assemblyName,
            new[] { source },
            additionalReferences,
            parseOptions,
            compilationOptions,
            fixedAssemblyName,
            references
        );
    }

    /// <summary>
    /// 使用多个源码文件创建测试用 CSharpCompilation
    /// </summary>
    /// <param name="assemblyName">程序集名称</param>
    /// <param name="sources">源代码集合</param>
    /// <param name="additionalReferences">附加元数据引用</param>
    /// <param name="parseOptions">可选语法解析选项</param>
    /// <param name="compilationOptions">可选编译选项 (为空时默认生成动态链接库)</param>
    /// <param name="fixedAssemblyName">是否保留原名而不追加随机后缀</param>
    /// <param name="references">替代宿主引用的基础集合, null 使用宿主引用, 空集合表示无基础引用</param>
    /// <returns>编译对象</returns>
    public static CSharpCompilation CreateCompilation(
        string assemblyName,
        IEnumerable<string> sources,
        IEnumerable<MetadataReference>? additionalReferences = null,
        CSharpParseOptions? parseOptions = null,
        CSharpCompilationOptions? compilationOptions = null,
        bool fixedAssemblyName = false,
        IEnumerable<MetadataReference>? references = null
    )
    {
        var syntaxTrees = sources.Select(s =>
            CSharpSyntaxTree.ParseText(s, parseOptions, cancellationToken: CancellationToken.None)
        );
        return CreateCompilation(
            syntaxTrees,
            assemblyName,
            additionalReferences,
            compilationOptions,
            fixedAssemblyName,
            references
        );
    }

    /// <summary>
    /// 使用原始语法树创建编译, 保留每个文件的路径和解析选项. 语法树在前以避免空集合与源码重载歧义
    /// </summary>
    /// <param name="syntaxTrees">输入语法树</param>
    /// <param name="assemblyName">程序集名称</param>
    /// <param name="additionalReferences">追加到基础集合之后的元数据引用</param>
    /// <param name="compilationOptions">可选编译选项</param>
    /// <param name="fixedAssemblyName">是否保留原名而不追加随机后缀</param>
    /// <param name="references">替代宿主引用的基础集合, null 使用宿主引用, 空集合表示无基础引用</param>
    public static CSharpCompilation CreateCompilation(
        IEnumerable<SyntaxTree> syntaxTrees,
        string assemblyName,
        IEnumerable<MetadataReference>? additionalReferences = null,
        CSharpCompilationOptions? compilationOptions = null,
        bool fixedAssemblyName = false,
        IEnumerable<MetadataReference>? references = null
    )
    {
        references ??= DefaultReferencesCache.Value;
        if (additionalReferences is not null)
            references = references.Concat(additionalReferences);

        return CSharpCompilation.Create(
            fixedAssemblyName ? assemblyName : $"{assemblyName}_{Guid.NewGuid():N}",
            syntaxTrees,
            references,
            compilationOptions ?? new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );
    }
}
