param(
    [string]$Feed = '.\artifacts',
    [ValidateNotNullOrEmpty()][string]$Tag,
    [switch]$MetadataOnly
)

$ErrorActionPreference = 'Stop'
$feedDir = (Resolve-Path -LiteralPath $Feed).Path
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$version = ([xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
$verifyArgs = @($feedDir, $version, $repoRoot)
if ($PSBoundParameters.ContainsKey('Tag')) { $verifyArgs += $Tag }
dotnet run --project (Join-Path $PSScriptRoot 'VerifyPackages.csproj') -- @verifyArgs
if ($LASTEXITCODE -ne 0) { throw 'Package metadata verification failed.' }
if ($MetadataOnly) { return }

$work = Join-Path $PSScriptRoot ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    # 隔离仓库属性和包缓存, 两个源码包只从本次打包目录还原
    '<Project />' | Set-Content (Join-Path $work 'Directory.Build.props')
    $local = [Security.SecurityElement]::Escape($feedDir)
    @"
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$local" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="HKW.SourceGeneratorUtils*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content (Join-Path $work 'NuGet.Config')

    foreach ($kind in 'Generator', 'Testing', 'Both', 'Runtime') {
        $modes = if ($kind -eq 'Runtime') { 'enable' } else { 'disable', 'enable' }
        foreach ($mode in $modes) {
            $dir = Join-Path $work "${kind}_$mode"
            New-Item -ItemType Directory -Path $dir | Out-Null
            $project = Join-Path $dir "$kind.csproj"
            $target = if ($kind -eq 'Generator') { 'netstandard2.0' } else { 'net10.0' }
            $output = if ($kind -eq 'Runtime') { 'Exe' } else { 'Library' }
            @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>$target</TargetFramework>
    <OutputType>$output</OutputType>
    <LangVersion>10</LangVersion>
    <Nullable>$mode</Nullable>
    <ImplicitUsings>disable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <RestorePackagesPath>`$(MSBuildProjectDirectory)/../packages</RestorePackagesPath>
  </PropertyGroup>
  <PropertyGroup Condition="'$kind' == 'Generator'">
    <EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules>
    <IsRoslynComponent>true</IsRoslynComponent>
    <GenerateDocumentationFile>true</GenerateDocumentationFile>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="[4.8.0]" PrivateAssets="all" />
    <PackageReference Include="Microsoft.CodeAnalysis.Analyzers" Version="3.3.4" PrivateAssets="all" Condition="'$kind' == 'Generator'" />
    <PackageReference Include="HKW.SourceGeneratorUtils" Version="[$version]" PrivateAssets="all" Condition="'$kind' == 'Generator' Or '$kind' == 'Both'" />
    <PackageReference Include="HKW.SourceGeneratorUtils.Testing" Version="[$version]" PrivateAssets="all" Condition="'$kind' != 'Generator'" />
  </ItemGroup>
</Project>
"@ | Set-Content $project
            $source = Join-Path $dir 'Consumer.cs'
            $sample = if ($kind -eq 'Runtime') { 'RoslynConsumer.cs' } else { "${kind}Consumer.cs" }
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot $sample) -Destination $source
            Write-Host "Checking $kind (Nullable=$mode)"
            dotnet build $project --nologo
            if ($LASTEXITCODE -ne 0) { throw "Build failed: $kind ($mode)." }
            if ($kind -eq 'Runtime') {
                dotnet run --project $project --no-build
                if ($LASTEXITCODE -ne 0) { throw 'Roslyn 4.8 runtime verification failed.' }
            }
        }
    }
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force
}
