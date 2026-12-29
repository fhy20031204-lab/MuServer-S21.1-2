param(
    [Parameter(Mandatory=$true)][string]$Orig,
    [Parameter(Mandatory=$true)][string]$Rew,
    [string]$OutCsv = ""
)
$ErrorActionPreference = 'Stop'
$o = Get-Content -Raw -LiteralPath $Orig | ConvertFrom-Json
$r = Get-Content -Raw -LiteralPath $Rew  | ConvertFrom-Json

$op = $o.Packets
$rp = $r.Packets
$oKeys = @($op.PSObject.Properties.Name)
$rKeys = @($rp.PSObject.Properties.Name)
$all = @($oKeys + $rKeys | Sort-Object -Unique)

function Get-ByteDiffs([string]$a, [string]$b) {
    $ba = if ($a) { [byte[]]::new($a.Length/2) } else { [byte[]]::new(0) }
    if ($a) { for ($i=0; $i -lt $ba.Length; $i++) { $ba[$i] = [Convert]::ToByte($a.Substring($i*2,2),16) } }
    $bb = if ($b) { [byte[]]::new($b.Length/2) } else { [byte[]]::new(0) }
    if ($b) { for ($i=0; $i -lt $bb.Length; $i++) { $bb[$i] = [Convert]::ToByte($b.Substring($i*2,2),16) } }
    $n = [Math]::Max($ba.Length, $bb.Length)
    $diffs = @()
    for ($i=0; $i -lt $n; $i++) {
        $x = if ($i -lt $ba.Length) { $ba[$i] } else { -1 }
        $y = if ($i -lt $bb.Length) { $bb[$i] } else { -1 }
        if ($x -ne $y) { $diffs += [pscustomobject]@{ Off = $i; Orig = $x; Rew = $y } }
    }
    ,$diffs
}

$rows = @()
foreach ($k in $all) {
    $ov = $op.$k
    $rv = $rp.$k
    if ($null -eq $ov) { $rows += [pscustomobject]@{ Key=$k; Status='ONLY_IN_REWRITE'; OrigLen=$null; RewLen=$rv.Length; OrigHead=$null; RewHead=$rv.HeadCode; Diffs=-1; Ranges=''; Sample='' }; continue }
    if ($null -eq $rv) { $rows += [pscustomobject]@{ Key=$k; Status='ONLY_IN_ORIGINAL'; OrigLen=$ov.Length; RewLen=$null; OrigHead=$ov.HeadCode; RewHead=$null; Diffs=-1; Ranges=''; Sample='' }; continue }
    $d = Get-ByteDiffs $ov.BytesHex $rv.BytesHex
    $ranges = ''
    if ($d.Count -gt 0) {
        $groups = @()
        $start = $d[0].Off; $prev = $d[0].Off
        for ($i=1; $i -lt $d.Count; $i++) {
            if ($d[$i].Off -ne $prev + 1) { $groups += "$start..$prev"; $start = $d[$i].Off }
            $prev = $d[$i].Off
        }
        $groups += "$start..$prev"
        $ranges = ($groups -join ',')
    }
    $sampleParts = @()
    foreach ($item in ($d | Select-Object -First 12)) {
        $ox = '-'; if ($item.Orig -ge 0) { $ox = $item.Orig.ToString('X2') }
        $rx = '-'; if ($item.Rew  -ge 0) { $rx = $item.Rew.ToString('X2') }
        $sampleParts += ("{0}:{1}->{2}" -f $item.Off, $ox, $rx)
    }
    $sample = $sampleParts -join ' '
    $status = 'IDENTICAL'
    if ($ov.Length -ne $rv.Length) { $status = 'LENGTH_DIFF' }
    elseif ($d.Count -gt 0) { $status = 'BYTE_DIFF' }
    elseif ($ov.HeadCode -ne $rv.HeadCode) { $status = 'HEAD_DIFF' }
    $rows += [pscustomobject]@{ Key=$k; Status=$status; OrigLen=$ov.Length; RewLen=$rv.Length; OrigHead=$ov.HeadCode; RewHead=$rv.HeadCode; Diffs=$d.Count; Ranges=$ranges; Sample=$sample }
}

$rows | Sort-Object Key | Format-Table -AutoSize -Wrap | Out-String -Width 300
Write-Host ""
Write-Host ("SUMMARY: keys orig={0} rewrite={1} union={2} identical={3} diff={4} onlyOrig={5} onlyRew={6}" -f $oKeys.Count, $rKeys.Count, $all.Count,
    (@($rows | Where-Object Status -eq 'IDENTICAL').Count),
    (@($rows | Where-Object { $_.Status -ne 'IDENTICAL' }).Count),
    (@($rows | Where-Object Status -eq 'ONLY_IN_ORIGINAL').Count),
    (@($rows | Where-Object Status -eq 'ONLY_IN_REWRITE').Count))
Write-Host ("PROBE STATE: orig state={0} success={1} ; rewrite state={2} success={3}" -f $o.State, $o.Success, $r.State, $r.Success)
Write-Host ("VARIANT: orig={0} rewrite={1}" -f $o.SelectedAuthenticationVariant, $r.SelectedAuthenticationVariant)
if ($OutCsv) { $rows | Sort-Object Key | Export-Csv -NoTypeInformation -Encoding UTF8 -LiteralPath $OutCsv }
