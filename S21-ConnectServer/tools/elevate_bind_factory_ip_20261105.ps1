# 2026-11-05 提权批：记录 MU 服务进程可执行路径 + 绑定 MUPAK 出厂 IP 192.168.200.100。
# 口径来源：跨服联动缺陷台账 2026-11-04 行①（部署接线项）；SkipAsSource=true 保证
# 本机默认出站源址仍为 192.168.1.x，仅令 192.168.200.100 本机可达。
$ErrorActionPreference = 'Continue'
$log = 'C:\Users\apple\AppData\Local\Temp\mu_elevate\out.txt'
Start-Transcript -Path $log -Force

Write-Output '== 1. MU 服务进程路径记录 =='
Get-CimInstance Win32_Process | Where-Object { $_.Name -match '^(ConnectServer|JoinServer|GameServer|GameServerCS|ChatServer|DataServer|EXDataServer|MuDevsLicEmulator)' } |
    ForEach-Object { Write-Output ("{0}`t{1}`t{2}" -f $_.ProcessId, $_.Name, $_.ExecutablePath) }

Write-Output '== 2. 绑定 192.168.200.100/24 到 以太网 3（SkipAsSource=true）=='
$existing = Get-NetIPAddress -IPAddress 192.168.200.100 -ErrorAction SilentlyContinue
if ($existing) {
    Write-Output 'already bound; skip add'
} else {
    netsh interface ipv4 add address name='以太网 3' address=192.168.200.100 mask=255.255.255.0 skipassource=true
}
Get-NetIPAddress -IPAddress 192.168.200.100 -ErrorAction SilentlyContinue | Format-List InterfaceAlias, IPAddress, PrefixLength, SkipAsSource, AddressState

Write-Output '== 3. 本机可达性自测（ping + TCP 路由）=='
ping -n 2 192.168.200.100

Stop-Transcript
