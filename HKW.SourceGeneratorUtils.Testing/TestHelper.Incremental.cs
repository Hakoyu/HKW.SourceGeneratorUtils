#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace HKW.SourceGeneratorUtils;

internal static partial class TestHelper
{
    /// <summary>
    /// 运行增量源生成器并返回生成结果与输出编译
    /// </summary>
    /// <typeparam name="TGenerator">增量源生成器类型</typeparam>
    /// <param name="sources">输入源代码集合</param>
    /// <param name="additionalReferences">附加元数据引用</param>
    /// <param name="parseOptions">可选解析选项</param>
    /// <param name="additionalTexts">可选附加文本集合 (AdditionalFiles)</param>
    /// <param name="optionsProvider">可选分析器配置选项提供器 (AnalyzerConfigOptionsProvider)</param>
    /// <param name="compilationOptions">可选编译选项</param>
    /// <returns>增量源生成器运行结果</returns>
    public static GeneratorRunTestResult RunGenerator<TGenerator>(
        IEnumerable<string> sources,
        IEnumerable<MetadataReference>? additionalReferences = null,
        CSharpParseOptions? parseOptions = null,
        IEnumerable<AdditionalText>? additionalTexts = null,
        AnalyzerConfigOptionsProvider? optionsProvider = null,
        CSharpCompilationOptions? compilationOptions = null
    )
        where TGenerator : IIncrementalGenerator, new()
    {
        return RunGenerator(
            new TGenerator(),
            sources,
            additionalReferences,
            parseOptions,
            additionalTexts,
            optionsProvider,
            compilationOptions
        );
    }

    /// <summary>
    /// 运行增量源生成器并返回生成结果与输出编译
    /// </summary>
    /// <param name="generator">增量源生成器实例</param>
    /// <param name="sources">输入源代码集合</param>
    /// <param name="additionalReferences">附加元数据引用</param>
    /// <param name="parseOptions">可选解析选项</param>
    /// <param name="additionalTexts">可选附加文本集合 (AdditionalFiles)</param>
    /// <param name="optionsProvider">可选分析器配置选项提供器 (AnalyzerConfigOptionsProvider)</param>
    /// <param name="compilationOptions">可选编译选项</param>
    /// <returns>增量源生成器运行结果</returns>
    public static GeneratorRunTestResult RunGenerator(
        IIncrementalGenerator generator,
        IEnumerable<string> sources,
        IEnumerable<MetadataReference>? additionalReferences = null,
        CSharpParseOptions? parseOptions = null,
        IEnumerable<AdditionalText>? additionalTexts = null,
        AnalyzerConfigOptionsProvider? optionsProvider = null,
        CSharpCompilationOptions? compilationOptions = null
    )
    {
        if (generator is null)
            throw new ArgumentNullException(nameof(generator));

        var compilation = CreateCompilation(
            generator.GetType().Name,
            sources,
            additionalReferences,
            parseOptions,
            compilationOptions
        );
        return RunGeneratorFromCompilation(
            generator,
            compilation,
            additionalTexts,
            optionsProvider,
            parseOptions
        );
    }

    /// <summary>
    /// 使用现有编译运行增量生成器, 未指定生成代码的解析选项时沿用首棵语法树的选项
    /// </summary>
    public static GeneratorRunTestResult RunGeneratorFromCompilation<TGenerator>(
        CSharpCompilation compilation,
        IEnumerable<AdditionalText>? additionalTexts = null,
        AnalyzerConfigOptionsProvider? optionsProvider = null,
        CSharpParseOptions? parseOptions = null
    )
        where TGenerator : IIncrementalGenerator, new()
    {
        return RunGeneratorFromCompilation(
            new TGenerator(),
            compilation,
            additionalTexts,
            optionsProvider,
            parseOptions
        );
    }

    /// <summary>
    /// 使用现有编译运行增量生成器, 未指定生成代码的解析选项时沿用首棵语法树的选项
    /// </summary>
    public static GeneratorRunTestResult RunGeneratorFromCompilation(
        IIncrementalGenerator generator,
        CSharpCompilation compilation,
        IEnumerable<AdditionalText>? additionalTexts = null,
        AnalyzerConfigOptionsProvider? optionsProvider = null,
        CSharpParseOptions? parseOptions = null
    )
    {
        if (generator is null)
            throw new ArgumentNullException(nameof(generator));
        if (compilation is null)
            throw new ArgumentNullException(nameof(compilation));
        parseOptions ??= compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions;
        var driver = CSharpGeneratorDriver.Create(
            generators: new[] { generator.AsSourceGenerator() },
            additionalTexts: additionalTexts,
            parseOptions: parseOptions,
            optionsProvider: optionsProvider,
            driverOptions: new GeneratorDriverOptions(
                disabledOutputs: IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true
            )
        );

        driver = (CSharpGeneratorDriver)
            driver.RunGeneratorsAndUpdateCompilation(
                compilation,
                out var outputCompilation,
                out var diagnostics
            );

        var runResult = driver.GetRunResult();
        return new GeneratorRunTestResult(driver, runResult, outputCompilation, diagnostics);
    }

