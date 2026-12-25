[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$id = 'PlateStudio'
if ($env:GITHUB_REPOSITORY -cne "WayneXXDD/$id" -or $env:GITHUB_REF -cne 'refs/heads/main') { throw 'Only the source repository main branch may publish.' }
if (!$env:GH_TOKEN) { throw 'Missing workflow token.' }
$api = "https://api.github.com/repos/$env:GITHUB_REPOSITORY"
$headers = @{ Authorization = "Bearer $env:GH_TOKEN"; Accept = 'application/vnd.github+json' }
function Invoke-RepoApi([string]$verb, [string]$path, $payload = $null) {
    $request = @{ Method = $verb; Uri = "$api/$path"; Headers = $headers }
    if ($null -ne $payload) {
        $request.ContentType = 'application/json'
        $request.Body = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $payload -Depth 15 -Compress))
    }
    Invoke-RestMethod @request
}
$artifacts = Join-Path $env:GITHUB_WORKSPACE 'artifacts'
$report = Get-Content -Raw -LiteralPath "$artifacts/validation-report.json" | ConvertFrom-Json
$version = [version]$report.AssemblyVersion
if ($report.SourceCommit -cne $env:GITHUB_SHA -or $report.InternalName -cne $id -or
    (Get-FileHash -LiteralPath "$artifacts/latest.zip").Hash -cne $report.ZipSha256) { throw 'Package provenance check failed.' }
$ref = 'heads/plugin-repo'
$prior = $null
try { $prior = (Invoke-RepoApi GET "git/ref/$ref").object.sha } catch {
    if ([int]$_.Exception.Response.StatusCode -ne 404) { throw }
}
$parents = @()
$treeRequest = @{ tree = @() }
if ($prior) {
    $previous = Invoke-RepoApi GET "contents/validation-report.json?ref=$prior"
    $old = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($previous.content)) | ConvertFrom-Json
    if ($old.InternalName -cne $id -or $version -lt [version]$old.AssemblyVersion) { throw 'Identity mismatch or downgrade.' }
    if ($version -eq [version]$old.AssemblyVersion) {
        # Only allow the initial CI build to be replaced by the verified original feed binary.
        $restoreOriginal = $version -eq [version]'1.0.0.0' -and
            $old.DllSha256 -ceq 'D930FEFF8BD72981AC5DE0775E7345E91D1B15618FACB92EDBC3C70F666FBBCB' -and
            $report.DllSha256 -ceq 'B193D9101E9FC7D6B63EE41AF23BBE7301B8E9DD04746B18359BA8442EDEDB69'
        if (!$restoreOriginal -and $report.DllSha256 -cne $old.DllSha256) { throw 'Binary changed. Bump the project and manifest version.' }
        if ($report.ZipSha256 -ceq $old.ZipSha256) { Write-Output "Already published $id $version."; return }
    }
    $parents += $prior
    $treeRequest.base_tree = (Invoke-RepoApi GET "git/commits/$prior").tree.sha
}
foreach ($item in @('latest.zip','build-manifest.json','validation-report.json')) {
    $content = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $artifacts $item)))
    $sha = (Invoke-RepoApi POST 'git/blobs' @{ content=$content; encoding='base64' }).sha
    $paths = if ($item -ceq 'latest.zip') { @("plugins/$id/latest.zip","plugins/$id/$version.zip") } else { @($item) }
    foreach ($path in $paths) {
        $treeRequest.tree += @{ path=$path; mode='100644'; type='blob'; sha=$sha }
    }
}
$tree = Invoke-RepoApi POST 'git/trees' $treeRequest
$bot = @{ name='github-actions[bot]'; email='41898282+github-actions[bot]@users.noreply.github.com' }
$commit = Invoke-RepoApi POST 'git/commits' @{
    message="Publish $id $version from $env:GITHUB_SHA"
    tree=$tree.sha
    parents=$parents
    author=$bot
    committer=$bot
}
if ((Invoke-RepoApi GET 'git/ref/heads/main').object.sha -cne $env:GITHUB_SHA) { throw 'A newer source commit is pending.' }
if ($prior) {
    $null = Invoke-RepoApi PATCH "git/refs/$ref" @{ sha=$commit.sha; force=$false }
} else {
    $null = Invoke-RepoApi POST 'git/refs' @{ ref="refs/$ref"; sha=$commit.sha }
}
if ((Invoke-RepoApi GET "git/ref/$ref").object.sha -cne $commit.sha) { throw 'Published branch verification failed.' }
Write-Output "Published $id $version in $($commit.sha)."
