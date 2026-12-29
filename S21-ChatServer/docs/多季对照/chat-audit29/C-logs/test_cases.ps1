param([string]$Path)
$lines = Get-Content -LiteralPath $Path
$current = '<prologue>'
$rows = @()
for ($i = 0; $i -lt $lines.Count; $i++) {
    $line = $lines[$i]
    if ($line -match '^\s*(?:private\s+)?static\s+(?:async\s+)?(?:void|Task(<[^>]+>)?)\s+(Verify\w+)\s*\(') {
        $current = $Matches[2]
        $rows += [pscustomobject]@{ Method = $current; Line = ($i + 1); Kind = 'METHOD'; Text = $line.Trim() }
        continue
    }
    if ($line -match '(?<call>\b(?:Check|Assert|AssertQuiet|CheckEqual)\s*\()') {
        # gather the assertion identity: first string literal arg or the whole line trimmed
        $text = $line.Trim()
        $rows += [pscustomobject]@{ Method = $current; Line = ($i + 1); Kind = 'ASSERT'; Text = $text }
    }
}
$rows | Where-Object Kind -eq 'METHOD' | ForEach-Object {
    $m = $_.Method
    $asserts = @($rows | Where-Object { $_.Method -eq $m -and $_.Kind -eq 'ASSERT' })
    $startLine = $_.Line
    Write-Host ("### {0}  (line {1}, asserts={2})" -f $m, $startLine, $asserts.Count)
    foreach ($a in $asserts) {
        $t = $a.Text
        if ($t.Length -gt 150) { $t = $t.Substring(0, 150) + '…' }
        Write-Host ("    L{0}: {1}" -f $a.Line, $t)
    }
    Write-Host ''
}
