# Repoint the client-facing GameServer portproxy hop at the wire-capture proxy.
#   repoint : <listen>:55901 -> 127.0.0.1:55999   (proxy forwards to the original)
#   revert  : <listen>:55901 -> 127.0.0.1:55901   (original topology)
# Needs an elevated PowerShell. Writes an ASCII/UTF8 log so a non-elevated shell can verify.
param(
    [Parameter(Mandatory = $true)][ValidateSet('repoint', 'revert')]$Action,
    [string]$ListenAddress = '192.168.200.100',
    [int]$ListenPort = 55901,
    [int]$ProxyPort = 55999,
    [string]$OutFile = 'gs_portproxy_out.txt'
)

$netsh = 'C:\Windows\System32\netsh.exe'
$targetPort = if ($Action -eq 'repoint') { $ProxyPort } else { $ListenPort }

$log = @()
$ident = [Security.Principal.WindowsIdentity]::GetCurrent()
$log += 'IsAdmin=' + ([Security.Principal.WindowsPrincipal]$ident).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
$log += 'before:'
$log += (& $netsh interface portproxy show all 2>&1 | Out-String) -split "\r?\n"

& $netsh interface portproxy delete v4tov4 listenaddress=$ListenAddress listenport=$ListenPort 2>&1 |
    ForEach-Object { $log += 'delete -> ' + $_ }
& $netsh interface portproxy add v4tov4 listenaddress=$ListenAddress listenport=$ListenPort `
    connectaddress=127.0.0.1 connectport=$targetPort 2>&1 |
    ForEach-Object { $log += 'add -> ' + $_ }

$log += 'after:'
$log += (& $netsh interface portproxy show all 2>&1 | Out-String) -split "\r?\n"
Set-Content -Path $OutFile -Value $log -Encoding UTF8
$log | ForEach-Object { Write-Output $_ }