    /// <summary>
    /// 验证增量源生成器在添加无关源码树及同文件末尾追加无关代码后是否命中增量缓存 (Cached 或 Unchanged), 并检查跟踪模型与输出步骤输入模型未泄漏 Roslyn 编译对象
    /// <para>trackedStepNames 为 null 或空集合时只校验所有输出步骤的缓存原因, 不逐个断言自定义跟踪步骤; 指定的跟踪名必须存在, 且始终校验其缓存命中</para>
    /// <para>checkObjectGraphForRoslynTypes 为 true (默认) 时, 对象图检查覆盖全部自定义跟踪步骤输出与全部输出步骤的输入模型, 即使 trackedStepNames 只指定了部分步骤; 可设为 false 关闭</para>
    /// <para>Roslyn 已记录的输出步骤若产生零输出会抛出 GenerateInfoException; 完全未记录输出步骤的生成器按无输出处理, 不触发该异常, 预期有输出时需自行断言生成文件</para>
    /// <para>对象图检查按引用去重并主动枚举集合, 惰性序列可能产生副作用, 无限序列不会终止. 标准集合只检查元素, 不检查其他字段. Roslyn 内置提供者输出 (Compilation/ParseOptions/AdditionalTexts/AnalyzerConfigOptions 等及其 Combine) 与内置管线步骤 (ForAttribute 管线, SourceOutput) 不参与检查; 未命名的用户节点与显式指定的 trackedStepNames 始终参与检查</para>
    /// <para>模型中的 default(ImmutableArray&lt;T&gt;) 与其他无法枚举/访问的成员会转换为带步骤名与路径的 GenerateInfoException</para>
    /// </summary>
    /// <typeparam name="TGenerator">增量源生成器类型</typeparam>
    /// <param name="sources">初始输入源代码集合</param>
    /// <param name="trackedStepNames">需要断言缓存命中的自定义跟踪步骤名称 (为空时校验所有输出步骤; 对象图检查始终覆盖全部自定义跟踪步骤, 显式指定的名称即使与内置步骤同名也必须检查)</param>
    /// <param name="additionalReferences">附加元数据引用</param>
    /// <param name="parseOptions">可选解析选项</param>
    /// <param name="checkObjectGraphForRoslynTypes">是否检查自定义跟踪步骤输出与输出步骤输入模型不含 ISymbol/Compilation/SyntaxNode/AdditionalText 等禁止缓存对象, 默认开启</param>
    /// <param name="verifySameTreeEdit">是否额外验证在首个源码树末尾追加无关类型时的增量缓存命中</param>
    /// <param name="additionalTexts">可选附加文本集合</param>
    /// <param name="optionsProvider">可选分析器配置选项提供器</param>
    /// <param name="requireCachedOutputs">是否要求输出步骤仅允许 Cached, 不接受重新计算后的 Unchanged</param>
    /// <param name="compilationOptions">可选编译选项</param>
    /// <returns>最后一次增量运行的驱动结果</returns>
    /// <exception cref="GenerateInfoException">未命中增量缓存, 检测到禁止对象泄漏, 跟踪步骤未记录或已记录的输出步骤产生零输出时抛出</exception>
    public static GeneratorDriverRunResult VerifyIncrementalCaching<TGenerator>(
        IEnumerable<string> sources,
        IEnumerable<string>? trackedStepNames = null,
        IEnumerable<MetadataReference>? additionalReferences = null,
        CSharpParseOptions? parseOptions = null,
        bool checkObjectGraphForRoslynTypes = true,
        bool verifySameTreeEdit = true,
        IEnumerable<AdditionalText>? additionalTexts = null,
        AnalyzerConfigOptionsProvider? optionsProvider = null,
        CSharpCompilationOptions? compilationOptions = null,
        bool requireCachedOutputs = false
    )
        where TGenerator : IIncrementalGenerator, new()
    {
        return VerifyIncrementalCaching(
            new TGenerator(),
            sources,
            trackedStepNames,
            additionalReferences,
            parseOptions,
            checkObjectGraphForRoslynTypes,
            verifySameTreeEdit,
            additionalTexts,
            optionsProvider,
            compilationOptions,
            requireCachedOutputs
        );
    }

