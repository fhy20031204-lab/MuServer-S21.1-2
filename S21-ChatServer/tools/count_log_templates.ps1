<#
.SYNOPSIS
    Counts the main-LOG surfaces of S21-ChatServer by line template and by family.

.DESCRIPTION
    Report C8 §1.4 / §五 step 7: the汇账 used to say "58 self-made main-LOG lines", a
    number nobody could reproduce because there was neither a list nor a baseline. This
    script replaces that number with a reproducible count and a machine-readable ledger.

    It scans S21-ChatServer/src/*.cs for every main-LOG write (log.Info / log.Warn /
    log.Packet / log.Chat, the registry's events.Info / events.Warn seams, and the
    MessageLog writes) and reports:

      * per-file call-site counts (one line of code = one call site),
      * the deduplicated line-template count per family (the first "[Tag]" of the
        interpolated literal, or "(no-tag)" when the line starts with free text),
      * the packet-surface share, which is NOT a main-LOG line at all.

    Families are the grep keys an operator actually uses, so a future round can diff
    family-by-family instead of arguing about a single number.

.EXAMPLE
    pwsh -File S21-ChatServer/tools/count_log_templates.ps1
    pwsh -File S21-ChatServer/tools/count_log_templates.ps1 -Json
#>
[CmdletBinding()]
param(
    [string]$SourceDirectory = (Join-Path $PSScriptRoot '..\src'),
    [switch]$Json
)

$ErrorActionPreference = 'Stop'
$resolved = (Resolve-Path -LiteralPath $SourceDirectory).Path
$files = Get-ChildItem -LiteralPath $resolved -Filter '*.cs' -File | Sort-Object Name

# A call site is one line that opens a log call. Templates are the leading literal of
# that call, so the same wording used twice (info + warn) is one template, not two.
$callPattern = '(?<call>\b(?:log|events)\.(?<level>Info|Warn|Packet|Chat)\s*\(|\b_messages\.WriteChat\s*\()'
$literalPattern = '"(?<text>(?:[^"\\]|\\.)*)"'

$rows = foreach ($file in $files) {
    $lineNumber = 0
    foreach ($line in [System.IO.File]::ReadAllLines($file.FullName)) {
        $lineNumber++
        $match = [regex]::Match($line, $callPattern)
        if (-not $match.Success) { continue }

        $level = if ($match.Groups['level'].Success) { $match.Groups['level'].Value } else { 'Chat' }
        $literal = [regex]::Match($line.Substring($match.Index), $literalPattern)
        $text = if ($literal.Success) { $literal.Groups['text'].Value } else { '(expression)' }
        $tag = [regex]::Match($text, '^\s*(\[[^\]]{1,40}\])')
        $family = if ($tag.Success) { $tag.Groups[1].Value } else { '(no-tag)' }

        [pscustomobject]@{
            File     = $file.Name
            Line     = $lineNumber
            Level    = $level
            Surface  = if ($level -eq 'Packet') { 'PACKET_LOG' } elseif ($level -eq 'Chat') { 'MESSAGE_LOG' } else { 'LOG' }
            Family   = $family
            Template = $text
        }
    }
}

$summary = [pscustomobject]@{
    sourceDirectory      = $resolved
    fileCount            = $files.Count
    callSites            = $rows.Count
    mainLogCallSites     = ($rows | Where-Object Surface -eq 'LOG').Count
    packetLogCallSites   = ($rows | Where-Object Surface -eq 'PACKET_LOG').Count
    messageLogCallSites  = ($rows | Where-Object Surface -eq 'MESSAGE_LOG').Count
    mainLogTemplates     = ($rows | Where-Object Surface -eq 'LOG' |
        Select-Object -ExpandProperty Template -Unique).Count
    mainLogFamilies      = ($rows | Where-Object Surface -eq 'LOG' |
        Select-Object -ExpandProperty Family -Unique).Count
}

$familyTable = $rows | Where-Object Surface -eq 'LOG' |
    Group-Object Family |
    Sort-Object Count -Descending |
    Select-Object @{n = 'Family'; e = { $_.Name } },
                  @{n = 'CallSites'; e = { $_.Count } },
                  @{n = 'Templates'; e = { ($_.Group | Select-Object -ExpandProperty Template -Unique).Count } }

$fileTable = $rows | Where-Object Surface -eq 'LOG' |
    Group-Object File |
    Sort-Object Count -Descending |
    Select-Object @{n = 'File'; e = { $_.Name } }, @{n = 'CallSites'; e = { $_.Count } }

if ($Json) {
    [pscustomobject]@{
        summary = $summary
        families = $familyTable
        files    = $fileTable
    } | ConvertTo-Json -Depth 5
    return
}

'== S21-ChatServer main-LOG surface =='
$summary | Format-List
'== families (main LOG only) =='
$familyTable | Format-Table -AutoSize
'== call sites per file (main LOG only) =='
$fileTable | Format-Table -AutoSize
