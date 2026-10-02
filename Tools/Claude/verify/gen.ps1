# Generates two csproj files (L4DRuntime / L4DEditor) that compile Assets/_L4D against the
# Unity DLLs referenced by Unity's own generated Assembly-CSharp*.csproj.
# Lets you catch compile errors with `dotnet build` without focusing the Unity editor.
# Re-run after Unity regenerates its csproj files (package/Unity version changes).
$out = $PSScriptRoot
$proj = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path

function Get-Refs($csproj) {
    [xml]$x = Get-Content $csproj -Raw
    $refs = @()
    foreach ($r in $x.Project.ItemGroup.Reference) { if ($r.HintPath) { $refs += $r.HintPath } }
    # package assemblies: ProjectReference -> compiled Library/ScriptAssemblies DLL
    foreach ($p in $x.Project.ItemGroup.ProjectReference) {
        if ($p.Include) {
            $dll = Join-Path $proj ("Library\ScriptAssemblies\" + [IO.Path]::GetFileNameWithoutExtension($p.Include) + ".dll")
            if (Test-Path $dll) { $refs += $dll }
        }
    }
    $defines = ($x.Project.PropertyGroup | Where-Object { $_.DefineConstants }).DefineConstants
    return @{ Refs = $refs; Defines = $defines }
}

function Write-Proj($name, $info, $include, $exclude, $extra) {
    $refXml = ($info.Refs | ForEach-Object { "    <Reference Include=`"$([IO.Path]::GetFileNameWithoutExtension($_))`"><HintPath>$_</HintPath><Private>false</Private></Reference>" }) -join "`n"
    $content = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.1</TargetFramework>
    <LangVersion>9.0</LangVersion>
    <EnableDefaultItems>false</EnableDefaultItems>
    <NoStdLib>true</NoStdLib>
    <NoConfig>true</NoConfig>
    <DisableImplicitFrameworkReferences>true</DisableImplicitFrameworkReferences>
    <GenerateAssemblyInfo>false</GenerateAssemblyInfo>
    <AssemblyName>$name</AssemblyName>
    <DefineConstants>$($info.Defines)</DefineConstants>
    <NoWarn>0169;0649;0414;CS8632</NoWarn>
    <MSBuildWarningsAsMessages>MSB3277</MSBuildWarningsAsMessages>
    <Nullable>disable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="$include" Exclude="$exclude" />
  </ItemGroup>
  <ItemGroup>
$refXml
  </ItemGroup>
$extra
</Project>
"@
    New-Item -ItemType Directory -Force (Join-Path $out $name) | Out-Null
    Set-Content -Path (Join-Path $out "$name\$name.csproj") -Value $content -Encoding utf8
}

$rt = Get-Refs "$proj\Assembly-CSharp.csproj"
$ed = Get-Refs "$proj\Assembly-CSharp-Editor.csproj"
# editor csproj can lag behind package changes: also give it every runtime reference (deduped)
$names = @{}
foreach ($r in $ed.Refs) { $names[[IO.Path]::GetFileName($r)] = $true }
$extra = @($rt.Refs | Where-Object { -not $names.ContainsKey([IO.Path]::GetFileName($_)) })
$ed.Refs = @($ed.Refs + $extra) | Where-Object { $_ -notmatch "Assembly-CSharp\.dll$" }

Write-Proj "L4DRuntime" $rt "$proj\Assets\_L4D\**\*.cs" "$proj\Assets\_L4D\**\Editor\**\*.cs" ""
$pr = "  <ItemGroup><ProjectReference Include=`"..\L4DRuntime\L4DRuntime.csproj`" /></ItemGroup>"
Write-Proj "L4DEditor" $ed "$proj\Assets\_L4D\**\Editor\**\*.cs" "" $pr
"generated: runtime refs=$($rt.Refs.Count) editor refs=$($ed.Refs.Count)"
