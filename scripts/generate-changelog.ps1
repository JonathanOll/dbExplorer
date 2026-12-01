#Requires -Version 7.0
<#
.SYNOPSIS
Builds the "What's new" changelog (changelog.json) from the git tags and Conventional Commits of a repository.

.DESCRIPTION
For every tag v<SemVer>, in version order (SemVer compare: 1.0.9 < 1.0.10), collects the commits of previousTag..tag (the
first tag: every commit up to it), skips merge commits and keeps the types feat, fix and perf (scope and "!" allowed). The
entry text is the `Release-note:` trailer of the commit body when there is one, else the subject without its `type(scope): `
prefix; the first letter is capitalised. A release with no kept commit is still listed, with an empty entries array.

The result is a JSON array, newest release first (UTF-8 without BOM, LF, indented):
[ { "version": "1.0.48", "date": "2026-12-01", "entries": [ { "kind": "feat", "scope": "editor", "text": "..." } ] } ]
"date" is the tag's commit date (yyyy-MM-dd), "scope" is null when the commit has none.

The repository needs its full history and all its tags (CI: actions/checkout with fetch-depth: 0). A shallow clone only
gets a warning, because the output would silently miss releases.

.PARAMETER OutFile
Where the JSON is written. A relative path is resolved against -Repo.

.PARAMETER Repo
The git repository to read (default: the current directory).

.EXAMPLE
pwsh ./scripts/generate-changelog.ps1
pwsh ./scripts/generate-changelog.ps1 -OutFile $env:TEMP/changelog.json
#>
[CmdletBinding()]
param(
    [string]$OutFile = 'src/DbExplorer.App/Updates/changelog.json',
    [string]$Repo = '.'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Repo)
if (-not (Test-Path -LiteralPath $repoPath -PathType Container)) { throw "Repository folder not found: $repoPath" }

# git writes UTF-8 (i18n.logOutputEncoding below): decode it as such whatever the console code page is.
$savedEncoding = [Console]::OutputEncoding
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

function Invoke-Git {
    param([string[]]$Arguments)
    $out = & git -C $repoPath -c i18n.logOutputEncoding=UTF-8 @Arguments
    if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed (exit $LASTEXITCODE)" }
    # One string, not lines: the commit records below contain line breaks.
    return ($out -join "`n")
}

# Orders two SemVer objects (Major/Minor/Patch/Pre). A release outranks its own pre-releases.
function Compare-SemVerParts {
    param($A, $B)
    foreach ($k in 'Major', 'Minor', 'Patch') {
        if ($A.$k -ne $B.$k) { return [Math]::Sign($A.$k.CompareTo($B.$k)) }
    }
    if ($A.Pre -eq $B.Pre) { return 0 }
    if ($A.Pre -eq '') { return 1 }
    if ($B.Pre -eq '') { return -1 }
    $x = $A.Pre.Split('.'); $y = $B.Pre.Split('.')
    for ($i = 0; $i -lt [Math]::Min($x.Count, $y.Count); $i++) {
        $xn = $x[$i] -match '^\d+$'; $yn = $y[$i] -match '^\d+$'
        if ($xn -and $yn) {
            $c = [bigint]::Parse($x[$i]).CompareTo([bigint]::Parse($y[$i]))
            if ($c -ne 0) { return [Math]::Sign($c) }
        }
        elseif ($xn) { return -1 }
        elseif ($yn) { return 1 }
        else {
            $c = [string]::CompareOrdinal($x[$i], $y[$i])
            if ($c -ne 0) { return [Math]::Sign($c) }
        }
    }
    return [Math]::Sign($x.Count.CompareTo($y.Count))
}

try {
    if ((Invoke-Git @('rev-parse', '--is-shallow-repository')).Trim() -eq 'true') {
        Write-Warning 'The repository is a shallow clone: the changelog will miss releases. Fetch the full history and the tags.'
    }

    # Only tags shaped like v<major>.<minor>.<patch>[-pre][+build] are releases.
    $releases = New-Object 'System.Collections.Generic.List[object]'
    foreach ($tag in (Invoke-Git @('tag', '--list', 'v*')).Split("`n", [StringSplitOptions]::RemoveEmptyEntries)) {
        $m = [regex]::Match($tag.Trim(), '^v(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$')
        if (-not $m.Success) { continue }
        $releases.Add([pscustomobject]@{
                Tag = $tag.Trim(); Major = [bigint]::Parse($m.Groups[1].Value); Minor = [bigint]::Parse($m.Groups[2].Value)
                Patch = [bigint]::Parse($m.Groups[3].Value); Pre = $m.Groups[4].Value
                Version = ($tag.Trim().Substring(1) -replace '\+.*$', '')
            })
    }
    $releases.Sort([Comparison[object]] { param($a, $b) Compare-SemVerParts $a $b })

    $typePattern = '^(?<kind>feat|fix|perf)(?:\((?<scope>[^)]*)\))?!?:\s*(?<text>\S.*)$'
    $result = New-Object 'System.Collections.Generic.List[object]'
    for ($i = 0; $i -lt $releases.Count; $i++) {
        $tag = $releases[$i].Tag
        $range = if ($i -eq 0) { $tag } else { "$($releases[$i - 1].Tag)..$tag" }
        # \x1e starts a commit, \x1f separates the subject from the body.
        $raw = Invoke-Git @('log', '--no-merges', '--format=%x1e%s%x1f%b', $range, '--')
        $entries = New-Object 'System.Collections.Generic.List[object]'
        foreach ($record in $raw.Split([char]0x1e, [StringSplitOptions]::RemoveEmptyEntries)) {
            $parts = $record.Split([char]0x1f, 2)
            $subject = $parts[0].Trim()
            $body = if ($parts.Count -gt 1) { $parts[1] } else { '' }

            $sm = [regex]::Match($subject, $typePattern, [Text.RegularExpressions.RegexOptions]::None)
            if (-not $sm.Success) { continue }

            $text = $sm.Groups['text'].Value.Trim()
            $note = [regex]::Match($body, '(?im)^Release-note:[ \t]*(\S.*)$')
            if ($note.Success) { $text = $note.Groups[1].Value.Trim() }
            $text = $text.Substring(0, 1).ToUpperInvariant() + $text.Substring(1)

            $scope = $sm.Groups['scope'].Value.Trim()
            $entries.Add([ordered]@{
                    kind = $sm.Groups['kind'].Value
                    scope = if ($scope -eq '') { $null } else { $scope }
                    text = $text
                })
        }
        $date = (Invoke-Git @('log', '-1', '--date=format:%Y-%m-%d', '--format=%cd', $tag, '--')).Trim()
        $result.Add([ordered]@{ version = $releases[$i].Version; date = $date; entries = $entries.ToArray() })
    }
    $result.Reverse()   # newest first

    # -InputObject keeps a one-release or empty list a JSON array.
    $json = ConvertTo-Json -InputObject $result.ToArray() -Depth 6
    $json = $json.Replace("`r`n", "`n").TrimEnd() + "`n"

    $outPath = if ([IO.Path]::IsPathRooted($OutFile)) { $OutFile } else { Join-Path $repoPath $OutFile }
    $dir = Split-Path -Parent $outPath
    if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    [IO.File]::WriteAllText($outPath, $json, (New-Object System.Text.UTF8Encoding($false)))

    $kept = ($result | ForEach-Object { $_.entries.Count } | Measure-Object -Sum).Sum
    Write-Host "Changelog: $($result.Count) release(s), $kept entr(ies) -> $outPath"
}
finally {
    [Console]::OutputEncoding = $savedEncoding
}
