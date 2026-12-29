param(
  [Parameter(Mandatory=$true)][string]$Mupak,
  [Parameter(Mandatory=$true)][string]$EvDir
)
$ErrorActionPreference = 'Continue'
$dsDir = Join-Path $Mupak 'MUS2026\SERVER\DataServer'
New-Item -ItemType Directory -Force $EvDir | Out-Null
$logFile = Join-Path $dsDir 'LOG\2026-11-01.txt'
$connStr = 'Driver={SQL Server};Server=127.0.0.1,1433;Database=MuOnline;UID=sa;PWD=webzen@2'

function Snap([string]$tag) {
  $out = Join-Path $EvDir ("weekly_tables_{0}.txt" -f $tag)
  $sb = New-Object System.Text.StringBuilder
  try {
    $conn = New-Object System.Data.Odbc.OdbcConnection($connStr)
    $conn.Open()
    foreach ($t in @('MonsterSoulConverterWeeklyInfo','ImperialGuardianRenewalWeeklyInfo')) {
      [void]$sb.AppendLine("== $t ==")
      try {
        $cmd = $conn.CreateCommand()
        $cmd.CommandText = "SELECT WeeklyResetDate, MainAttribute FROM $t"
        if ($t -like 'MonsterSoul*') { $cmd.CommandText = "SELECT WeeklyResetDate, DATALENGTH(MonsterSoulLevel1) AS L1len, DATALENGTH(MonsterSoulLevel2) AS L2len, DATALENGTH(MonsterSoulLevel3) AS L3len, DATALENGTH(MonsterSoulLevel4) AS L4len, DATALENGTH(MonsterSoulLevel5) AS L5len FROM $t" }
        $r = $cmd.ExecuteReader()
        while ($r.Read()) {
          $vals = @()
          for ($i = 0; $i -lt $r.FieldCount; $i++) { $vals += ("{0}={1}" -f $r.GetName($i), $r.GetValue($i)) }
          [void]$sb.AppendLine(($vals -join ' | '))
        }
        $r.Close()
      } catch { [void]$sb.AppendLine("QUERY FAIL: $($_.Exception.Message)") }
    }
    $conn.Close()
  } catch { [void]$sb.AppendLine("CONN FAIL: $($_.Exception.Message)") }
  [System.IO.File]::WriteAllText($out, $sb.ToString())
  Write-Output ("[snap:{0}] -> {1}" -f $tag, (Split-Path $out -Leaf))
  Get-Content $out | ForEach-Object { Write-Output ("  " + $_) }
}

Write-Output "=== baseline ==="
$pre = Get-Process -Name DataServer -ErrorAction SilentlyContinue
Write-Output ("DataServer running: {0}" -f [bool]$pre)
$p55960 = Test-NetConnection -ComputerName 127.0.0.1 -Port 55960 -InformationLevel Quiet -WarningAction SilentlyContinue
Write-Output ("port 55960 listening: {0}" -f $p55960)
$preLogLen = 0
if (Test-Path $logFile) { $preLogLen = (Get-Item $logFile).Length }
Write-Output ("log offset before: {0}" -f $preLogLen)
$snapStart = Get-Date
Write-Output ("observation start: {0:yyyy-MM-dd HH:mm:ss.fff}" -f $snapStart)

Snap 'before'

$exe = Join-Path $dsDir 'DataServer.exe'
Start-Process -FilePath $exe -WorkingDirectory $dsDir
Start-Sleep -Seconds 3
$proc = Get-Process -Name DataServer -ErrorAction SilentlyContinue
if ($proc) {
  Write-Output ("DataServer started PID={0} startTime={1:yyyy-MM-dd HH:mm:ss.fff}" -f $proc.Id, $proc.StartTime)
} else {
  Write-Output "DataServer process NOT alive after 3s"
}

$deadline = (Get-Date).AddSeconds(90)
$portUp = $false
while ((Get-Date) -lt $deadline) {
  Start-Sleep -Seconds 5
  if (-not $portUp) {
    $portUp = Test-NetConnection -ComputerName 127.0.0.1 -Port 55960 -InformationLevel Quiet -WarningAction SilentlyContinue
    if ($portUp) {
      $t = Get-Date
      Write-Output ("port 55960 UP at {0:HH:mm:ss.fff} (T+{1}s)" -f $t, [int]($t - $snapStart).TotalSeconds)
    }
  }
  $cur = Get-Process -Name DataServer -ErrorAction SilentlyContinue
  if (-not $cur) { Write-Output "DataServer DIED during poll"; break }
}
Write-Output ("poll done at T+{0}s" -f [int]((Get-Date) - $snapStart).TotalSeconds)

Start-Sleep -Seconds 2
if (Test-Path $logFile) {
  $fs = New-Object System.IO.FileStream($logFile, 'Open', 'Read', 'ReadWrite')
  $fs.Seek($preLogLen, 'Begin') | Out-Null
  $sr = New-Object System.IO.StreamReader($fs)
  $newText = $sr.ReadToEnd()
  $sr.Close()
  [System.IO.File]::WriteAllText((Join-Path $EvDir 'ds_log_delta.txt'), $newText)
  Write-Output "=== new DS log lines ==="
  $newText -split "`r?`n" | Where-Object { $_ -ne '' } | ForEach-Object { Write-Output ("  " + $_) }
}

Snap 'after'

Write-Output "=== stopping DataServer ==="
$proc = Get-Process -Name DataServer -ErrorAction SilentlyContinue
if ($proc) {
  $proc | ForEach-Object { taskkill /F /PID $_.Id 2>&1 | Out-Null }
  Start-Sleep -Seconds 2
  Write-Output ("DataServer stopped (still running: {0})" -f [bool](Get-Process -Name DataServer -ErrorAction SilentlyContinue))
}
Write-Output "=== done ==="
