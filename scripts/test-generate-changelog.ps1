#Requires -Version 7.0
<#
.SYNOPSIS
Dry run of generate-changelog.ps1 on a throw-away git repository (nothing of the real repo is read or changed).

.DESCRIPTION
Builds a temp repo with tags v1.0.9, v1.0.10, v1.0.11 and v1.0.12 (created in that order, so a string sort would get the
order wrong) and commits of every shape the generator must handle: feat with scope, fix without scope, perf, docs / test /
refactor / chore (dropped), a merge commit (skipped), a `feat!:` commit, a `Release-note:` trailer, a release with no kept
commit, an untagged commit and a non-version tag. Runs the generator and asserts the JSON. Exits 1 with the failed checks.

.EXAMPLE
pwsh ./scripts/test-generate-changelog.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$generator = Join-Path $PSScriptRoot 'generate-changelog.ps1'
$sandbox = Join-Path ([IO.Path]::GetTempPath()) ("dbExplorer-changelog-test-" + [guid]::NewGuid().ToString('N').Substring(0, 12))

$script:Failures = New-Object System.Collections.Generic.List[string]
$script:Passed = 0

function Assert-That {
    param([bool]$Condition, [string]$Message)
    if ($Condition) { $script:Passed++; Write-Host "  ok    $Message" -ForegroundColor DarkGreen }
    else { $script:Failures.Add($Message); Write-Host "  FAIL  $Message" -ForegroundColor Red }
}

function Write-Scenario { param([string]$Title) Write-Host "`n== $Title" -ForegroundColor Cyan }

function Invoke-TestGit {
    param([string]$Repo, [string[]]$Arguments)
    $out = & git -C $Repo -c commit.gpgsign=false -c tag.gpgsign=false -c core.autocrlf=false @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed: $out" }
}

function New-TestRepo {
    param([string]$Name)
    $repo = Join-Path $sandbox $Name
    New-Item -ItemType Directory -Path $repo -Force | Out-Null
    Invoke-TestGit $repo @('init', '-q', '-b', 'main')
    return $repo
}

# Empty commits are enough: the generator only reads messages and dates.
function Add-TestCommit {
    param([string]$Repo, [string]$Date, [string]$Subject, [string]$Body = '')
    $env:GIT_AUTHOR_DATE = "${Date}T12:00:00+0000"; $env:GIT_COMMITTER_DATE = $env:GIT_AUTHOR_DATE
    $a = @('commit', '-q', '--allow-empty', '-m', $Subject)
    if ($Body) { $a += @('-m', $Body) }
    Invoke-TestGit $Repo $a
}

function Add-TestTag { param([string]$Repo, [string]$Tag) Invoke-TestGit $Repo @('tag', $Tag) }

function Invoke-Generator {
    param([string]$Repo, [string]$Out)
    $o = & pwsh -NoProfile -File $generator -Repo $Repo -OutFile $Out 2>&1 | ForEach-Object { "$_" }
    [pscustomobject]@{ Code = $LASTEXITCODE; Out = ($o -join "`n") }
}

# System.Text.Json instead of ConvertFrom-Json: the latter turns "2026-01-05" into a DateTime.
function ConvertFrom-JsonElement {
    param([System.Text.Json.JsonElement]$Element)
    switch ($Element.ValueKind) {
        'Object' { $h = [ordered]@{}; foreach ($p in $Element.EnumerateObject()) { $h[$p.Name] = ConvertFrom-JsonElement $p.Value }; return $h }
        'Array' { $l = New-Object System.Collections.Generic.List[object]; foreach ($i in $Element.EnumerateArray()) { $l.Add((ConvertFrom-JsonElement $i)) }; return , $l.ToArray() }
        'String' { return $Element.GetString() }
        'Null' { return $null }
        default { return $Element.GetRawText() }
    }
}

function Read-Changelog {
    param([string]$Path)
    $doc = [System.Text.Json.JsonDocument]::Parse([IO.File]::ReadAllText($Path))
    try { return , (ConvertFrom-JsonElement $doc.RootElement) } finally { $doc.Dispose() }
}

$savedEnv = @{}
foreach ($k in 'GIT_AUTHOR_NAME', 'GIT_AUTHOR_EMAIL', 'GIT_COMMITTER_NAME', 'GIT_COMMITTER_EMAIL', 'GIT_AUTHOR_DATE', 'GIT_COMMITTER_DATE') {
    $savedEnv[$k] = [Environment]::GetEnvironmentVariable($k)
}
$env:GIT_AUTHOR_NAME = 'Test'; $env:GIT_COMMITTER_NAME = 'Test'
$env:GIT_AUTHOR_EMAIL = 'test@example.invalid'; $env:GIT_COMMITTER_EMAIL = 'test@example.invalid'

