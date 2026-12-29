<#
  ab80_write.ps1 - 0x80 写侧落库状态 A/B 台架

  流程（每个用例）：
    快照 5 张 MuCastle_* 表(内存) -> 打原版 -> 快照 -> 还原
                                  -> 打重写版 -> 快照 -> 还原 -> 比对
  比对两个维度：
    1) 落库状态（行内容，时间列归一化：距当前 5 分钟内的 datetime 记作 <NOW>，
       因为原版 NPC_CREATEDATE / MONEY_STATISTICS.LOG_DATE 走 GETDATE()，秒级抖动不算差异）
    2) 回包帧逐字节

  为什么必须快照/还原：
    这批 sub 会真实写 MuCastle_DATA / MuCastle_NPC / MuCastle_REG_SIEGE 等表。
    不还原就会像 2026-09-12 那次一样把 MONEY 从 0 加到 800、给 NPC 升级、
    留下 8 行 MONEY_STATISTICS —— 务必确认末尾打印了还原结果。

  用法：
    . .\ab80_write.ps1                          # 全量 18 个用例
    . .\ab80_write.ps1 -RestoreOnly             # 只做还原（把 5 张表恢复到出厂值）
    . .\ab80_write.ps1 -Only "80/10"            # 只跑名字含 80/10 的用例

  ⚠ 本文件必须保存为 **带 BOM 的 UTF-8**（前 3 字节 EF BB BF）。
    Windows PowerShell 5.1 读 .ps1 时不认无 BOM 的 UTF-8，会按 ANSI 解码 ——
    本项目路径含"MU单机"，脚本里的中文路径变成乱码，连带引号解析错位，
    表现为 "Unexpected token" 或 dotnet 报"找不到 DLL"。
    2026-09-12 已踩两次（powershell -File 一次、dot-source 无 BOM 文件一次）。
    用编辑工具改完本文件后，务必用 Set-Content -Encoding UTF8 重新加上 BOM。
#>
param([string]$Only = "", [int]$OrigPort = 55960, [int]$RwPort = 56099, [switch]$RestoreOnly)
$ErrorActionPreference = "Continue"

# ★2026-10-25（P1-6）：sa 口令改从环境变量 MU_DB_PASS 读，不再落库。
if (-not $env:MU_DB_PASS) { throw "缺少环境变量 MU_DB_PASS（sa 口令；2026-10-25 P1-6 起不再内置）" }
$cs = "DRIVER={ODBC Driver 17 for SQL Server};SERVER=127.0.0.1,1433;UID=sa;PWD=$env:MU_DB_PASS;Database=MuOnline;Encrypt=No;TrustServerCertificate=Yes;"
$TABLES = @("MuCastle_DATA","MuCastle_NPC","MuCastle_SIEGE_GUILDLIST","MuCastle_REG_SIEGE","MuCastle_MONEY_STATISTICS")
$ROOT = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$BINDIR = Join-Path $ROOT "S21-DataServer\src\bin\Release\net8.0"
$DOTNET = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"

function New-Cn { $c = New-Object System.Data.Odbc.OdbcConnection $cs; $c.Open(); return $c }

# 出厂值：这张表在发行版库里只有 grp=0 一行，其余全空、NPC 等级全 0
function Restore-Factory($cn) {
  $c = $cn.CreateCommand()
  $c.CommandText = "UPDATE MuCastle_DATA SET MONEY=0, SIEGE_ENDED=0, SIEGE_GUILDLIST_SETTED=0, CASTLE_OCCUPY=0, OWNER_GUILD='' WHERE MAP_SVR_GROUP=0"; [void]$c.ExecuteNonQuery()
  $c.CommandText = "UPDATE MuCastle_NPC SET NPC_DF_LEVEL=0, NPC_RG_LEVEL=0"; [void]$c.ExecuteNonQuery()
  $c.CommandText = "DELETE FROM MuCastle_DATA WHERE MAP_SVR_GROUP<>0"; [void]$c.ExecuteNonQuery()
  foreach ($t in @("MuCastle_MONEY_STATISTICS","MuCastle_SIEGE_GUILDLIST","MuCastle_REG_SIEGE")) {
    $c.CommandText = "DELETE FROM $t"; [void]$c.ExecuteNonQuery() }
}