    /// <summary>
    /// 验证增量源生成器在添加无关源码树及同文件末尾追加无关代码后是否命中增量缓存 (Cached 或 Unchanged), 并检查跟踪模型与输出步骤输入模型未泄漏 Roslyn 编译对象
    /// <para>trackedStepNames 为 null 或空集合时只校验所有输出步骤的缓存原因, 不逐个断言自定义跟踪步骤; 指定的跟踪名必须存在, 且始终校验其缓存命中</para>
    /// <para>checkObjectGraphForRoslynTypes 为 true (默认) 时, 对象图检查覆盖全部自定义跟踪步骤输出与全部输出步骤的输入模型, 即使 trackedStepNames 只指定了部分步骤; 可设为 false 关闭</para>
    /// <para>Roslyn 已记录的输出步骤若产生零输出会抛出 GenerateInfoException; 完全未记录输出步骤的生成器按无输出处理, 不触发该异常, 预期有输出时需自行断言生成文件</para>
    /// <para>对象图检查按引用去重并主动枚举集合, 惰性序列可能产生副作用, 无限序列不会终止. 标准集合只检查元素, 不检查其他字段. Roslyn 内置提供者输出 (Compilation/ParseOptions/AdditionalTexts/AnalyzerConfigOptions 等及其 Combine) 与内置管线步骤 (ForAttribute 管线, SourceOutput) 不参与检查; 未命名的用户节点与显式指定的 trackedStepNames 始终参与检查</para>
    /// <para>模型中的 default(ImmutableArray&lt;T&gt;) 与其他无法枚举/访问的成员会转换为带步骤名与路径的 GenerateInfoException</para>
    /// </summary>
    /// <param name="generator">增量源生成器实例</param>
    /// <param name="sources">初始输入源代码集合</param>
    /// <param name="trackedStepNames">需要断言缓存命中的自定义跟踪步骤名称 (为空时校验所有输出步骤; 对象图检查始终覆盖全部自定义跟踪步骤, 显式指定的名称即使与内置步骤同名也必须检查)</param>
    /// <param name="additionalReferences">附加元数据引用</param>
    /// <param name="parseOptions">可选解析选项</param>
    /// <param name="checkObjectGraphForRoslynTypes">是否检查自定义跟踪步骤输出与输出步骤输入模型不含 ISymbol/Compilation/SyntaxNode/AdditionalText 等禁止缓存对象, 默认开启</param>
    /// <param name="verifySameTreeEdit">是否额外验证在首个源码树末尾追加无关类型时的增量缓存命中</param>
    /// <param name="additionalTexts">可选附加文本集合</param>
    /// <param name="optionsProvider">可选分析器配置选项提供器</param>
    /// <param name="requireCachedOutputs">是否要求输出步骤仅允许 Cached, 不接受重新计算后的 Unchanged</param>
    /// <param name="compilationOptions">可选编译选项</param>
    /// <returns>最后一次增量运行的驱动结果</returns>
    /// <exception cref="GenerateInfoException">未命中增量缓存, 检测到禁止对象泄漏, 跟踪步骤未记录或已记录的输出步骤产生零输出时抛出</exception>
    public static GeneratorDriverRunResult VerifyIncrementalCaching(
        IIncrementalGenerator generator,
        IEnumerable<string> sources,
        IEnumerable<string>? trackedStepNames = null,
        IEnumerable<MetadataReference>? additionalReferences = null,
        CSharpParseOptions? parseOptions = null,
        bool checkObjectGraphForRoslynTypes = true,
        bool verifySameTreeEdit = true,
        IEnumerable<AdditionalText>? additionalTexts = null,
        AnalyzerConfigOptionsProvider? optionsProvider = null,
        CSharpCompilationOptions? compilationOptions = null,
        bool requireCachedOutputs = false
    )
    {
        if (generator is null)
            throw new ArgumentNullException(nameof(generator));
        if (verifySameTreeEdit)
        {
            sources = sources.ToArray();
            additionalReferences = additionalReferences?.ToArray();
            additionalTexts = additionalTexts?.ToArray();
        }
        var trackedList = trackedStepNames?.ToArray();
        var secondResult = VerifyIncrementalCaching(
            generator,
            sources,
            modifyCompilation: initial =>
            {
                var unrelatedTree = CSharpSyntaxTree.ParseText(
                    "// Unrelated change for incremental cache verification\ninternal static class __IncrementalCacheProbe { }",
                    parseOptions,
                    cancellationToken: CancellationToken.None
                );
                return initial.AddSyntaxTrees(unrelatedTree);
            },
            trackedStepNames: trackedList,
            additionalReferences: additionalReferences,
            parseOptions: parseOptions,
            checkObjectGraphForRoslynTypes: checkObjectGraphForRoslynTypes,
            additionalTexts: additionalTexts,
            optionsProvider: optionsProvider,
            compilationOptions: compilationOptions,
            requireCachedOutputs: requireCachedOutputs
        );

        if (verifySameTreeEdit)
        {
            secondResult = VerifyIncrementalCaching(
                generator,
                sources,
                modifyCompilation: initial =>
                {
                    if (initial.SyntaxTrees.Length == 0)
                        return initial;
                    var firstTree = initial.SyntaxTrees[0];
                    var editedText =
                        firstTree.GetText(CancellationToken.None)
                        + "\n// Unrelated same-tree edit\ninternal static class __SameTreeCacheProbe { }\n";
                    var editedTree = CSharpSyntaxTree.ParseText(
                        editedText,
                        parseOptions,
                        path: firstTree.FilePath,
                        cancellationToken: CancellationToken.None
                    );
                    return initial.ReplaceSyntaxTree(firstTree, editedTree);
                },
                trackedStepNames: trackedList,
                additionalReferences: additionalReferences,
                parseOptions: parseOptions,
                checkObjectGraphForRoslynTypes: checkObjectGraphForRoslynTypes,
                additionalTexts: additionalTexts,
                optionsProvider: optionsProvider,
                compilationOptions: compilationOptions,
                requireCachedOutputs: requireCachedOutputs
            );
        }

        return secondResult;
    }

    /// <summary>
    /// 使用自定义编译变更委托验证增量源生成器缓存命中与对象图纯净性
    /// <para>对象图检查覆盖全部自定义跟踪步骤输出与全部输出步骤的输入模型 (checkObjectGraphForRoslynTypes=true 时), 不限于 trackedStepNames</para>
    /// <para>Roslyn 已记录的输出步骤若产生零输出会抛出 GenerateInfoException; 完全未记录输出步骤的生成器按无输出处理, 不触发该异常</para>
    /// </summary>
    /// <param name="generator">增量源生成器实例</param>
    /// <param name="sources">初始输入源代码集合</param>
    /// <param name="modifyCompilation">产生第二次编译的修改委托</param>
    /// <param name="trackedStepNames">需要断言缓存命中的自定义跟踪步骤名称 (为空时不逐个断言自定义步骤缓存; 显式指定的名称始终参与对象图检查)</param>
    /// <param name="additionalReferences">附加元数据引用</param>
    /// <param name="parseOptions">可选解析选项</param>
    /// <param name="checkObjectGraphForRoslynTypes">是否检查跟踪步骤输出与输出步骤输入模型不含禁止缓存的 Roslyn 对象</param>
    /// <param name="additionalTexts">可选附加文本集合</param>
    /// <param name="optionsProvider">可选分析器配置选项提供器</param>
    /// <param name="requireCachedOutputs">是否要求输出步骤仅允许 Cached, 不接受重新计算后的 Unchanged</param>
    /// <param name="compilationOptions">可选编译选项</param>
    /// <returns>第二次增量运行的驱动结果</returns>
    /// <exception cref="GenerateInfoException">未命中增量缓存, 检测到禁止对象泄漏, 跟踪步骤未记录或已记录的输出步骤产生零输出时抛出</exception>
    public static GeneratorDriverRunResult VerifyIncrementalCaching(
        IIncrementalGenerator generator,
        IEnumerable<string> sources,
        Func<CSharpCompilation, CSharpCompilation> modifyCompilation,
        IEnumerable<string>? trackedStepNames = null,
        IEnumerable<MetadataReference>? additionalReferences = null,
        CSharpParseOptions? parseOptions = null,
        bool checkObjectGraphForRoslynTypes = true,
        IEnumerable<AdditionalText>? additionalTexts = null,
        AnalyzerConfigOptionsProvider? optionsProvider = null,
        CSharpCompilationOptions? compilationOptions = null,
        bool requireCachedOutputs = false
    )
    {
        if (generator is null)
            throw new ArgumentNullException(nameof(generator));
        if (modifyCompilation is null)
            throw new ArgumentNullException(nameof(modifyCompilation));

        var initialCompilation = CreateCompilation(
            generator.GetType().Name,
            sources,
            additionalReferences,
            parseOptions,
            compilationOptions
        );

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: new[] { generator.AsSourceGenerator() },
            additionalTexts: additionalTexts,
            parseOptions: parseOptions,
            optionsProvider: optionsProvider,
            driverOptions: new GeneratorDriverOptions(
                disabledOutputs: IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true
            )
        );