try {
    New-Item -ItemType Directory -Path $sandbox -Force | Out-Null
    Write-Host "generate-changelog.ps1 dry run, sandbox: $sandbox"

    # --- the main repo ----------------------------------------------------------------------------------------------
    $repo = New-TestRepo 'main'
    Add-TestCommit $repo '2026-01-05' 'feat(editor): add quick open'
    Add-TestCommit $repo '2026-01-05' 'fix: crash on an empty grid'
    Add-TestTag $repo 'v1.0.9'

    Add-TestCommit $repo '2026-01-10' 'perf(grid): faster scrolling'
    Add-TestCommit $repo '2026-01-10' 'docs: update the readme'
    Add-TestCommit $repo '2026-01-10' 'test(core): add a parser test'
    Add-TestCommit $repo '2026-01-10' 'refactor(core): tidy the splitter'
    Invoke-TestGit $repo @('checkout', '-q', '-b', 'topic')
    Add-TestCommit $repo '2026-01-10' 'fix(sql): handle nulls in the filter'
    Invoke-TestGit $repo @('checkout', '-q', 'main')
    Add-TestCommit $repo '2026-01-10' 'chore: bump a package'
    # The merge subject is a valid feat on purpose: only --no-merges keeps it out.
    $env:GIT_AUTHOR_DATE = '2026-01-10T13:00:00+0000'; $env:GIT_COMMITTER_DATE = $env:GIT_AUTHOR_DATE
    Invoke-TestGit $repo @('merge', '-q', '--no-ff', '-m', 'feat: this merge commit must be skipped', 'topic')
    Add-TestTag $repo 'v1.0.10'

    Add-TestCommit $repo '2026-02-01' 'feat(ui)!: new theme engine'
    Add-TestCommit $repo '2026-02-01' 'feat(plan): rework the node painter' "Longer explanation of the change.`n`nRelease-note: you can now read plans in colour`nCo-Authored-By: Someone <a@b.invalid>"
    Add-TestCommit $repo '2026-02-01' 'fix(grid): lower case start of a sentence'
    Add-TestCommit $repo '2026-02-01' 'feat(): empty scope is no scope'
    Add-TestTag $repo 'v1.0.11'
    Add-TestTag $repo 'vnext'   # not a version: ignored

    Add-TestCommit $repo '2026-03-01' 'docs: only documentation in this release'
    Add-TestTag $repo 'v1.0.12'

    Add-TestCommit $repo '2026-03-05' 'feat: unreleased, no tag yet'

    Write-Scenario 'Main repo'
    $out = Join-Path $sandbox 'sub/dir/changelog.json'   # the folder does not exist yet
    $r = Invoke-Generator $repo $out
    Assert-That ($r.Code -eq 0) "generator exits 0 (got $($r.Code)) $($r.Out)"
    Assert-That (Test-Path -LiteralPath $out) 'the output file (and its folder) was created'
    if (-not (Test-Path -LiteralPath $out)) { throw "The generator wrote nothing, the other checks cannot run. Its output: $($r.Out)" }

    $bytes = [IO.File]::ReadAllBytes($out)
    $text = [Text.Encoding]::UTF8.GetString($bytes)
    Assert-That (-not ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)) 'UTF-8 without BOM'
    Assert-That (-not $text.Contains("`r") -and $text.EndsWith("`n")) 'LF line endings, final newline'
    Assert-That ($text.Contains("`n  ")) 'indented JSON'

    $log = Read-Changelog $out
    Assert-That ($log.Count -eq 4) "four releases (got $($log.Count))"
    $versions = @($log | ForEach-Object { $_['version'] })
    Assert-That (($versions -join ',') -eq '1.0.12,1.0.11,1.0.10,1.0.9') "newest first in SemVer order, 1.0.10 after 1.0.9 ($($versions -join ','))"

    $r12, $r11, $r10, $r9 = $log
    Assert-That ($r12['date'] -eq '2026-03-01' -and $r11['date'] -eq '2026-02-01' -and $r10['date'] -eq '2026-01-10' -and $r9['date'] -eq '2026-01-05') 'dates are the tag commit dates (yyyy-MM-dd)'

    # 1.0.9: first tag, every commit up to it.
    Assert-That ($r9['entries'].Count -eq 2) "1.0.9 has 2 entries (got $($r9['entries'].Count))"
    $e = @($r9['entries'] | Where-Object { $_['kind'] -eq 'feat' })[0]
    Assert-That ($e['scope'] -eq 'editor' -and $e['text'] -eq 'Add quick open') "feat with scope: scope=editor, prefix stripped, capitalised ($($e['text']))"
    $e = @($r9['entries'] | Where-Object { $_['kind'] -eq 'fix' })[0]
    Assert-That ($null -eq $e['scope'] -and $e['text'] -eq 'Crash on an empty grid') "fix without scope: scope is null ($($e['text']))"

    # 1.0.10: perf + the branch fix kept; docs / test / refactor / chore dropped; merge skipped.
    $kinds10 = @($r10['entries'] | ForEach-Object { $_['kind'] } | Sort-Object)
    Assert-That (($kinds10 -join ',') -eq 'fix,perf') "1.0.10 keeps only fix and perf, drops docs/test/refactor/chore and the merge (got $($kinds10 -join ','))"
    $e = @($r10['entries'] | Where-Object { $_['kind'] -eq 'perf' })[0]
    Assert-That ($e['scope'] -eq 'grid' -and $e['text'] -eq 'Faster scrolling') "perf entry ($($e['text']))"
    $e = @($r10['entries'] | Where-Object { $_['kind'] -eq 'fix' })[0]
    Assert-That ($e['scope'] -eq 'sql' -and $e['text'] -eq 'Handle nulls in the filter') 'a commit made on a merged branch is kept'
    Assert-That (-not ($text -match 'merge commit must be skipped')) 'the merge commit text is nowhere in the output'

    # 1.0.11: feat!, trailer, lower-case start, empty scope.
    Assert-That ($r11['entries'].Count -eq 4) "1.0.11 has 4 entries (got $($r11['entries'].Count))"
    $e = @($r11['entries'] | Where-Object { $_['text'] -eq 'New theme engine' })[0]
    Assert-That ($null -ne $e -and $e['kind'] -eq 'feat' -and $e['scope'] -eq 'ui') 'feat!: with scope is kept as feat, "!" dropped'
    $e = @($r11['entries'] | Where-Object { $_['scope'] -eq 'plan' })[0]
    Assert-That ($null -ne $e -and $e['text'] -eq 'You can now read plans in colour') "Release-note trailer replaces the subject, capitalised ($($e['text']))"
    $e = @($r11['entries'] | Where-Object { $_['scope'] -eq 'grid' })[0]
    Assert-That ($null -ne $e -and $e['text'] -eq 'Lower case start of a sentence') 'first letter capitalised'
    $e = @($r11['entries'] | Where-Object { $_['text'] -eq 'Empty scope is no scope' })[0]
    Assert-That ($null -ne $e -and $null -eq $e['scope']) 'feat(): an empty scope becomes null'
    Assert-That (-not ($text -match 'rework the node painter')) 'the trailer subject is not output when a trailer exists'

    # 1.0.12: listed, but nothing kept.
    Assert-That ($r12['entries'] -is [array] -and $r12['entries'].Count -eq 0) 'a release without kept commit is listed with an empty entries array'
    Assert-That ($text -match '"entries":\s*\[\]') 'the empty entries array is written as []'

    Assert-That (-not ($text -match 'unreleased') -and -not ($text -match 'vnext')) 'an untagged commit and a non-version tag are ignored'

    # --- one release only: still an array ---------------------------------------------------------------------------
    Write-Scenario 'Single release'
    $repo1 = New-TestRepo 'single'
    Add-TestCommit $repo1 '2026-04-01' 'feat(core): the only one'
    Add-TestTag $repo1 'v2.0.0'
    $out1 = Join-Path $sandbox 'single.json'
    $r = Invoke-Generator $repo1 $out1
    $log1 = Read-Changelog $out1
    Assert-That ($r.Code -eq 0 -and $log1.Count -eq 1 -and $log1[0]['version'] -eq '2.0.0' -and $log1[0]['entries'].Count -eq 1) 'one tag gives a one-item JSON array'

    # --- no tag at all ------------------------------------------------------------------------------------------------
    Write-Scenario 'No tag'
    $repo0 = New-TestRepo 'untagged'
    Add-TestCommit $repo0 '2026-04-01' 'feat: nothing is released yet'
    $out0 = Join-Path $sandbox 'none.json'
    $r = Invoke-Generator $repo0 $out0
    Assert-That ($r.Code -eq 0 -and (Test-Path -LiteralPath $out0) -and ([IO.File]::ReadAllText($out0).Trim() -eq '[]')) 'no tag gives an empty JSON array'

    # --- not a repository ---------------------------------------------------------------------------------------------
    Write-Scenario 'Not a repository'
    $notRepo = Join-Path $sandbox 'plain'
    New-Item -ItemType Directory -Path $notRepo | Out-Null
    $r = Invoke-Generator $notRepo (Join-Path $sandbox 'never.json')
    Assert-That ($r.Code -ne 0 -and -not (Test-Path -LiteralPath (Join-Path $sandbox 'never.json'))) 'a folder that is not a git repository fails and writes nothing'
}
finally {
    foreach ($k in $savedEnv.Keys) { [Environment]::SetEnvironmentVariable($k, $savedEnv[$k]) }
    # Git object files are read-only on Windows: -Force is needed.
    if (Test-Path -LiteralPath $sandbox) { Remove-Item -LiteralPath $sandbox -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Host ''
if ($script:Failures.Count -eq 0) {
    Write-Host "ALL $($script:Passed) CHECKS PASSED" -ForegroundColor Green
    exit 0
}
Write-Host "$($script:Failures.Count) FAILED, $($script:Passed) passed:" -ForegroundColor Red
$script:Failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
exit 1
