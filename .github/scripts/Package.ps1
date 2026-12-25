[CmdletBinding()]
param([string]$DalamudDir)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
Set-Location -LiteralPath $root
$id = 'PlateStudio'
$manifestPath = 'Plugin/PlateStudio.json'
$out = 'Plugin/bin/Release/net10.0-windows'
if (!$DalamudDir) {
    # Use the same API revision as the tested client instead of following an unpinned SDK.
    $apiCommit = 'def51a4c46309bc091803ca4b83df5154387699c'
    $tempDir = Join-Path $env:RUNNER_TEMP 'host-sdk'
    $sdkZip = "$tempDir.zip"
    $sdkBlob = '38d38297306beb8ea79d7ec0d1a7371e376374bb'
    try {
        Invoke-WebRequest -Uri "https://raw.githubusercontent.com/goatcorp/dalamud-distrib/$apiCommit/latest.zip" -OutFile $sdkZip -TimeoutSec 75 -MaximumRetryCount 1 -RetryIntervalSec 8
    } catch {
        Write-Output 'SDK CDN unavailable. Fetching the same pinned blob via GitHub API.'
        Invoke-WebRequest -Uri "https://api.github.com/repos/goatcorp/dalamud-distrib/git/blobs/$sdkBlob" -Headers @{Accept='application/vnd.github.raw+json'} -OutFile $sdkZip -TimeoutSec 75 -MaximumRetryCount 2 -RetryIntervalSec 10
    }
    $sourceHash = git hash-object --no-filters -- $sdkZip
    if ($LASTEXITCODE -ne 0 -or $sourceHash -cne $sdkBlob) { throw 'Unexpected SDK archive.' }
    Expand-Archive -LiteralPath $sdkZip -DestinationPath $tempDir
    $DalamudDir = $tempDir
}
$hostVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $DalamudDir 'Dalamud.dll')).Version
if ($hostVersion -ne [version]'15.0.4.3') { throw "Expected Dalamud 15.0.4.3, found $hostVersion." }
& ./Verify.ps1 -DalamudDir $DalamudDir
if ($LASTEXITCODE -ne 0) { throw 'Verification failed.' }

$manifest = Get-Content -Raw -LiteralPath $manifestPath -Encoding UTF8 | ConvertFrom-Json
$version = $manifest.AssemblyVersion
$dll = Join-Path $out "$id.dll"
$asm = [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path -LiteralPath $dll).Path)
$url = "https://raw.githubusercontent.com/WayneXXDD/$id/plugin-repo/plugins/$id/latest.zip"
if ($id -cne $asm.Name -or $id -cne $manifest.InternalName -or $version -cne $asm.Version.ToString() -or
    $version -notmatch '^\d+\.\d+\.\d+\.\d+$' -or $manifest.DalamudApiLevel -ne 15 -or
    $manifest.IsTestingExclusive -or $manifest.DownloadLinkInstall -cne $url -or $manifest.DownloadLinkUpdate -cne $url) {
    throw 'Unexpected assembly, version, channel or download address.'
}
$dest = Join-Path $root 'artifacts'
[void][IO.Directory]::CreateDirectory($dest)
$zipPath = Join-Path $dest 'latest.zip'
$stream = [IO.File]::Create($zipPath)
try {
    $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in @($dll, $manifestPath)) {
            $entry = $zip.CreateEntry([IO.Path]::GetFileName($file))
            $entry.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
            $write = $entry.Open()
            try {
                $read = [IO.File]::OpenRead((Resolve-Path -LiteralPath $file).Path)
                try { $read.CopyTo($write) } finally { $read.Dispose() }
            } finally { $write.Dispose() }
        }
    } finally { $zip.Dispose() }
} finally { $stream.Dispose() }
$archive = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    if ($archive.Entries.Count -ne 2) { throw 'Extra package files.' }
    foreach ($file in @($dll, $manifestPath)) {
        $stream = $archive.GetEntry([IO.Path]::GetFileName($file)).Open()
        try { $actual = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
        if ($actual -cne (Get-FileHash -LiteralPath $file).Hash) { throw "Bad package entry $file" }
    }
} finally { $archive.Dispose() }
$report = [ordered]@{
    InternalName = $id
    AssemblyVersion = $version
    SourceCommit = $env:GITHUB_SHA
    Dalamud = $hostVersion.ToString()
    DllSha256 = (Get-FileHash -LiteralPath $dll).Hash
    ZipSha256 = (Get-FileHash -LiteralPath $zipPath).Hash
}
ConvertTo-Json -InputObject @($manifest) -Depth 20 | Set-Content -LiteralPath "$dest/build-manifest.json" -Encoding utf8NoBOM
$report | ConvertTo-Json | Set-Content -LiteralPath "$dest/validation-report.json" -Encoding utf8NoBOM
Write-Output "Validated $id $version, DLL $($report.DllSha256)"