        driver = driver.RunGenerators(initialCompilation);
        ThrowIfGeneratorFailed(driver.GetRunResult(), 1);
        var secondCompilation = modifyCompilation(initialCompilation);
        driver = driver.RunGenerators(secondCompilation);

        var secondResult = driver.GetRunResult();
        ThrowIfGeneratorFailed(secondResult, 2);
        var generatorResult = secondResult.Results[0];

        var trackedStepNameArray = trackedStepNames?.ToArray();
        if (trackedStepNameArray is not null)
        {
            foreach (var stepName in trackedStepNameArray)
            {
                if (generatorResult.TrackedSteps.TryGetValue(stepName, out var steps) is false)
                    throw new GenerateInfoException($"Tracked step '{stepName}' was not recorded.");
                AssertStepsCached(stepName, steps);
            }
        }

        foreach (var kvp in generatorResult.TrackedOutputSteps)
            AssertStepsCached(kvp.Key, kvp.Value, requireCachedOutputs);

        // 对象图检查不再局限于 trackedStepNames: 默认(null/空集合)与显式指定步骤时都检查全部自定义跟踪步骤,
        // 并检查输出步骤的输入模型(源模型). Roslyn 内置提供者与内置管线步骤持有 Compilation/SyntaxTree 等对象,
        // 按节点结构与明确名称识别后跳过; 未命名用户节点与显式指定的名称仍检查.
        if (checkObjectGraphForRoslynTypes)
        {
            var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var explicitTrackedNames = new HashSet<string>(
                trackedStepNameArray ?? Array.Empty<string>(),
                StringComparer.Ordinal
            );
            foreach (var kvp in generatorResult.TrackedSteps)
            {
                var explicitlyTracked = explicitTrackedNames.Contains(kvp.Key);
                foreach (var step in kvp.Value)
                {
                    if (IsRoslynInternalTrackedStep(kvp.Key, step, explicitlyTracked))
                        continue;
                    AssertNoBannedRoslynObjects(kvp.Key, step, visited);
                }
            }

            foreach (var kvp in generatorResult.TrackedOutputSteps)
                AssertOutputStepInputs(kvp.Key, kvp.Value, visited);
        }

