# HKW.SourceGeneratorUtils

为 Roslyn 增量源生成器提供 **符号解析、C# 代码生成和增量缓存测试**。两个 NuGet 包都通过 `contentFiles` 分发 C# 源码，工具类型为 `internal`，直接编译进引用它们的项目。发布生成器时，无需额外携带工具库 DLL。

| 在哪个项目安装 | NuGet 包 | 用途 |
| --- | --- | --- |
| 源生成器 | [HKW.SourceGeneratorUtils](https://www.nuget.org/packages/HKW.SourceGeneratorUtils) | 读取特性与符号、构建值模型、生成类型和成员 |
| 单元测试 | [HKW.SourceGeneratorUtils.Testing](https://www.nuget.org/packages/HKW.SourceGeneratorUtils.Testing) | 内存编译、反射验证、运行生成器与检查缓存；自动引入主包源码 |

**最低要求**：C# 10、`Microsoft.CodeAnalysis.CSharp` 4.8.0（.NET 8+ SDK 或 Visual Studio 2022 17.8+）。仓库中的 Demo 和测试项目使用 .NET 10。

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
- **跟踪范围**：`trackedStepNames` 对应 `WithTrackingName`，缺少指定步骤会失败。默认检查这些步骤的输出对象图，发现不应缓存的 Roslyn 对象时报告路径。多文件测试可通过 `modifyCompilation` 指定编辑目标。
- **相关变更**：修改影响生成结果的输入时，应复用 `result.Driver` 并断言生成文件的增删改，而不是要求缓存命中。

## 常用接口

| 任务 | 接口与说明 |
| --- | --- |
| 读取特性参数 | `AttributeParamDictionary` 支持构造参数、命名参数、枚举和嵌套数组转换 |
| 查找成员与分析类型 | `FindMembersIncludingBaseTypes`、`GetEffectiveAccessibility()`、`GetTaskResult()`、`GetGlobalFullName(includeNullability: true)` |
| 构建调用与提取代码 | `BuildInvocationStatement()` 支持泛型、参数修饰符及 `ConfigureAwait(false)`；`GetGetMethodContent()` 提取属性或索引器的 getter |
| 生成类型与成员 | `ObjectGenerateInfo` 组合构造函数、嵌套类型和成员；`FieldGenerateInfo`、`PropertyGenerateInfo`、`MethodGenerateInfo` 分别生成字段、属性和方法 |
| 设置特性与参数 | `GeneratorContext.ForType<T>()` 或 `FromAssembly()` 提供默认特性；`AttributeGenerateInfo` 和 `ParameterGenerateInfo` 描述特性及参数 |
| 比较与命名 | `HashCodeHelper.Combine`、`HashCodeBuilder` 用于进程内比较；跨进程稳定摘要用 `ComputeDeterministicStringHash()`，按类型生成文件名用 `GetSafeHintName()` |
| 编译与反射测试 | `CreateCompilation`、`MethodCompilation`、`PropertyCompilation`、`FieldCompilation`；使用 `using` 释放 `CompileAndLoadCollectible()` 返回的作用域 |

> 工具源码能用 C# 10 编译，不代表生成的所有语法都兼容 C# 10。目标项目使用 `required`、普通类主构造函数或分部属性时，分别需要 C# 11、12 或 13 及相应编译器。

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

`GetSafeHintName()` 默认输出 `可读前缀_8位十六进制摘要.g.cs`。摘要区分名称分段和大小写，泛型参数还包含所属类型或方法签名。超长时只截断前缀。请更新依赖该名称的快照；手写的固定文件名不受影响。摘要降低碰撞概率，但不保证绝对唯一。

#### 3. 检查构建器配置

以下冲突会在写入前抛出 `InvalidOperationException`：

- **字段**：不要同时设置 `required` 和 `readonly`。
- **方法**：`Contents` 和 `ExpressionBody` 二选一。抽象方法或 `HasBody = false` 的方法不能提供正文。无体分部声明不要设置 `IsAsync`；异步分部实现会输出 `async partial`。
- **属性**：抽象属性只保留无实现访问器，不设置初始化器。表达式体不能与 setter、init 或自定义 getter 共存，但可保留未设置访问级别、特性或自定义方法体的默认 getter 占位。

提取 getter 时，根表达式 `throw` 转为抛出语句，嵌套的 `?? throw` 仍保留在返回表达式中。

#### 4. 迁移字段和属性测试

`FieldCompilation` 和 `PropertyCompilation` **省略输入时只读，显式传入 `null` 时写入**。写入会执行 setter；只读属性没有 setter 时会抛出异常。

| 目的 | 调用参数 |
| --- | --- |
| 只读 | `(info)` 或 `(context, info)`，上下文可以为 `null` |
| 兼容旧式只读调用 | `(info, context)` 仅在第二个参数是非空 `GeneratorContext` 时只读；上下文可能为空时请改用 `(context, info)` |
| 写入后读取 | `(info, input)` 或 `(info, context, input)`，包括 `(info, null)` |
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

编译助手在声明作用域内用 Roslyn 绑定类型，再用反射检查成员和执行行为。标识符可使用 `@` 转义。元组按元素类型和顺序匹配，不要求元素名相同；`System.Nullable<int>` 等价于 `int?`，不等价于 `int`。单独调用 `GenerateInfoCheck` 仍可用，但只有反射信息，无法解析源文件的 `using` 别名。

**编译输入。** 传入源码集合时继续使用 `RunGenerator`；已有 `CSharpCompilation` 时改用 `RunGeneratorFromCompilation`。默认程序集名带随机后缀，默认引用来自宿主。若要控制文件路径、预处理符号和名称，可传入已有语法树并设置 `fixedAssemblyName: true`。`references` 替换默认引用，空集合表示不使用基础引用；`additionalReferences` 始终在其后追加。驱动器默认沿用首棵树的解析选项。

```csharp
var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("class C {}", path: "C.cs");
var compilation = TestHelper.CreateCompilation(new[] { tree }, "Demo", fixedAssemblyName: true);
var run = TestHelper.RunGeneratorFromCompilation<BuildInfoGenerator>(compilation);
run.ThrowIfErrors();
```

**增量与容错。** 默认双场景验证只枚举一次输入序列。对象图检查会主动枚举模型中的 `IEnumerable`，请使用有限且无副作用的序列；标准集合的比较器等非元素字段不在检查范围内。示例保留整个 `Ints` 数组参与相等比较，等长替换也可能触发重算，即使摘要文本不变。整个参数为错误常量时跳过该键；数组内的错误元素会被跳过，后续索引前移。空数组返回零个元素，显式 null 数组可通过 `IsNullArray` 区分。

**异常断言。** 生成器抛出异常时，`ThrowIfErrors()` 和缓存验证会抛出 `GenerateInfoException`，原异常保存在 `InnerException`。单条和集合诊断仅在级别为 `Error` 时抛出 `DiagnosticException`。

#### 6. 验证本地源码包

将两个同版包打到同一空目录，执行 `.\.github\scripts\Verify-Consumers.ps1 -Feed <目录>`。脚本核对源码路径、编译规则、包依赖和意外构建产物，并通过独立消费者验证 Roslyn 4.8。该检查不发布包，也不保证不同版本混用兼容。

## 许可

[MIT](https://github.com/Hakoyu/HKW.SourceGeneratorUtils/blob/master/LICENSE.txt)
