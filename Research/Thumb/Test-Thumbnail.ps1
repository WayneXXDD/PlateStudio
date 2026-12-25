# Offline only. Keep the actual Dalamud interfaces and struct layouts, but replace
# the native reference acquisition and codec with controlled test doubles.
[CmdletBinding()]
param([string]$DalamudDir = "$env:APPDATA\XIVLauncher\addon\Hooks\15.0.4.3")
$ErrorActionPreference = 'Stop'

$plugin = (Resolve-Path -LiteralPath "$PSScriptRoot\..\..\Plugin").Path
$build = "$PSScriptRoot\obj\thumbnail-tests"
[void][IO.Directory]::CreateDirectory($build)
$text = [IO.File]::ReadAllText("$plugin\Thumbnail.cs")
$sim = $text.Replace('borrowed.CreateWrapSharingLowLevelResource()', 'TestWrap.Retain(borrowed)')
if ($text -ceq $sim) { throw 'Native reference acquisition changed. Update the test seam first.' }
[IO.File]::WriteAllText("$build\ThumbnailSim.cs", $sim)

$template = [IO.File]::ReadAllText("$plugin\PlateStudio.csproj")
$project = $template.Replace('</Project>', @'
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="..\..\Program.cs;ThumbnailSim.cs" />
  </ItemGroup>
</Project>
'@)
[IO.File]::WriteAllText("$build\Thumb.csproj", $project)

dotnet build "$build\Thumb.csproj" "-p:DalamudDir=$DalamudDir" -p:UseSharedCompilation=false --nologo -v:q -c Release
if ($LASTEXITCODE -ne 0) { throw 'Thumbnail test build failed.' }
dotnet "$build\bin\Release\net10.0-windows\Thumb.dll" $DalamudDir
if ($LASTEXITCODE -ne 0) { throw 'Thumbnail tests failed.' }