        return secondResult;
    }

    internal static void ThrowIfGeneratorFailed(GeneratorDriverRunResult result, int run)
    {
        foreach (var item in result.Results)
        {
            if (item.Exception is Exception cause)
            {
                var name = item.Generator.GetGeneratorType().FullName;
                throw new GenerateInfoException(
                    $"Generator '{name}' failed on run {run}: {cause.Message}\n{string.Join(Environment.NewLine, item.Diagnostics)}",
                    cause
                );
            }
        }
        DiagnosticException.ThrowIfErrors(result.Diagnostics);
    }

    internal static void AssertStepsCached(
        string stepName,
        ImmutableArray<IncrementalGeneratorRunStep> steps,
        bool requireCached = false
    )
    {
        // 零输出步骤(无步骤记录或步骤没有输出)视为配置错误: 文档说明输出步骤必须至少产生一个输出
        if (steps.IsDefaultOrEmpty)
        {
            throw new GenerateInfoException(
                $"Incremental caching check failed for step '{stepName}': the step was not recorded with any steps/outputs; zero-output steps are not allowed."
            );
        }

        foreach (var step in steps)
        {
            if (step.Outputs.IsDefaultOrEmpty)
            {
                throw new GenerateInfoException(
                    $"Incremental caching check failed for step '{stepName}': the step produced zero outputs; zero-output steps are not allowed."
                );
            }

            foreach (var output in step.Outputs)
            {
                if (
                    output.Reason != IncrementalStepRunReason.Cached
                    && (requireCached || output.Reason != IncrementalStepRunReason.Unchanged)
                )
                {
                    throw new GenerateInfoException(
                        $"Incremental caching check failed for step '{stepName}': expected {(requireCached ? "Cached" : "Cached or Unchanged")}, but got {output.Reason} ({step.Outputs.Length} outputs)."
                    );
                }
            }
        }
    }

    private static void AssertNoBannedRoslynObjects(
        string stepName,
        IncrementalGeneratorRunStep step,
        HashSet<object> visited
    )
    {
        foreach (var output in step.Outputs)
            CheckObjectGraph(stepName, output.Value, visited, path: "root");
    }

    private static void AssertOutputStepInputs(
        string stepName,
        ImmutableArray<IncrementalGeneratorRunStep> steps,
        HashSet<object> visited
    )
    {
        foreach (var step in steps)
        {
            foreach (var input in step.Inputs)
            {
                var source = input.Source;
                if (source is null)
                    continue;

                CheckOutputInputSource(
                    stepName,
                    source,
                    input.OutputIndex,
                    visited,
                    $"input:{source.Name}[{input.OutputIndex}]"
                );
            }
        }
    }

    private static void CheckOutputInputSource(
        string stepName,
        IncrementalGeneratorRunStep source,
        int outputIndex,
        HashSet<object> visited,
        string path
    )
    {
        // 内置提供者输出, ForAttribute 内部管线, 以及仅由内置提供者派生的无名节点 (Combine/Collect 等)
        // 不是用户模型; 按节点名称与上游管线递归判定, 不会因为名称为空就跳过用户节点
        if (IsRoslynInternalNode(source))
            return;

        if (
            source.Outputs.IsDefaultOrEmpty
            || outputIndex < 0
            || outputIndex >= source.Outputs.Length
        )
            return;

        CheckObjectGraph(stepName, source.Outputs[outputIndex].Value, visited, path);
    }

    private static bool IsRoslynInternalNode(IncrementalGeneratorRunStep source)
    {
        return IsRoslynInternalNode(
            source,
            new HashSet<IncrementalGeneratorRunStep>(ReferenceEqualityComparer.Instance)
        );
    }

    private static bool IsRoslynInternalNode(
        IncrementalGeneratorRunStep source,
        HashSet<IncrementalGeneratorRunStep> visiting
    )
    {
        if (
            IsRoslynBuiltInProviderLeaf(source) || IsRoslynInternalForAttributeStepName(source.Name)
        )
            return true;
        // 有名称的步骤属于用户跟踪步骤 (内置提供者叶子与内部管线已在上面识别)
        if (string.IsNullOrEmpty(source.Name) is false)
            return false;
        // 无名叶子节点是用户管道 (例如 SyntaxProvider 转换), 不是内置节点
        if (source.Inputs.IsDefaultOrEmpty)
            return false;
        if (visiting.Add(source) is false)
            return true;

        try
        {
            foreach (var input in source.Inputs)
            {
                var upstream = input.Source;
                if (upstream is not null && IsRoslynInternalNode(upstream, visiting) is false)
                    return false;
            }
            foreach (var output in source.Outputs)
            {
                if (IsRoslynProviderContainer(output.Value) is false)
                    return false;
            }
            return true;
        }
        finally
        {
            visiting.Remove(source);
        }
    }

    private static bool IsRoslynProviderObject(Type type)
    {
        return typeof(Compilation).IsAssignableFrom(type)
            || typeof(CompilationOptions).IsAssignableFrom(type)
            || typeof(ParseOptions).IsAssignableFrom(type)
            || typeof(AnalyzerConfigOptionsProvider).IsAssignableFrom(type)
            || typeof(AnalyzerConfigOptions).IsAssignableFrom(type)
            || typeof(AdditionalText).IsAssignableFrom(type)
            || typeof(MetadataReference).IsAssignableFrom(type)
            || typeof(SyntaxTree).IsAssignableFrom(type);
    }

    private static bool IsRoslynProviderValue(object? value)
    {
        // 内置提供者节点的输出只允许是 Roslyn 提供者对象或其容器, 不能是原始值或用户模型
        if (value is null)
            return true;
        var type = value.GetType();
        if (IsRoslynProviderObject(type))
            return true;
        return IsRoslynProviderContainerValue(type, value, allowPrimitive: false);
    }

    private static bool IsRoslynProviderContainer(object? value)
    {
        if (value is null)
            return true;
        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || value is string || value is decimal || value is Guid)
            return true;
        if (IsRoslynProviderObject(type))
            return true;
        return IsRoslynProviderContainerValue(type, value, allowPrimitive: true);
    }

    private static bool IsRoslynProviderContainerValue(Type type, object value, bool allowPrimitive)
    {
        // Roslyn Combine 产生的元组 (可能嵌套)
        if (type.FullName?.StartsWith("System.ValueTuple`", StringComparison.Ordinal) is true)
        {
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var item = field.GetValue(value);
                if (
                    (allowPrimitive ? IsRoslynProviderContainer(item) : IsRoslynProviderValue(item))
                    is false
                )
                    return false;
            }
            return true;
        }

        if (type.IsArray)
        {
            foreach (var item in (Array)value)
            {
                if (
                    (allowPrimitive ? IsRoslynProviderContainer(item) : IsRoslynProviderValue(item))
                    is false
                )
                    return false;
            }
            return true;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            if (IsDefaultImmutableArray(type, value))
                return false;
            foreach (var item in (IEnumerable)value)
            {
                if (
                    (allowPrimitive ? IsRoslynProviderContainer(item) : IsRoslynProviderValue(item))
                    is false
                )
                    return false;
            }
            return true;
        }

        return false;
    }

    private static bool IsRoslynInternalTrackedStep(
        string name,
        IncrementalGeneratorRunStep step,
        bool explicitlyTracked
    )
    {
        // Roslyn 内置提供者节点是叶子步骤且输出 Roslyn 提供者对象, 与同名用户跟踪步骤通过结构区分
        if (IsRoslynBuiltInProviderLeaf(step))
            return true;

        // 显式指定的 trackedStepNames 必须检查
        if (explicitlyTracked)
            return false;

        if (IsRoslynInternalForAttributeStepName(name))
            return true;

        if (name == "SourceOutput" && IsRoslynSourceOutputStep(step))
            return true;

        return false;
    }

    private static bool IsRoslynBuiltInProviderLeaf(IncrementalGeneratorRunStep step)
    {
        if (IsRoslynBuiltInProviderName(step.Name) is false)
            return false;
        if (step.Inputs.IsDefaultOrEmpty is false)
            return false;
        foreach (var output in step.Outputs)
        {
            if (IsRoslynProviderValue(output.Value) is false)
                return false;
        }
        return true;
    }

    private static bool IsRoslynBuiltInProviderName(string? name)
    {
        switch (name)
        {
            case "Compilation":
            case "CompilationOptions":
            case "ParseOptions":
            case "AnalyzerConfigOptions":
            case "AnalyzerConfigOptionsProvider":
            case "AdditionalTexts":
            case "MetadataReferences":
            case "SyntaxTrees":
                return true;
            default:
                return false;
        }
    }

    private static bool IsRoslynInternalForAttributeStepName(string? name)
    {
        // Roslyn ForAttributeWithMetadataName 内置管线使用的明确跟踪名 (4.8/5.9 一致)
        switch (name)
        {
            case "result_ForAttributeInternal":
            case "compilationAndGroupedNodes_ForAttributeWithMetadataName":
            case "compilationUnit_ForAttribute":
            case "compilationUnitAndGlobalAliases_ForAttribute":
            case "allUpGlobalAliases_ForAttribute":
            case "allUpIncludingCompilationGlobalAliases_ForAttribute":
            case "compilationGlobalAliases_ForAttribute":
            case "collectedGlobalAliases_ForAttribute":
                return true;
            default:
                return false;
        }
    }

    private static bool IsRoslynSourceOutputStep(IncrementalGeneratorRunStep step)
    {
        if (step.Outputs.IsDefaultOrEmpty)
            return false;
        foreach (var output in step.Outputs)
        {
            var value = output.Value;
            if (value is null)
                return false;
            var type = value.GetType();
            if (
                type.IsGenericType is false
                || type.GetGenericTypeDefinition() != typeof(ValueTuple<,>)
            )
                return false;
            var item1 = type.GetField("Item1")?.GetValue(value);
            var item2 = type.GetField("Item2")?.GetValue(value);
            if (
                IsSequenceElementNamed(item1, "GeneratedSourceText") is false
                || IsSequenceElementNamed(item2, "Diagnostic") is false
            )
                return false;
        }
        return true;
    }

    private static bool IsSequenceElementNamed(object? value, string elementTypeName)
    {
        if (value is null)
            return false;
        var type = value.GetType();
        if (type.IsArray)
            return type.GetElementType()?.Name == elementTypeName;
        foreach (var candidate in type.GetInterfaces())
        {
            if (
                candidate.IsGenericType
                && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                && candidate.GetGenericArguments()[0].Name == elementTypeName
            )
                return true;
        }
        return false;
    }

    private static void CheckObjectGraph(
        string stepName,
        object? value,
        HashSet<object> visited,
        string path
    )
    {
        if (value is null)
            return;

        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || value is string || value is decimal || value is Guid)
            return;

        if (IsBannedRoslynType(type))
        {
            throw new GenerateInfoException(
                $"Incremental pipeline step '{stepName}' retains banned Roslyn type '{type.FullName}' at '{path}', which breaks incremental caching."
            );
        }

        if (IsDefaultImmutableArray(type, value))
        {
            throw new GenerateInfoException(
                $"Incremental pipeline step '{stepName}' contains a default ImmutableArray<T> at '{path}', which cannot be enumerated or cached safely. Initialize it with ImmutableArray<T>.Empty or a non-default instance."
            );
        }

        if (visited.Add(value) is false)
            return;

        try
        {
            if (value is IEnumerable enumerable)
            {
                var index = 0;
                foreach (var item in enumerable)
                {
                    CheckObjectGraph(stepName, item, visited, $"{path}[{index}]");
                    index++;
                }

                if (IsStandardCollectionType(type))
                    return;
            }

            var currentType = type;
            while (currentType is not null && currentType != typeof(object))
            {
                var fields = currentType.GetFields(
                    BindingFlags.Instance
                        | BindingFlags.Public
                        | BindingFlags.NonPublic
                        | BindingFlags.DeclaredOnly
                );
                for (var i = 0; i < fields.Length; i++)
                {
                    var field = fields[i];
                    if (field.FieldType.IsPointer)
                        continue;

                    object? fieldValue;
                    try
                    {
                        fieldValue = field.GetValue(value);
                    }
                    catch (GenerateInfoException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        throw new GenerateInfoException(
                            $"Incremental pipeline step '{stepName}' could not inspect field '{field.Name}' at '{path}': {ex.Message}",
                            ex
                        );
                    }

                    CheckObjectGraph(stepName, fieldValue, visited, $"{path}.{field.Name}");
                }
                currentType = currentType.BaseType;
            }
        }
        catch (GenerateInfoException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new GenerateInfoException(
                $"Incremental pipeline step '{stepName}' could not enumerate or inspect value of type '{type.FullName}' at '{path}': {ex.Message}",
                ex
            );
        }
    }

    private static bool IsDefaultImmutableArray(Type type, object value)
    {
        if (
            type.IsGenericType is false
            || type.GetGenericTypeDefinition() != typeof(ImmutableArray<>)
        )
            return false;

        var isDefault = type.GetProperty("IsDefault", BindingFlags.Public | BindingFlags.Instance);
        return isDefault is not null && isDefault.GetValue(value) is true;
    }

    private static bool IsStandardCollectionType(Type type)
    {
        if (type.IsArray)
            return true;

        var ns = type.Namespace;
        return ns is not null
            && (
                ns == "System.Collections"
                || ns.StartsWith("System.Collections.", StringComparison.Ordinal)
            );
    }

    private static bool IsBannedRoslynType(Type type)
    {
        return typeof(Compilation).IsAssignableFrom(type)
            || typeof(ISymbol).IsAssignableFrom(type)
            || typeof(SyntaxNode).IsAssignableFrom(type)
            || typeof(SyntaxToken).IsAssignableFrom(type)
            || typeof(SyntaxTrivia).IsAssignableFrom(type)
            || typeof(SyntaxTree).IsAssignableFrom(type)
            || typeof(SemanticModel).IsAssignableFrom(type)
            || typeof(Location).IsAssignableFrom(type)
            || typeof(SyntaxReference).IsAssignableFrom(type)
            || typeof(IOperation).IsAssignableFrom(type)
            || typeof(AttributeData).IsAssignableFrom(type)
            || typeof(Diagnostic).IsAssignableFrom(type)
            || typeof(AdditionalText).IsAssignableFrom(type)
            || typeof(AnalyzerConfigOptionsProvider).IsAssignableFrom(type)
            || typeof(AnalyzerConfigOptions).IsAssignableFrom(type)
            || typeof(CompilationOptions).IsAssignableFrom(type)
            || typeof(ParseOptions).IsAssignableFrom(type)
            || typeof(MetadataReference).IsAssignableFrom(type)
            || typeof(PortableExecutableReference).IsAssignableFrom(type);
    }

    private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
    {
        public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();

        public new bool Equals(object? x, object? y)
        {
            return ReferenceEquals(x, y);
        }

        public int GetHashCode(object obj)
        {
            return RuntimeHelpers.GetHashCode(obj);
        }
    }
}