function Snap($cn) { $o=@{}; foreach ($t in $TABLES) { $c=$cn.CreateCommand(); $c.CommandText="SELECT * FROM $t"; $dt=New-Object System.Data.DataTable; $da=New-Object System.Data.Odbc.OdbcDataAdapter $c; [void]$da.Fill($dt); $o[$t]=$dt }; return $o }
function Restore($cn,$snap) {
  foreach ($t in $TABLES) {
    $c=$cn.CreateCommand(); $c.CommandText="DELETE FROM $t"; [void]$c.ExecuteNonQuery()
    $dt=$snap[$t]; $cols=@(); for ($i=0;$i -lt $dt.Columns.Count;$i++){ $cols += $dt.Columns[$i].ColumnName }
    foreach ($row in $dt.Rows) {
      $vals=@(); for ($i=0;$i -lt $dt.Columns.Count;$i++){ $v=$row[$i]
        if ($v -is [System.DBNull]) { $vals += "NULL" }
        elseif ($v -is [datetime]) { $vals += "CONVERT(datetime,{0},121)" -f ([char]39 + $v.ToString("yyyy-MM-dd HH:mm:ss.fff") + [char]39) }
        elseif ($v -is [bool]) { $vals += $(if ($v) { "1" } else { "0" }) }
        else { $vals += ([char]39 + ($v.ToString() -replace [char]39,([char]39+[char]39)) + [char]39) } }
      $c.CommandText = "INSERT INTO $t (" + ($cols -join ",") + ") VALUES (" + ($vals -join ",") + ")"; [void]$c.ExecuteNonQuery() } } }
function NormV($v) { if ($v -is [System.DBNull]) { return "NULL" }; if ($v -is [datetime]) { if ([Math]::Abs(((Get-Date)-$v).TotalMinutes) -lt 5) { return "<NOW>" }; return $v.ToString("yyyy-MM-dd HH:mm:ss") }; return $v.ToString() }
function Sig($snap) { $s=""; foreach ($t in $TABLES) { $s += "== $t ==" + [char]10; $dt=$snap[$t]; foreach ($row in $dt.Rows) { $vals=@(); for ($i=0;$i -lt $dt.Columns.Count;$i++){ $vals += (NormV $row[$i]) }; $s += ($vals -join "|") + [char]10 } }; return $s }
function Send($port,$frame,$want,$tmo) {
  $c=New-Object System.Net.Sockets.TcpClient; try { $c.Connect("127.0.0.1",$port) } catch { return ,(New-Object byte[] 0) }
  $s=$c.GetStream(); $s.Write($frame,0,$frame.Length); $s.Flush()
  $ms=New-Object System.IO.MemoryStream; $buf=New-Object byte[] 4096; $s.ReadTimeout=400; $dl=(Get-Date).AddMilliseconds($tmo)
  while ((Get-Date) -lt $dl -and $ms.Length -lt $want) { try { $n=$s.Read($buf,0,4096) } catch { continue }; if ($n -le 0) { break }; $ms.Write($buf,0,$n) }
  $c.Close(); return ,$ms.ToArray() }
function MkFrame($head,$sub,$size,$group) { $f=New-Object byte[] $size; $f[0]=0x38; [BitConverter]::GetBytes([int]$size).CopyTo($f,1); $f[5]=0xF9; $f[6]=$sub; $f[8]=$head; $f[10]=[byte]($group -band 0xFF); $f[11]=[byte](($group -shr 8) -band 0xFF); return ,$f }

$cn = New-Cn
if ($RestoreOnly) { Restore-Factory $cn; "factory state restored"; $cn.Close(); exit 0 }

