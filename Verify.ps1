[CmdletBinding()]
param([string]$DalamudDir = "$env:APPDATA\XIVLauncher\addon\Hooks\15.0.4.3")
$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath "$DalamudDir\Dalamud.dll")) { throw "Please set -DalamudDir to your local API 15 folder" }
$DalamudDir = (Resolve-Path -LiteralPath $DalamudDir).Path
$previous = $env:DalamudDir
$homeDir = $env:DOTNET_CLI_HOME

function Build-PlateProject([string]$project) {
    dotnet build $project -c Release "-p:DalamudDir=$DalamudDir" -p:UseSharedCompilation=false --nologo -v:q
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $project" }
}

function Test-PlateLogic([string]$test, [string]$name, [string]$fixture, [string]$old, [string]$newText) {
    $path = "$PSScriptRoot\Research\$test\obj\sim"
    [void][IO.Directory]::CreateDirectory($path)
    $module = [IO.File]::ReadAllText("$PSScriptRoot\Plugin\$name.cs")
    if (!$module.Contains($old)) { throw "Test seam missing for $name" }
    if ($test -eq 'Capture') {
        $check = 'CharaViewPortrait.MemberFunctionPointers.ExportPortraitData != null'
        $export = 'source->CharaView.ExportPortraitData(&visible);'
        if (!$module.Contains($check) -or !$module.Contains($export)) { throw 'Update camera fallback simulation' }
        $module = $module.Replace($check, 'Fixture.CanExport').Replace($export, 'visible = Fixture.Exported;')
    }
    [IO.File]::WriteAllText("$path\UnderTest.cs", $module.Replace($old, $newText))
    $project = [IO.File]::ReadAllText("$PSScriptRoot\Plugin\PlateStudio.csproj").Replace('</Project>', @"
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="UnderTest.cs;..\..\$fixture;..\..\..\..\Plugin\Models.cs" />
  </ItemGroup>
</Project>
"@)
    [IO.File]::WriteAllText("$path\Sim.csproj", $project)
    Build-PlateProject "$path\Sim.csproj"
    dotnet "$path\bin\Release\net10.0-windows\Sim.dll" $DalamudDir
    if ($LASTEXITCODE -ne 0) { throw "Simulation failed for $name" }
}

try {
    $env:DalamudDir = $DalamudDir
    $env:DOTNET_CLI_HOME = "$PSScriptRoot\.dotnet"
    Build-PlateProject "$PSScriptRoot\Plugin\PlateStudio.csproj"
    Build-PlateProject "$PSScriptRoot\Tests\CollectionTests.csproj"
    dotnet "$PSScriptRoot\Tests\bin\Release\net10.0-windows\CollectionTests.dll" $DalamudDir "$PSScriptRoot\Plugin\bin\Release\net10.0-windows"
    if ($LASTEXITCODE -ne 0) { throw 'Host and storage tests failed.' }
    Test-PlateLogic Capture PlateCapture Program.cs 'AgentCharaCard.Instance()' 'Fixture.Current'
    Test-PlateLogic Editor PortraitEditor Test.cs 'unsafe class PortraitEditor' 'unsafe partial class PortraitEditor'
    & "$PSScriptRoot\Research\Thumb\Test-Thumbnail.ps1" -DalamudDir $DalamudDir
    Write-Output 'Offline verification complete.'
}
finally {
    $env:DOTNET_CLI_HOME = $homeDir
    $env:DalamudDir = $previous
}