/// <summary>
/// 增量源生成器运行测试结果
/// </summary>
internal sealed class GeneratorRunTestResult
{
    /// <summary>
    /// 初始化增量源生成器运行测试结果
    /// </summary>
    /// <param name="driver">驱动实例</param>
    /// <param name="runResult">运行结果</param>
    /// <param name="outputCompilation">生成后编译对象</param>
    /// <param name="diagnostics">生成器诊断列表</param>
    public GeneratorRunTestResult(
        CSharpGeneratorDriver driver,
        GeneratorDriverRunResult runResult,
        Compilation outputCompilation,
        ImmutableArray<Diagnostic> diagnostics
    )
    {
        Driver = driver;
        RunResult = runResult;
        OutputCompilation = outputCompilation;
        Diagnostics = diagnostics;
    }

    /// <summary>
    /// 源生成器驱动
    /// </summary>
    public CSharpGeneratorDriver Driver { get; }

    /// <summary>
    /// 驱动运行结果
    /// </summary>
    public GeneratorDriverRunResult RunResult { get; }

    /// <summary>
    /// 包含生成代码后的编译对象
    /// </summary>
    public Compilation OutputCompilation { get; }

    /// <summary>
    /// 源生成器产生的诊断
    /// </summary>
    public ImmutableArray<Diagnostic> Diagnostics { get; }

