# HKW.SourceGeneratorUtils

为 Roslyn 增量源生成器提供 **符号解析、C# 代码生成和增量缓存测试**。两个 NuGet 包都通过 `contentFiles` 分发 C# 源码，工具类型为 `internal`，直接编译进引用它们的项目。发布生成器时，无需额外携带工具库 DLL。

| 在哪个项目安装 | NuGet 包 | 用途 |
| --- | --- | --- |
| 源生成器 | [HKW.SourceGeneratorUtils](https://www.nuget.org/packages/HKW.SourceGeneratorUtils) | 读取特性与符号、构建值模型、生成类型和成员 |
| 单元测试 | [HKW.SourceGeneratorUtils.Testing](https://www.nuget.org/packages/HKW.SourceGeneratorUtils.Testing) | 内存编译、反射验证、运行生成器与检查缓存；自动引入主包源码 |

**最低要求**：C# 10、`Microsoft.CodeAnalysis.CSharp` 4.8.0（.NET 8+ SDK 或 Visual Studio 2022 17.8+）。仓库使用 .NET 10 SDK 构建：Demo 与测试项目的目标框架为 `net10.0`，示例生成器项目的目标框架为 `netstandard2.0` 并显式设置 `LangVersion` 10，Demo 使用 `latest`、测试项目使用仓库默认语言版本（见[版本与验证策略](#版本与验证策略)）。

[快速接入](#快速接入) · [生成代码](#生成代码) · [测试生成器](#测试生成器) · [常用接口](#常用接口) · [迁移指南](#迁移指南)

## 快速接入

### 源生成器项目

将以下配置合并到生成器的 `.csproj` 中。业务项目只需引用生成器，无需安装工具包。

```xml
<PropertyGroup>
  <TargetFramework>netstandard2.0</TargetFramework>
  <LangVersion>10</LangVersion>
  <EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules>
  <IsRoslynComponent>true</IsRoslynComponent>
</PropertyGroup>

<ItemGroup>
  <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.8.0" PrivateAssets="all" />
  <PackageReference Include="HKW.SourceGeneratorUtils" Version="0.3.0" PrivateAssets="all" />
</ItemGroup>
```

`PrivateAssets="all"` 避免将开发依赖传递给下游项目。无需把工具包注册为 Analyzer。源码支持关闭隐式 `using`，也支持启用或禁用可空引用类型检查。

### 单元测试项目

测试项目只需安装 Testing 包和 Roslyn，并以普通程序集引用的方式引用待测生成器。

```xml
<ItemGroup>
  <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.8.0" />
  <PackageReference Include="HKW.SourceGeneratorUtils.Testing" Version="0.3.0" PrivateAssets="all" />
</ItemGroup>
```

## 生成代码

下面的生成器读取项目的程序集名称，生成 `BuildInfo.AssemblyName`。示例只依赖主包和 Roslyn，不需要自定义标记特性。

```csharp
using HKW.SourceGeneratorUtils;
using Microsoft.CodeAnalysis;

[Generator]
public sealed class BuildInfoGenerator : IIncrementalGenerator
{
    private static readonly GeneratorContext Context = GeneratorContext.ForType<BuildInfoGenerator>();

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var names = context.CompilationProvider
            .Select(static (compilation, _) => compilation.AssemblyName ?? string.Empty)
            .WithTrackingName("AssemblyName");

        context.RegisterSourceOutput(names, static (output, name) =>
        {
            var type = new ObjectGenerateInfo("BuildInfo", ObjectGenerateType.Class)
            {
                Accessibility = Accessibility.Internal,
            };
            type.Members.Add(new PropertyGenerateInfo("string", "AssemblyName")
            {
                Accessibility = Accessibility.Public,
                IsStatic = true,
                ExpressionBody = $"\"{GeneratorHelper.EscapeStringLiteral(name)}\"",
            });
            output.AddSource("BuildInfo.g.cs", type.ToString(Context));
        });
    }
}
```

如果目标程序集名为 `SampleApp`，生成的 `BuildInfo.g.cs` 核心内容如下（省略 `[GeneratedCode]` 特性）：

```csharp
internal class BuildInfo
{
    public static string AssemblyName => "SampleApp";
}
```

**把可变构建器留在输出阶段。** 上例只将程序集名传给 `RegisterSourceOutput`。编辑无关文件时，即使 Roslyn 重新计算了名称，只要字符串的值不变，就可以复用生成结果。不要把 `Compilation`、`ISymbol`、语法节点或可变的 `*GenerateInfo` 作为增量模型传递。需要集合时可用 `EquatableArray<T>`；如果输出只依赖元素数量，直接保存数量即可。

### 运行仓库示例

在仓库根目录运行：

```powershell
dotnet run --project HKW.SourceGeneratorDemo
```

[Demo](https://github.com/Hakoyu/HKW.SourceGeneratorUtils/blob/master/HKW.SourceGeneratorDemo/Program.cs) 给 `PTest` 添加 `[SourceGeneratorTest("demo", Ints = [1, 2, 3])]`，然后打印生成的 `GeneratedSummary` 属性，输出 `demo:3`。

示例生成器项目（`HKW.SourceGenerator`）显式设置 `LangVersion` 10，与上面的生成器模板一致，源码不使用集合表达式等需要更高版本的语言特性（`SourceGeneratorTestAttribute.Ints` 使用 `Array.Empty<int>()`）。Demo 中的 `Ints = [1, 2, 3]` 是消费侧的特性用法，需要 C# 12，因此 Demo 项目使用 `LangVersion` latest；生成器项目本身在 C# 10 下编译通过。

[示例生成器](https://github.com/Hakoyu/HKW.SourceGeneratorUtils/blob/master/HKW.SourceGenerator/Generator.cs) 和标记特性不随工具包发布。它们在同一个程序集中，因此 Demo 同时将该项目作为 Analyzer 和普通程序集引用。以下警告只跳过当前目标，不限制通用代码构建器：

| 诊断 | 触发条件 | 处理方式 |
| --- | --- | --- |
| `HKW001` | 目标不是顶层、非泛型、非静态、非文件局部的普通 `partial class` | 将标记移至符合条件的类；不支持 `record class` |
| `HKW002` | 类名为 `GeneratedSummary`，或任一分部声明已有同名成员 | 重命名冲突的类型或成员 |

## 测试生成器

以下 MSTest 用例直接测试上面的 `BuildInfoGenerator`。两个包使用同一个命名空间 `HKW.SourceGeneratorUtils`。

```csharp
using HKW.SourceGeneratorUtils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class BuildInfoTests
{
    [TestMethod]
    public void GeneratesBuildInfoAndReusesOutput()
    {
        var sources = new[] { "class Example { }" };
        var result = TestHelper.RunGenerator<BuildInfoGenerator>(sources);
        result.ThrowIfErrors();

        var generated = result.GetGeneratedSources();
        Assert.AreEqual(1, generated.Count);
        StringAssert.Contains(generated["BuildInfo.g.cs"], "public static string AssemblyName");

        TestHelper.VerifyIncrementalCaching<BuildInfoGenerator>(
            sources,
            trackedStepNames: new[] { "AssemblyName" },
            requireCachedOutputs: true
        );
    }
}
```

- **生成结果**：`RunGenerator` 返回原始运行结果。`ThrowIfErrors()` 检查生成器异常和编译错误；合法的零输出不会失败，因此预期有输出时还要断言文件或成员。测试外部标记特性时，通过 `additionalReferences` 传入该程序集的 `MetadataReference`。
- **缓存命中**：默认分别新增无关文件、编辑第一棵语法树的末尾。`Cached` 表示直接复用，`Unchanged` 表示重新计算后值相等。默认接受两者；`requireCachedOutputs: true` 仅对输出步骤要求 `Cached`。
- **跟踪范围与对象图**：`trackedStepNames` 对应 `WithTrackingName`，缺少指定步骤或未命中缓存会失败；它只控制额外的缓存断言，不限制对象图检查范围。默认（`trackedStepNames` 为 `null` 或空集合）仍校验全部输出步骤命中缓存，并且 `checkObjectGraphForRoslynTypes` 默认为 `true`，检查全部自定义跟踪步骤的输出以及全部输出步骤的输入模型（源模型），发现不应缓存的 Roslyn 对象时报告步骤名与路径；即使只指定部分 `trackedStepNames`，其余自定义步骤同样受检。可显式设置 `checkObjectGraphForRoslynTypes: false` 关闭对象图检查。Roslyn 内置提供者输出（`Compilation`、`ParseOptions`、`AdditionalTexts`、`AnalyzerConfigOptions` 等，以及由它们 `Combine`/`Collect` 派生的无名节点）与内置管线步骤（`ForAttributeWithMetadataName` 内部管线、`SourceOutput`）不参与检查；未命名的用户节点与显式指定的 `trackedStepNames` 始终受检（即使与内置步骤同名）。Roslyn 已记录的输出步骤若产生零输出会抛出 `GenerateInfoException`；完全未记录输出步骤的生成器按无输出处理，不触发该异常，预期有输出时请自行断言生成文件。多文件测试可通过 `modifyCompilation` 指定编辑目标。
- **模型约束**：禁止缓存的 Roslyn 类型包括 `Compilation`、`ISymbol`、`SyntaxNode`、`SyntaxToken`、`SyntaxTrivia`、`SyntaxTree`、`SemanticModel`、`Location`、`SyntaxReference`、`IOperation`、`AttributeData`、`Diagnostic`、`AdditionalText`、`AnalyzerConfigOptionsProvider`、`AnalyzerConfigOptions`、`CompilationOptions`、`ParseOptions`、`MetadataReference` 与 `PortableExecutableReference`。模型中的 `default(ImmutableArray<T>)` 以及无法枚举/反射访问的成员会转换成带步骤名与路径的 `GenerateInfoException`，集合请改用 `ImmutableArray<T>.Empty` 或非默认实例。
- **相关变更**：修改影响生成结果的输入时，应复用 `result.Driver` 并断言生成文件的增删改，而不是要求缓存命中。

## 常用接口

| 任务 | 接口与说明 |
| --- | --- |
| 读取特性参数 | `AttributeParamDictionary` 支持构造参数、命名参数、枚举和嵌套数组转换；`AttributeData.GetSafeLocation()` / `ISymbol.GetSafeLocation()` 安全提取源码位置；`ISymbol.GetAttributes(...)` 返回全部匹配特性 |
| 查找成员与分析类型 | `FindMembersIncludingBaseTypes`、`GetEffectiveAccessibility()`、`IsAccessibleFromAssembly()`、`HasAccessibleParameterlessConstructor()`、`GetBaseType()`、`TryGetGenericTypeArguments()`、`IsNullableValueType()` / `IsNullableType()` / `UnwrapNullable()`、`GetNamespaceOrNull()`、`GetTaskResult()`、`GetGlobalFullName(includeNullability: true)` |
| 分部声明与语法辅助 | `IsFirstDeclaration()`、`IsPrimaryAttributeDeclaration()`、`FindNonPartialDeclarationLocation()` / `IsAllPartial()`、`GetAllUsings()`、`GetAllConstraintClauses()`、`IPropertySymbol.IsAutoProperty()`、`IMethodSymbol.GetBaseDefinition()`、`IParameterSymbol.FormatDefaultValue()` / `ToGenerateInfo()`、`ExpressionSyntax.GetInlineArrayExpressions()` / `GetObjectCreationArgumentList()` |
| 增量值模型与诊断 | `DiagnosticInfo`、`DiagnosticLocationInfo`、`DiagnosticBag`（纯值缓存并保留 `#pragma warning disable` 抑制状态）、`GeneratedSourceFile`、`ContainingTypeInfo.FromSymbol()`、`EquatableArray<T>` |
| 代码写入脚手架 | `IndentedTextWriter.WriteAutoGeneratedHeader()`、`BeginBlock()`、`BeginNamespace()`、`BeginContainingTypes()` |
| 构建调用与提取代码 | `BuildInvocationStatement()` 支持泛型、参数修饰符及 `ConfigureAwait(false)`；未归约扩展方法采用**接收者风格**：`source` 传接收者表达式，`this` 参数不参与实参计数，生成如 `value.Double()` 的调用；不再支持 0.2.x 的静态调用形式（`Ext.Double(value)`），按静态形式传入实参会抛 `ArgumentException` 或产生实参错位（相对 0.2.x 的破坏性变更，见[迁移指南](#迁移指南)）；已归约扩展方法与普通静态方法按原样处理。`ref readonly` 与 `in` 参数默认不强制加 `in`，`includeInModifier: true` 时补齐并保留已有 `ref`/`in` 前缀；`GetGetMethodContent()` 提取属性或索引器的 getter |
| 生成类型与成员 | `ObjectGenerateInfo` 组合构造函数、嵌套类型和成员，并在写入前校验类型组合；`FieldGenerateInfo`、`PropertyGenerateInfo`、`MethodGenerateInfo` 分别生成字段、属性和方法；`ParameterGenerateType.This` 生成扩展方法的 `this` 参数 |
| 设置特性与参数 | `GeneratorContext.ForType<T>()` 或 `FromAssembly()` 提供默认特性；`AttributeGenerateInfo` 和 `ParameterGenerateInfo` 描述特性及参数 |
| 比较与命名 | `HashCodeHelper.Combine`、`HashCodeBuilder` 用于进程内比较；跨进程稳定摘要用 `ComputeDeterministicStringHash()`；标识符与路径安全处理用 `EscapeIdentifier()`、`EscapeAccessPath()`、`SanitizeIdentifier()`；生成文件名用 `ITypeSymbol.GetSafeHintName()` 与 `GeneratorHelper.CreateSafeHintName()`（单符号仅对显式可空引用注解编码，非空引用类型与值类型摘要与 0.2.x 一致） |
| 编译与反射测试 | `CreateCompilation`、`MethodCompilation`（自动等待 async 结果并拆包同步异常）、`PropertyCompilation`、`FieldCompilation`；默认宿主不支持 partial/override/abstract/readonly 成员，请使用 `MemberHost` 搭配 `MethodCompilationInHost`/`PropertyCompilationInHost`/`FieldCompilationInHost`；`GeneratorRunTestResult` 提供 `RunAgain()`、`AssertStepReasons()`、`GetDiagnostics()`、`AssertHasDiagnostic()`、`AssertNoDiagnostic()`；使用 `using` 释放 `CompileAndLoadCollectible()` 返回的作用域 |

> 工具源码能用 C# 10 编译，不代表生成的所有语法都兼容 C# 10。目标项目使用 `required`、普通类主构造函数或分部属性时，分别需要 C# 11、12 或 13 及相应编译器。

## 版本与验证策略

- 两个包声明的最低要求是 C# 10 与 `Microsoft.CodeAnalysis.CSharp` 4.8.0。示例生成器 `HKW.SourceGenerator` 显式设置 `LangVersion` 10（与 README 模板一致）；Demo 使用 `LangVersion` latest 以演示消费侧的集合表达式用法。
- 仓库自身单元测试项目（`HKW.SourceGeneratorUtils.Tests`）以 .NET 10 运行并引用 Roslyn 5.9.0，用于覆盖需要新版编译器的测试场景（如分部属性等 C# 13 语法）。`dotnet test` 的全部单元测试在 Roslyn 5.9.0 上执行，不等同于 Roslyn 4.8.0 运行时测试。
- Roslyn 4.8.0 的编译与运行时兼容性由 `.github/scripts/Verify-Consumers.ps1` 验证：`Generator`（netstandard2.0）以及 `Testing`/`Both` 消费者以 `LangVersion=10`、`TreatWarningsAsErrors=true`、Nullable 禁用/启用双模式编译；`Runtime` 消费者在 Roslyn 4.8.0 运行时执行 `RoslynConsumer.cs`，覆盖 `CreateCompilation(SyntaxTree[])`、`FieldCompilation`/`PropertyCompilation`、`MethodCompilation`（含 async 等待）、`MethodCompilationInHost`（结构体 readonly 成员）、`GenerateInfoCheck`、`CompileAndLoadCollectible`、`RunGenerator`/`RunGeneratorFromCompilation`、异常传播，`BuildInvocationStatement` 的 `ref readonly` 参数（`RefReadOnlyParameter`）与 `GetSafeHintName()` 可空摘要断言，`ForAttributeWithMetadataName` 正常生成器（含跟踪步骤与直接注册）的默认缓存/对象图检查，以及 `VerifyIncrementalCaching` 的默认对象图检查（正常生成器通过、泄漏 `Location` 的生成器抛出 `GenerateInfoException`、`checkObjectGraphForRoslynTypes: false` 可关闭）。
- 库与 Testing 的手写源码不包含 `// <auto-generated />` 标记（该标记只用于真正生成的文件），因此消费者的 `TreatWarningsAsErrors` 与 `EnforceExtendedAnalyzerRules` 验证真实覆盖手写源码；仓库构建保持 0 警告 0 错误。

## 已知限制

- **编译助手宿主**：`MethodCompilation`/`PropertyCompilation`/`FieldCompilation` 使用固定宿主（非 partial、非 abstract 的普通类 `internal class Program`），不支持 `Abstract`/`Override`/`Partial` 成员或 `IsReadOnly` 成员（`readonly` 仅对结构体成员合法）；`new` 字段若宿主没有同名基类成员可能产生 CS0109 警告。默认宿主遇到不支持的成员会提前抛出带迁移指引的 `GenerateInfoException`。struct、partial 类、派生类等宿主请使用 `MemberHost(declaration, prelude, typeName)` 搭配 `MethodCompilationInHost`/`PropertyCompilationInHost`/`FieldCompilationInHost`，或 `CompileAndLoadCollectible` 搭配自定义宿主源码。
- **MethodCompilation 行为**：返回 `Task`/`Task<T>`/`ValueTask`/`ValueTask<T>` 的方法会被等待（`T` 为任务类型时直接返回任务对象；非泛型任务等待后返回 `default(T)`）；同步方法体抛出的 `TargetInvocationException` 会拆包并通过 `ExceptionDispatchInfo` 保留原始类型、消息与堆栈；开放泛型方法抛出 `GenerateInfoException`，请改用 `CompileAndLoadCollectible` 与 `MakeGenericMethod`。属性/字段 setter 的反射异常仍可能保持 `TargetInvocationException` 包装（仅 `MethodCompilation` 拆包）。
- **GenerateInfoCheck 反射边界**：字段 const/static/readonly/volatile/required、属性 required/abstract/virtual/override/sealed 访问器元数据、方法 async（`AsyncStateMachineAttribute` 与 async 迭代器的 `AsyncIteratorStateMachineAttribute`）/sealed/泛型参数与约束均双向校验；隐式接口实现成员在元数据中为 virtual final，按普通非虚成员校验（期望 `None` 通过，`Virtual`/`Override`/`sealed` 拒绝）；`abstract` 方法不能冒充 `Virtual`，`abstract override` 按 `Override` 接受；`new`、`unsafe`、结构体 readonly 修饰、`Default` 初始化器、重写方法约束继承、`Partial` 元数据以及 `notnull` 与无约束的区分无法通过反射可靠观察，需由生成文本或编译测试覆盖。
- **增量对象图检查**：默认开启（`checkObjectGraphForRoslynTypes: true`），按引用去重并主动枚举模型中的 `IEnumerable`，请使用有限且无副作用的序列；标准集合只检查元素，不检查其比较器等非元素字段。Roslyn 内置提供者输出（`Compilation`、`ParseOptions`、`AdditionalTexts`、`AnalyzerConfigOptions` 等及其 `Combine`/`Collect` 派生节点）与内置管线步骤（`ForAttributeWithMetadataName` 内部节点、`SourceOutput`）不参与检查，按结构与明确名称集合识别而非宽泛名称匹配；未命名用户节点与显式 `trackedStepNames` 始终检查（即使与内置步骤同名）。`default(ImmutableArray<T>)` 与无法枚举/反射访问的成员会转换为带步骤名和路径的 `GenerateInfoException`；Roslyn 已记录的输出步骤产生零输出会抛出 `GenerateInfoException`，完全未记录输出步骤的生成器按无输出处理。
- **扩展方法与可空性**：`BuildInvocationStatement` 对未归约扩展方法符号采用接收者风格（`source` 为接收者表达式，`this` 参数不计入实参）；不再支持 0.2.x 的静态调用形式，按静态形式传入实参会抛 `ArgumentException` 或产生实参错位；`ParameterGenerateType.This` 用于生成扩展方法的 `this` 参数。`GetSafeHintName()` 的确定性摘要仅对显式可空引用注解（`NullableAnnotation.Annotated`）编码，`NullableAnnotation.None` 与 `NotAnnotated` 归一化为不编码：可空与非空引用类型得到不同摘要（`IEnumerable<string>` 与 `IEnumerable<string?>`），同一逻辑类型不因符号来源或 nullable 上下文产生不同摘要，非空引用类型与值类型摘要保持 0.2.x 固定值；`GetUnderlineFullName` 仅对 `Annotated` 追加 `_Nullable`（`dynamic?` 除外）。

## 迁移指南

### 从 0.2.x 升级到 0.3.0


#### 1. 调整项目引用和生成器上下文

- 移除仅用于工具包的 `GeneratePathProperty`、`Analyzer` 和手动复制工具 DLL 到 `analyzers/dotnet/cs/` 的配置。保留生成器自身的打包配置。使用 `TestHelper` 的项目需引用 `HKW.SourceGeneratorUtils.Testing`。
- 用 `GeneratorContext.ForType<MyGenerator>()` 替代 `GeneratorHelper.Initialize()`、静态 `GeneratedCodeAttribute` 和静态默认特性。将上下文传给 `ToString(context)` 或 `WriteTo(writer, context)`。
- 在成员实例上设置 `DefaultAttributes` 以覆盖默认特性，或设置 `AddDefaultAttributes = false` 禁用它们。修改上下文返回的特性对象不会影响后续输出。

#### 2. 更新 API 和生成文件快照

| API | 迁移方式 |
| --- | --- |
| `AttributeGenerateInfo.Arguments` | 使用 `List<string>?` 直接传入特性实参表达式，不再使用 `ParameterGenerateInfo` |
| `AttributeParamDictionary` | 按 `IReadOnlyDictionary<string, AttributeParam>` 读取 |
| `GetTaskResult()` | 返回 `ITypeSymbol?`，同时支持 `Task<T>` 和 `ValueTask<T>` |
| `SyntaxTokenList.GetAccessibility()` | 使用 `Accessibility` 枚举区分 `private protected` 和 `protected internal` |
| `AssemblyInfo`、`SyntaxTreeInfo`、`TabString` | 已移除，删除相应引用 |
| `BuildInvocationStatement()`（未归约扩展方法） | 默认改为接收者风格：`source` 传接收者表达式，不再支持 `Ext.Method(value)` 静态调用形式（相对 0.2.x 为破坏性变更）；需要静态调用时请改写为接收者调用或自行拼接静态调用文本 |

`GetSafeHintName()` 默认输出 `可读前缀_8位十六进制摘要.g.cs`。摘要区分名称分段和大小写，泛型参数还包含所属类型或方法签名，并仅对显式可空引用注解（`NullableAnnotation.Annotated`）编码：`IEnumerable<string>` 与 `IEnumerable<string?>` 等可空/非可空类型摘要不同，`NullableAnnotation.None` 与 `NotAnnotated` 归一化为不编码，同一逻辑类型不因符号来源或 nullable 上下文不同产生不同摘要。非空引用类型与值类型摘要保持 0.2.x 原有固定值（如 `string`、`string[]`、`IEnumerable<string>`），显式可空注解类型（如 `string?`、`IEnumerable<string?>`）会得到新摘要。超长时只截断前缀。从 0.2.x 升级时请仅更新显式可空注解类型的文件名快照；手写的固定文件名不受影响。摘要降低碰撞概率，但不保证绝对唯一。`GetUnderlineFullName` 仅对显式可空注解追加 `_Nullable` 后缀（`dynamic?` 除外）。

#### 3. 检查构建器配置

以下冲突会在写入前抛出 `InvalidOperationException`：

- **字段**：不要同时设置 `required` 和 `readonly`。
- **方法**：`Contents` 和 `ExpressionBody` 二选一（仅含空白的 `Contents` 不视为方法体）。抽象方法或 `HasBody = false` 的方法不能提供正文。无体分部声明不要设置 `IsAsync`；异步分部实现会输出 `async partial`。`new` 与 `Override` 不能同时设置。
- **属性**：
  - 抽象属性只保留无实现访问器，不设置初始化器；表达式体不能与 setter、init 或自定义 getter 共存，但可保留未设置访问级别、特性或自定义方法体的默认 getter 占位。
  - `Default` 初始化器要求至少一个已定义访问器为自动实现（允许自动与块体/表达式访问器混合，如 `{ get; set { } } = 5`、`{ get { return 1; } set; } = 5`、`{ get; init => _ = value; } = 5`），无任何自动访问器时拒绝（编译器报 CS8050）；且不能与 `ExpressionBody` 或 `Abstract` 同时设置。
  - `required` 属性不能使用 `ExpressionBody`，必须定义 set 或 init 访问器，且该访问器的有效可访问性不得弱于属性（拒绝 `private set` 等）。模型不包含所属类型的可访问性，无法校验 CS9032（`required` 成员可见性不得低于包含类型）；将 `private required` 成员放入 `public`/`internal` 包含类型时编译器会报 CS9032，需调用方保证可见性。
  - `new` 与 `Override` 不能同时设置。
  - 设置访问器可访问性时，属性必须同时定义 get 与 set/init 两个访问器，且只能给其中一个访问器设置；访问器必须严格比属性更受限（按 C# 可访问域偏序判断 `protected`/`internal` 等组合）。属性未设置 `Accessibility`（`NotApplicable`）时，模型无法区分接口默认 `public` 与类隐式 `private`，将跳过“访问器严格更受限”的比较并交由编译器/宿主判断（双访问器要求与仅给一个访问器设置修饰符的限制仍然生效）。
- **对象**：`StaticClass`/`StaticPartialClass`/`Interface`/`PartialInterface` 不允许主构造函数参数，也不允许实例构造函数（静态构造函数允许）；`Enum` 不允许 `unsafe`/`new`/`file` 修饰符、非空主构造函数参数、构造函数、成员、嵌套类型、泛型约束或超过一个底层类型；空主构造函数参数列表视为未指定，`new enum`/`file enum` 在 C# 中合法但属于模型限制。

提取 getter 时，根表达式 `throw` 转为抛出语句，嵌套的 `?? throw` 仍保留在返回表达式中。

#### 4. 迁移字段和属性测试

`FieldCompilation` 和 `PropertyCompilation` **省略输入时只读，显式传入 `null` 时写入**。写入会执行 setter；只读属性没有 setter 时会抛出异常。

| 目的 | 调用参数 |
| --- | --- |
| 只读 | `(info)` 或 `(context, info)`，上下文可以为 `null` |
| 旧式只读调用（已过时） | `(info, context)` 仅在第二个参数是非空 `GeneratorContext` 时只读。请改用 `(context, info)`；显式传入 `null` 或值为 `null` 的 `GeneratorContext` 变量仍会绑定到此重载并执行赋值 |
| 写入后读取 | `(info, input)` 或 `(info, context, input)`，包括 `(info, input: null)`；位置字面量 `(info, null)` 会绑定到已过时的 `(info, context)` 重载并执行赋值，同时产生 CS0618（在警告即错误下失败） |
| 将上下文对象本身写入成员 | `(info, input: context)` |

```csharp
var field = new FieldGenerateInfo("string", "@class") { Default = "\"seed\"" };
var context = new GeneratorContext("Example", "1.0");
var initial = TestHelper.FieldCompilation<string>(field); // 读取 seed
var cleared = TestHelper.FieldCompilation<string?>(field, input: null); // 写入并读取 null
var withContext = TestHelper.FieldCompilation<string>(context, field);
var clearedWithContext = TestHelper.FieldCompilation<string?>(field, context, null);
```

#### 5. 更新类型断言和生成器测试

编译助手在声明作用域内用 Roslyn 绑定类型，再用反射检查成员和执行行为。标识符可使用 `@` 转义。元组按元素类型和顺序匹配，不要求元素名相同；`System.Nullable<int>` 等价于 `int?`，不等价于 `int`。单独调用 `GenerateInfoCheck` 仍可用，但只有反射信息，无法解析源文件的 `using` 别名；其反射校验范围与不可反射观察项见“已知限制”。`MethodCompilation` 会等待异步结果并拆包同步异常，开放泛型方法与不支持的宿主成员会抛出带说明的 `GenerateInfoException`；默认宿主只支持普通类成员，partial/override/abstract/readonly 成员请使用 `*InHost` 与 `MemberHost`，或 `CompileAndLoadCollectible`（详见“已知限制”）。

**编译输入。** 传入源码集合时继续使用 `RunGenerator`；已有 `CSharpCompilation` 时改用 `RunGeneratorFromCompilation`。默认程序集名带随机后缀，默认引用来自宿主。若要控制文件路径、预处理符号和名称，可传入已有语法树并设置 `fixedAssemblyName: true`。`references` 替换默认引用，空集合表示不使用基础引用；`additionalReferences` 始终在其后追加。驱动器默认沿用首棵树的解析选项。

```csharp
var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("class C {}", path: "C.cs");
var compilation = TestHelper.CreateCompilation(new[] { tree }, "Demo", fixedAssemblyName: true);
var run = TestHelper.RunGeneratorFromCompilation<BuildInfoGenerator>(compilation);
run.ThrowIfErrors();
```

**增量与容错。** 默认双场景验证只枚举一次输入序列。`VerifyIncrementalCaching` 默认（`checkObjectGraphForRoslynTypes: true`）检查全部自定义跟踪步骤与输出步骤输入模型，`trackedStepNames` 只用于额外缓存断言；Roslyn 内置提供者输出（及其 `Combine`/`Collect` 派生节点）与内置管线步骤不参与检查，未命名用户节点与显式 `trackedStepNames` 始终检查，`checkObjectGraphForRoslynTypes: false` 可关闭检查。对象图检查会主动枚举模型中的 `IEnumerable`，请使用有限且无副作用的序列；标准集合只检查元素，比较器等非元素字段不在检查范围内。模型中的 `default(ImmutableArray<T>)` 请改用 `ImmutableArray<T>.Empty` 或非默认实例；Roslyn 已记录的输出步骤产生零输出会抛出 `GenerateInfoException`，完全未记录输出步骤的生成器按无输出处理。示例保留整个 `Ints` 数组参与相等比较，等长替换也可能触发重算，即使摘要文本不变。整个参数为错误常量时跳过该键；数组内的错误元素会被跳过，后续索引前移。空数组返回零个元素，显式 null 数组可通过 `IsNullArray` 区分。

**异常断言。** 生成器抛出异常时，`ThrowIfErrors()` 和缓存验证会抛出 `GenerateInfoException`，原异常保存在 `InnerException`。单条和集合诊断仅在级别为 `Error` 时抛出 `DiagnosticException`。

#### 6. 验证本地源码包

将两个同版包打到同一空目录，执行 `.\.github\scripts\Verify-Consumers.ps1 -Feed <目录>`。脚本核对源码路径、编译规则、包依赖和意外构建产物，并以 `LangVersion` 10、`TreatWarningsAsErrors` 编译独立消费者（Nullable 禁用/启用双模式）；`Runtime` 消费者在 Roslyn 4.8.0 运行时验证 `VerifyIncrementalCaching` 默认对象图检查、`MethodCompilation`（含 async）、`MethodCompilationInHost`、`GenerateInfoCheck`、`CompileAndLoadCollectible`、`CreateCompilation(SyntaxTree[])`、`BuildInvocationStatement` 的 `ref readonly` 参数、`GetSafeHintName()` 可空摘要与 `ForAttributeWithMetadataName` 正常生成器等入口（详见“版本与验证策略”）。手写库源码不包含 `// <auto-generated />`，仅真正生成的代码带该标记。该检查不发布包，也不保证不同版本混用兼容。

## 许可

[MIT](https://github.com/Hakoyu/HKW.SourceGeneratorUtils/blob/master/LICENSE.txt)