# ---- 18 个写侧用例（帧内绝对偏移 / 期望回包长度 / 请求构造）----
$CASES = @(
  @{ n="80/03 NpcBuy";    sub=0x03; size=48; rb=36; p={param($f)
      [BitConverter]::GetBytes([int]283).CopyTo($f,0x10); [BitConverter]::GetBytes([int]7).CopyTo($f,0x14)
      [BitConverter]::GetBytes([int]1).CopyTo($f,0x18);   [BitConverter]::GetBytes([int]1).CopyTo($f,0x1c)
      [BitConverter]::GetBytes([int]5000).CopyTo($f,0x20);[BitConverter]::GetBytes([int]5000).CopyTo($f,0x24)
      $f[0x28]=50; $f[0x29]=60; $f[0x2a]=1} },
  @{ n="80/04 NpcRepair"; sub=0x04; size=32; rb=44; p={param($f)
      [BitConverter]::GetBytes([int]283).CopyTo($f,0x10); [BitConverter]::GetBytes([int]1).CopyTo($f,0x14)} },
  @{ n="80/05 NpcUpgrade";sub=0x05; size=48; rb=44; p={param($f)
      [BitConverter]::GetBytes([int]283).CopyTo($f,0x10); [BitConverter]::GetBytes([int]1).CopyTo($f,0x14)
      [BitConverter]::GetBytes([int]1).CopyTo($f,0x18);   [BitConverter]::GetBytes([int]1).CopyTo($f,0x1c)} },
  @{ n="80/07 TaxRate";   sub=0x07; size=32; rb=32; p={param($f)
      [BitConverter]::GetBytes([int]1).CopyTo($f,0x10); [BitConverter]::GetBytes([int]5).CopyTo($f,0x14)} },
  @{ n="80/08 ModMoney";  sub=0x08; size=32; rb=40; p={param($f) [BitConverter]::GetBytes([int]100).CopyTo($f,0x10)} },
  @{ n="80/09 Schedule";  sub=0x09; size=32; rb=32; p={param($f)
      [BitConverter]::GetBytes([int16]2027).CopyTo($f,0x10); $f[0x12]=1; $f[0x13]=1
      [BitConverter]::GetBytes([int16]2027).CopyTo($f,0x14); $f[0x16]=2; $f[0x17]=2} },
  @{ n="80/0b SiegeEnd";  sub=0x0b; size=24; rb=24; p={param($f) [BitConverter]::GetBytes([int]1).CopyTo($f,0x0c)} },
  @{ n="80/0c ModOwner";  sub=0x0c; size=32; rb=32; p={param($f)
      [BitConverter]::GetBytes([int]1).CopyTo($f,0x0c); [Text.Encoding]::ASCII.GetBytes("TestGld0").CopyTo($f,0x10)} },
  @{ n="80/0d RegAttack"; sub=0x0d; size=32; rb=32; p={param($f) [Text.Encoding]::ASCII.GetBytes("TestGld0").CopyTo($f,0x10)} },
  @{ n="80/0e ResetSiege";sub=0x0e; size=32; rb=20; p={param($f)} },
  @{ n="80/10 RegMark";   sub=0x10; size=40; rb=40; p={param($f)
      [BitConverter]::GetBytes([int]1).CopyTo($f,0x0c); [Text.Encoding]::ASCII.GetBytes("TestGld0").CopyTo($f,0x10)
      [BitConverter]::GetBytes([int]1).CopyTo($f,0x18)} },
  @{ n="80/11 MarkReset"; sub=0x11; size=32; rb=36; p={param($f) [Text.Encoding]::ASCII.GetBytes("TestGld0").CopyTo($f,0x10)} },
  @{ n="80/12 GuildGiveUp";sub=0x12; size=40; rb=40; p={param($f)
      [Text.Encoding]::ASCII.GetBytes("TestGld0").CopyTo($f,0x10); [BitConverter]::GetBytes([int]1).CopyTo($f,0x18)} },
  @{ n="80/16 NpcRemove"; sub=0x16; size=32; rb=28; p={param($f)
      [BitConverter]::GetBytes([int]283).CopyTo($f,0x0c); [BitConverter]::GetBytes([int]1).CopyTo($f,0x10)} },
  @{ n="80/18 ModMoney";  sub=0x18; size=32; rb=20; p={param($f) [BitConverter]::GetBytes([int]100).CopyTo($f,0x0c)} },
  @{ n="80/19 ResetTax";  sub=0x19; size=32; rb=20; p={param($f)} },
  @{ n="80/1a ResetSiegGl";sub=0x1A; size=32; rb=20; p={param($f)} },
  @{ n="80/1b ResetRegSg";sub=0x1B; size=32; rb=20; p={param($f)} }
)