    /// <summary>
    /// 所有生成的源码树
    /// </summary>
    public ImmutableArray<SyntaxTree> GeneratedTrees => RunResult.GeneratedTrees;

    /// <summary>
    /// 获取所有生成源码 (HintName -> 源码文本)
    /// </summary>
    /// <returns>生成源码字典</returns>
    public Dictionary<string, string> GetGeneratedSources()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var genResult in RunResult.Results)
        {
            foreach (var source in genResult.GeneratedSources)
                result[source.HintName] = source.SourceText.ToString();
        }
        return result;
    }

    /// <summary>
    /// 断言生成器及输出编译均不存在任何错误诊断
    /// </summary>
    public void ThrowIfErrors()
    {
        TestHelper.ThrowIfGeneratorFailed(RunResult, 1);
        DiagnosticException.ThrowIfErrors(OutputCompilation.GetDiagnostics(CancellationToken.None));
    }

    /// <summary>
    /// 复用当前 GeneratorDriver 在更新后的编译上执行增量重跑 (用于验证编辑后的重新计算与增量缓存)
    /// </summary>
    /// <param name="updatedCompilation">更新后的编译对象</param>
    /// <returns>新的运行结果</returns>
    public GeneratorRunTestResult RunAgain(CSharpCompilation updatedCompilation)
    {
        if (updatedCompilation is null)
            throw new ArgumentNullException(nameof(updatedCompilation));

        var updatedDriver = (CSharpGeneratorDriver)
            Driver.RunGeneratorsAndUpdateCompilation(
                updatedCompilation,
                out var outputCompilation,
                out var diagnostics
            );
        return new GeneratorRunTestResult(
            updatedDriver,
            updatedDriver.GetRunResult(),
            outputCompilation,
            diagnostics
        );
    }

    /// <summary>
    /// 断言指定跟踪步骤存在且其所有输出原因均落在允许集合内
    /// </summary>
    /// <param name="stepName">跟踪步骤名称</param>
    /// <param name="allowedReasons">允许的增量步骤运行原因</param>
    /// <exception cref="GenerateInfoException">步骤缺失, 无输出或包含不允许的运行原因时抛出</exception>
    public void AssertStepReasons(string stepName, params IncrementalStepRunReason[] allowedReasons)
    {
        if (string.IsNullOrWhiteSpace(stepName))
            throw new ArgumentException(
                "Step name cannot be null or whitespace.",
                nameof(stepName)
            );
        if (allowedReasons is null || allowedReasons.Length == 0)
            throw new ArgumentException("Allowed reasons cannot be empty.", nameof(allowedReasons));

        var foundStep = false;
        var outputCount = 0;
        var invalidReasons = new List<IncrementalStepRunReason>();

        foreach (var genResult in RunResult.Results)
        {
            var hasTracked = genResult.TrackedSteps.TryGetValue(stepName, out var steps);
            if (hasTracked is false)
                hasTracked = genResult.TrackedOutputSteps.TryGetValue(stepName, out steps);
            if (hasTracked is false)
                continue;

            foundStep = true;
            foreach (var step in steps)
            {
                foreach (var output in step.Outputs)
                {
                    outputCount++;
                    if (Array.IndexOf(allowedReasons, output.Reason) < 0)
                        invalidReasons.Add(output.Reason);
                }
            }
        }

        if (foundStep is false)
        {
            throw new GenerateInfoException(
                $"Tracked incremental step '{stepName}' was not recorded by the generator."
            );
        }

        if (outputCount == 0)
        {
            throw new GenerateInfoException(
                $"Tracked incremental step '{stepName}' produced zero outputs."
            );
        }

        if (invalidReasons.Count > 0)
        {
            throw new GenerateInfoException(
                $"Tracked incremental step '{stepName}' produced unexpected reason(s): [{string.Join(", ", invalidReasons)}]. Expected one of: [{string.Join(", ", allowedReasons)}]."
            );
        }
    }

    /// <summary>
    /// 获取生成器产生的匹配指定 ID 的全部诊断
    /// </summary>
    /// <param name="diagnosticId">诊断 ID</param>
    /// <returns>匹配的诊断数组</returns>
    public ImmutableArray<Diagnostic> GetDiagnostics(string diagnosticId)
    {
        if (string.IsNullOrWhiteSpace(diagnosticId))
            throw new ArgumentException(
                "Diagnostic ID cannot be null or whitespace.",
                nameof(diagnosticId)
            );

        var builder = ImmutableArray.CreateBuilder<Diagnostic>();
        for (var i = 0; i < Diagnostics.Length; i++)
        {
            if (string.Equals(Diagnostics[i].Id, diagnosticId, StringComparison.Ordinal))
                builder.Add(Diagnostics[i]);
        }
        return builder.ToImmutable();
    }

    /// <summary>
    /// 断言生成器至少报告了一条匹配指定条件的诊断, 并返回首个匹配项
    /// </summary>
    /// <param name="diagnosticId">诊断 ID</param>
    /// <param name="severity">可选期望严重级别</param>
    /// <param name="expectedSpanText">可选期望命中的源码片段文本</param>
    /// <param name="messageContains">可选期望消息包含的若干子串</param>
    /// <returns>首个匹配的诊断</returns>
    /// <exception cref="GenerateInfoException">未找到满足全部条件的诊断时抛出</exception>
    public Diagnostic AssertHasDiagnostic(
        string diagnosticId,
        DiagnosticSeverity? severity = null,
        string? expectedSpanText = null,
        params string[]? messageContains
    )
    {
        var matches = GetDiagnostics(diagnosticId);
        if (matches.IsEmpty)
        {
            var actual = Diagnostics.IsEmpty
                ? "<none>"
                : string.Join(", ", Diagnostics.Select(static d => d.Id));
            throw new GenerateInfoException(
                $"Expected generator diagnostic '{diagnosticId}', but none was reported. Actual diagnostics: [{actual}]."
            );
        }

        foreach (var diagnostic in matches)
        {
            if (severity.HasValue && diagnostic.Severity != severity.Value)
                continue;

            if (expectedSpanText is not null)
            {
                var spanText = ExtractLocationSpanText(diagnostic.Location);
                if (
                    spanText is null
                    || spanText.IndexOf(expectedSpanText, StringComparison.Ordinal) < 0
                )
                    continue;
            }

            if (messageContains is not null && messageContains.Length > 0)
            {
                var message = diagnostic.GetMessage();
                var allMatched = true;
                for (var i = 0; i < messageContains.Length; i++)
                {
                    if (
                        string.IsNullOrEmpty(messageContains[i]) is false
                        && message.IndexOf(messageContains[i], StringComparison.Ordinal) < 0
                    )
                    {
                        allMatched = false;
                        break;
                    }
                }
                if (allMatched is false)
                    continue;
            }

            return diagnostic;
        }

        throw new GenerateInfoException(
            $"Generator reported diagnostic '{diagnosticId}' ({matches.Length} time(s)), but none matched the expected severity/location/message criteria. First actual: {matches[0]}"
        );
    }

    /// <summary>
    /// 断言生成器未报告指定 ID 的任何诊断
    /// </summary>
    /// <param name="diagnosticId">诊断 ID</param>
    /// <exception cref="GenerateInfoException">存在匹配诊断时抛出</exception>
    public void AssertNoDiagnostic(string diagnosticId)
    {
        var matches = GetDiagnostics(diagnosticId);
        if (matches.IsEmpty is false)
        {
            throw new GenerateInfoException(
                $"Expected no generator diagnostic '{diagnosticId}', but found {matches.Length}: {matches[0]}"
            );
        }
    }

    private string? ExtractLocationSpanText(Location location)
    {
        if (location == Location.None)
            return null;

        if (location.SourceTree is { } sourceTree)
            return sourceTree.GetText(CancellationToken.None).ToString(location.SourceSpan);

        var filePath = location.GetLineSpan().Path;
        var hasFilePath = string.IsNullOrEmpty(filePath) is false;
        if (hasFilePath)
        {
            foreach (var tree in OutputCompilation.SyntaxTrees)
            {
                if (string.Equals(tree.FilePath, filePath, StringComparison.Ordinal) is false)
                    continue;
                var text = tree.GetText(CancellationToken.None);
                if (location.SourceSpan.End <= text.Length)
                    return text.ToString(location.SourceSpan);
            }
            return null;
        }

        // 未指定 SyntaxTree path (FilePath 为空) 时, 仅当恰有一棵非生成输入树时安全回退定位
        var generatedSet = new HashSet<SyntaxTree>(GeneratedTrees);
        SyntaxTree? singleInputTree = null;
        foreach (var tree in OutputCompilation.SyntaxTrees)
        {
            if (generatedSet.Contains(tree))
                continue;
            if (singleInputTree is not null)
                return null;
            singleInputTree = tree;
        }

        if (singleInputTree is not null)
        {
            var text = singleInputTree.GetText(CancellationToken.None);
            if (location.SourceSpan.End <= text.Length)
                return text.ToString(location.SourceSpan);
        }
        return null;
    }
}