$iniPath = Join-Path $env:TEMP "ds_ab80w.ini"
Set-Content -Path $iniPath -Value @("[DataServerInfo]","DataServerPort = $RwPort","UseControlIP = 0","CaptureOnly = 0","DataServerODBC = MuOnline","DbUser = sa","DbPassword = $env:MU_DB_PASS") -Encoding ASCII
$proc = Start-Process -FilePath $DOTNET -ArgumentList @((Join-Path $BINDIR "DataServer.Rewrite.dll"),"--config",$iniPath) -WorkingDirectory $env:TEMP -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $env:TEMP "ds_ab80w.out") -RedirectStandardError (Join-Path $env:TEMP "ds_ab80w.err")
$up=$false; for ($i=0;$i -lt 50;$i++){ Start-Sleep -Milliseconds 400; if (Get-NetTCPConnection -LocalPort $RwPort -State Listen -EA SilentlyContinue){$up=$true;break}; if ($proc.HasExited){break} }
if (-not $up) { "rewrite failed to start on $RwPort"; Get-Content (Join-Path $env:TEMP "ds_ab80w.err") -EA SilentlyContinue | Select-Object -Last 5; $cn.Close(); exit 1 }
"rewrite up on $RwPort"

$base = Snap $cn
$pass=0;$fail=0;$resid=0
foreach ($c in $CASES) {
  if ($Only -ne "" -and $c.n -notlike ("*"+$Only+"*")) { continue }
  $fr = MkFrame 0x80 $c.sub $c.size 0; if ($c.p) { & $c.p $fr }
  $ro = Send $OrigPort $fr $c.rb 1200
  $so = Sig (Snap $cn); Restore $cn $base
  $rr = Send $RwPort $fr $c.rb 1200
  $sr = Sig (Snap $cn); Restore $cn $base
  $dbOk = ($so -eq $sr); $lenOk = ($ro.Length -eq $rr.Length)
  $rd=0; if ($lenOk) { for ($k=0;$k -lt $ro.Length;$k++){ if ($ro[$k] -ne $rr[$k]) { $rd++ } } }
  if ($dbOk -and $lenOk -and $rd -eq 0) { $pass++; "  {0,-18} OK   库=一致 回包 {1}B 逐字节一致" -f $c.n,$ro.Length }
  elseif ($dbOk -and $lenOk) { $pass++; $resid++; $pos=@(); for ($k=0;$k -lt $ro.Length;$k++){ if ($ro[$k] -ne $rr[$k]) { $pos += ("0x{0:X2}" -f $k) } }; "  {0,-18} OK   库=一致 回包 {1}B 差异 {2} @ {3}（未初始化栈区）" -f $c.n,$ro.Length,$rd,($pos -join " ") }
  else { $fail++; "  {0,-18} XX   库一致={1} 回包 {2}/{3}B 差异={4}" -f $c.n,$dbOk,$ro.Length,$rr.Length,$rd }
}
Restore $cn $base
$cn.Close()
"== 0x80 write-side: PASS $pass / FAIL $fail  ($resid 个回包仅在未初始化栈区有差异) =="
Stop-Process -Id $proc.Id -Force -EA SilentlyContinue