<#
.SYNOPSIS
  LiteSQL(2014) XEvent 跟踪 —— 捕获原版/重写版 DataServer 的真实 SQL 与参数。

.DESCRIPTION
  权威源: 「S21 奇迹 S21-1-2 / MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版」
  数据库: 包内 LiteSQL = SQL Server 2014 SP3 (12.0.6024.0)，以控制台进程方式跑在 1433。

  为什么用它: 写侧(0x30/0x75/0xE5/0x6F/0xF0/0xF1)没有回包，只能从数据库端看
  "到底发了哪条 SQL、参数是什么、影响了哪一行"。XEvent 的 rpc_completed /
  sql_batch_completed 带完整 statement 文本，直接解决"SQL 语义 + 参数偏移"问题。

  相对旧 sql_trace.ps1 修掉的坑:
    - 旧脚本 XEL 默认路径指向 MSSQL15(SQL2019)，LiteSQL 下不适用 → 改公共可写目录
    - 旧脚本曾内置口令；LiteSQL 口令自 2026-10-25（P1-6）起从环境变量 MU_DB_PASS 读，不再落库
    - 旧脚本用了 max_rollover_files → 2016+ 才有，2014 会报错 → 已移除
    - 旧脚本无前置检查 → 增加 引擎/端口/账号/库 四重前置检查
    - 增加 export: 把 XEL 转成 .tsv/.sql 文本，之后离线可查

  注意: 引擎本身必须**管理员**启动（LiteSQL 无 Windows 服务，需写网络库注册表项）。

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File .\litesql_trace.ps1 -Action probe
  powershell -NoProfile -ExecutionPolicy Bypass -File .\litesql_trace.ps1 -Action start -Reset
  powershell -NoProfile -ExecutionPolicy Bypass -File .\litesql_trace.ps1 -Action report -Last 200
  powershell -NoProfile -ExecutionPolicy Bypass -File .\litesql_trace.ps1 -Action report -WritesOnly
  powershell -NoProfile -ExecutionPolicy Bypass -File .\litesql_trace.ps1 -Action watch -WatchIntervalSeconds 3
  powershell -NoProfile -ExecutionPolicy Bypass -File .\litesql_trace.ps1 -Action export
  powershell -NoProfile -ExecutionPolicy Bypass -File .\litesql_trace.ps1 -Action stop

  （本机只有 Windows PowerShell 5.1，没有 pwsh 7。）

.MAINTENANCE
  本文件必须保存为 **UTF-8 带 BOM**。本机 PowerShell 5.1 会把无 BOM 的文件按 GBK
  解码，脚本里的中文注释/字符串会被拆坏并触发一串莫名其妙的语法错误（已踩）。
  改完脚本请跑一次语法检查:
    $e=$null; $null=[System.Management.Automation.Language.Parser]::ParseFile(
        '.\litesql_trace.ps1',[ref]$null,[ref]$e); $e
  若报 "Missing expression after ','" 之类，先查 BOM 而不是逐行找语法。
#>
[CmdletBinding()]
param(
    [ValidateSet('start','stop','status','report','watch','sessions','probe','export')]
    [string]$Action = 'status',

    [string]$Server = '127.0.0.1,1433',
    [string]$User = 'sa',
    [string]$Password = $(if ($env:MU_DB_PASS) { $env:MU_DB_PASS } else { '' }),
    [string]$Database = 'MuOnline',

    [string]$SessionName = 'S21_DS_SQLTrace',

    # 只跟踪某个 SPID（0 = 全部）
    [int]$SessionId = 0,

    # XEL 出口目录：SQL 服务账号可写、且免管理员
    [string]$XelDir = 'C:\Users\Public\Documents\S21SqlTrace',
    [int]$MaxFileSizeMB = 200,

    # 应用过滤：只看这些 client_app_name（空 = 全部）
    [string[]]$AppNameFilter = @(),

    [int]$Last = 200,
    [int]$WatchIntervalSeconds = 5,
    [int]$MaxSqlTextLength = 0,

    [switch]$Reset,        # start 前清空旧 XEL（默认保留）
    [switch]$KeepSession,  # stop 时只停止不删除会话定义
    [switch]$WritesOnly    # report 只显示 INSERT/UPDATE/DELETE/EXEC/MERGE
)

$ErrorActionPreference = 'Stop'

# ================================================================ 基础设施

function Invoke-Sql {
    <# 执行一段 T-SQL，返回结果行数组（默认 -h -1 去表头、-s '|' 分隔） #>
    param(
        [Parameter(Mandatory = $true)][string]$Sql,
        [string]$DatabaseName = 'master',
        [switch]$Raw
    )
    if ([string]::IsNullOrWhiteSpace($Password)) {
        throw "缺少 sa 口令：请设置环境变量 MU_DB_PASS（P1-6/P1-C 起不再内置默认口令）。"
    }

    $sqlcmd = (Get-Command sqlcmd -ErrorAction SilentlyContinue).Source
    if (-not $sqlcmd) {
        $sqlcmd = 'C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE'
    }
    if (-not (Test-Path -LiteralPath $sqlcmd)) {
        throw "找不到 sqlcmd（需要 SQL Server 客户端工具）"
    }

    $tmp = Join-Path $env:TEMP ("s21_sql_{0}.sql" -f [guid]::NewGuid().ToString('N'))
    # SET QUOTED_IDENTIFIER ON 必须显式加：sqlcmd -i 默认 OFF，
    # 而 XML 数据类型方法(.value())与筛选索引都要求 ON，否则报错 1934。
    $preamble = "SET QUOTED_IDENTIFIER ON;`r`nSET ANSI_NULLS ON;`r`nSET NOCOUNT ON;`r`n"
    Set-Content -Path $tmp -Value ($preamble + $Sql) -Encoding UTF8
    try {
        $sqlArgs = @('-S', $Server, '-U', $User, '-P', $Password, '-d', $DatabaseName, '-b', '-i', $tmp)
        if (-not $Raw) { $sqlArgs += @('-h', '-1', '-W', '-s', '|') }
        $out = & $sqlcmd @sqlArgs 2>&1
        if ($LASTEXITCODE -ne 0) {
            throw ("sqlcmd 失败(exit {0}):`n{1}" -f $LASTEXITCODE, ($out -join "`n"))
        }
        return @($out)
    }
    finally {
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
    }
}

function Get-NonEmpty {
    param([string[]]$Lines)
    if (-not $Lines) { return @() }
    return @($Lines | Where-Object { $_ -match '\S' })
}

function Test-Engine {
    param([switch]$Quiet)
    $svc = Get-Service MSSQLSERVER -ErrorAction SilentlyContinue
    $svcState = if ($svc) { $svc.Status } else { '不存在' }
    $listen = Get-NetTCPConnection -State Listen -LocalPort 1433 -ErrorAction SilentlyContinue

    if (-not $Quiet) {
        Write-Host ("[1/4] MSSQLSERVER 服务   : {0}" -f $svcState)
        if ($listen) {
            $addr = (($listen | ForEach-Object { $_.LocalAddress }) | Select-Object -Unique) -join ','
        }
        else { $addr = '无 ⚠' }
        Write-Host ("[2/4] 1433 监听          : {0}" -f $addr)
    }
    if (-not $listen) { return $false }

    $sqlVer = "SET NOCOUNT ON; SELECT CONCAT(CAST(SERVERPROPERTY('ProductVersion') AS varchar(32)), ' | ', CAST(SERVERPROPERTY('Edition') AS varchar(64)))"
    try {
        $v = Get-NonEmpty (Invoke-Sql -DatabaseName 'master' -Sql $sqlVer)
        if (-not $Quiet) { Write-Host ("[3/4] 引擎版本           : {0}" -f ($v -join ' / ')) }
    }
    catch {
        Write-Host ("[3/4] ✗ 连接失败: {0}" -f $_.Exception.Message) -ForegroundColor Red
        return $false
    }

    $sqlDbs = "SET NOCOUNT ON; SELECT name FROM sys.databases WHERE name IN ('MuOnline','BattleCore') ORDER BY name"
    try {
        $dbs = Get-NonEmpty (Invoke-Sql -DatabaseName 'master' -Sql $sqlDbs)
        if (-not $Quiet) { Write-Host ("[4/4] 目标库             : {0}" -f ($dbs -join ', ')) }
        return ($dbs -contains $Database)
    }
    catch { return $false }
}

# ================================================================ probe

function Invoke-Probe {
    Write-Host "=== LiteSQL 前置检查 ===" -ForegroundColor Cyan
    if (-not (Test-Engine)) {
        Write-Host ""
        Write-Host "✗ 引擎不可用。请以【管理员】运行:" -ForegroundColor Yellow
        Write-Host "    <PKG>\000.运行MSSQL数据库.bat"
        Write-Host "  或直接拉引擎看错误:" -ForegroundColor Yellow
        Write-Host "    <PKG>\WWNMP\SQL\MSSQL\Binn\sqlservr.exe -c -s MSSQLSERVER"
        return
    }

    Write-Host ""
    Write-Host "=== 目标库里的表（前 40，按行数降序）===" -ForegroundColor Cyan
    $sqlTables = @'
SET NOCOUNT ON;
SELECT TOP 40 CONCAT(RIGHT(REPLICATE(' ', 34) + t.name, 34), ' rows=', p.rows)
FROM sys.tables t
JOIN (SELECT object_id, SUM(rows) AS rows FROM sys.partitions WHERE index_id IN (0,1) GROUP BY object_id) p
  ON p.object_id = t.object_id
ORDER BY p.rows DESC, t.name;
'@
    Get-NonEmpty (Invoke-Sql -DatabaseName $Database -Sql $sqlTables) | ForEach-Object { Write-Host "  $_" }

    Write-Host ""
    Write-Host "=== WZ_* 存储过程 ===" -ForegroundColor Cyan
    $cnt = Get-NonEmpty (Invoke-Sql -DatabaseName $Database `
            -Sql "SET NOCOUNT ON; SELECT COUNT(*) FROM sys.procedures WHERE name LIKE 'WZ[_]%'")
    Write-Host ("  总数: {0}" -f ($cnt -join ''))

    $sqlSps = @'
SET NOCOUNT ON;
SELECT CONCAT(name, '  (', (SELECT COUNT(*) FROM sys.parameters pm WHERE pm.object_id = pr.object_id), ' 参)')
FROM sys.procedures pr
WHERE name LIKE 'WZ[_]%'
ORDER BY name;
'@
    $sps = Get-NonEmpty (Invoke-Sql -DatabaseName $Database -Sql $sqlSps)
    if ($sps.Count -gt 0) {
        Write-Host ("  前 30 个:")
        $sps | Select-Object -First 30 | ForEach-Object { Write-Host "    $_" }
        Write-Host ("  …… 共 {0} 个（完整列表: -Action probe 2>&1 | Out-File sp_list.txt）" -f $sps.Count)
    }

    Write-Host ""
    Write-Host "=== 关键表列结构（写侧 handler 的对拍答案）===" -ForegroundColor Cyan
    $sqlCols = @'
SET NOCOUNT ON;
SELECT CONCAT(RIGHT(REPLICATE(' ', 30) + c.name, 30), ' ',
       RIGHT(REPLICATE(' ', 18) + ty.name, 18), ' ',
       CASE WHEN ty.name IN ('varchar','nvarchar','char','nchar','binary','varbinary')
            THEN CONCAT('(', CASE WHEN c.max_length = -1 THEN 'max' ELSE CAST(c.max_length AS varchar(10)) END, ')')
            WHEN ty.name IN ('decimal','numeric')
            THEN CONCAT('(', c.precision, ',', c.scale, ')')
            ELSE '' END, ' ', CASE WHEN c.is_nullable = 1 THEN 'NULL' ELSE 'NOT NULL' END)
FROM sys.columns c
JOIN sys.objects o ON o.object_id = c.object_id
JOIN sys.types ty ON ty.user_type_id = c.user_type_id
WHERE o.name IN ('Character','OptionData','ArtifactSystem','AbilityEnhancementCore','WingCoreItem',
                 'AnniversaryEvent','AnniversaryEventReward','MuQuestInfo','CashShopData','CashShopInventory',
                 'T_Quest_EXP_INFO','T_EvolutionMonster','GremoryCase','RestoreInven','FavoriteWarpList')
ORDER BY o.name, c.column_id;
'@
    Get-NonEmpty (Invoke-Sql -DatabaseName $Database -Sql $sqlCols) | ForEach-Object { Write-Host "  $_" }
}

# ================================================================ start / stop / status

function Get-EventSessionSql {
    param([string]$SessName, [int]$MaxMB, [string]$FileBase, [int]$SessId, [string[]]$AppFilter)

    $where = @("sqlserver.database_name = N'$Database'")
    if ($SessId -gt 0) { $where += "sqlserver.session_id = $SessId" }
    if ($AppFilter.Count -gt 0) {
        $clauses = (($AppFilter | ForEach-Object { "sqlserver.client_app_name = N'$_'" }) -join ' OR ')
        $where += "($clauses)"
    }
    $whereSql = $where -join ' AND '

    # SQL 2014 不支持 event_file 的 max_rollover_files（2016+ 才有）
    $sql = @"
IF EXISTS (SELECT 1 FROM sys.server_event_sessions WHERE name = N'$SessName')
    DROP EVENT SESSION [$SessName] ON SERVER;
CREATE EVENT SESSION [$SessName] ON SERVER
ADD EVENT sqlserver.sql_batch_completed(
    ACTION(sqlserver.session_id, sqlserver.client_app_name, sqlserver.client_hostname,
           sqlserver.database_name, sqlserver.username, sqlserver.sql_text)
    WHERE $whereSql),
ADD EVENT sqlserver.rpc_completed(
    ACTION(sqlserver.session_id, sqlserver.client_app_name, sqlserver.client_hostname,
           sqlserver.database_name, sqlserver.username, sqlserver.sql_text)
    WHERE $whereSql)
ADD TARGET package0.event_file(
    SET filename = N'$FileBase',
        max_file_size = $MaxMB)
WITH (MAX_MEMORY = 16 MB,
      EVENT_RETENTION_MODE = ALLOW_SINGLE_EVENT_LOSS,
      MAX_DISPATCH_LATENCY = 3 SECONDS,
      MAX_EVENT_SIZE = 0 KB,
      TRACK_CAUSALITY = OFF,
      STARTUP_STATE = OFF);
ALTER EVENT SESSION [$SessName] ON SERVER STATE = START;
"@
    return $sql
}

function Invoke-Start {
    if (-not (Test-Engine -Quiet)) {
        Write-Host "✗ 引擎不可用 —— 先以管理员运行 <PKG>\000.运行MSSQL数据库.bat" -ForegroundColor Red
        return
    }
    if (-not (Test-Path -LiteralPath $XelDir)) {
        New-Item -ItemType Directory -Path $XelDir -Force | Out-Null
        Write-Host "已创建 XEL 目录: $XelDir"
    }
    if ($Reset) {
        Get-ChildItem -LiteralPath $XelDir -Filter '*.xel' -ErrorAction SilentlyContinue |
            Remove-Item -Force -ErrorAction SilentlyContinue
        Write-Host "已清空旧 XEL（$XelDir）"
    }

    $fileBase = Join-Path $XelDir ("{0}_{1}" -f $SessionName, (Get-Date -Format 'yyyyMMdd_HHmmss'))
    Invoke-Sql -DatabaseName 'master' -Sql (Get-EventSessionSql -SessName $SessionName `
        -MaxMB $MaxFileSizeMB -FileBase $fileBase -SessId $SessionId -AppFilter $AppNameFilter) | Out-Null

    Write-Host "✅ 跟踪已启动" -ForegroundColor Green
    Write-Host "   会话名 : $SessionName"
    Write-Host "   库过滤 : $Database"
    Write-Host "   SPID   : $(if ($SessionId -gt 0) { $SessionId } else { '全部' })"
    Write-Host "   XEL    : $fileBase*.xel"
    Write-Host ""
    Write-Host "现在去触发操作，然后 -Action report / -Action watch 查看。" -ForegroundColor Cyan
}

function Invoke-Stop {
    $sql = if ($KeepSession) {
        "IF EXISTS (SELECT 1 FROM sys.server_event_sessions WHERE name = N'$SessionName') ALTER EVENT SESSION [$SessionName] ON SERVER STATE = STOP;"
    } else {
        "IF EXISTS (SELECT 1 FROM sys.server_event_sessions WHERE name = N'$SessionName') DROP EVENT SESSION [$SessionName] ON SERVER;"
    }
    Invoke-Sql -DatabaseName 'master' -Sql $sql | Out-Null
    Write-Host ("✅ 已{0}（XEL 保留在 {1}）" -f $(if ($KeepSession) { '停止' } else { '停止并删除会话' }), $XelDir) -ForegroundColor Green
}

function Invoke-Status {
    Write-Host "=== 运行中的 XEvent 会话 ===" -ForegroundColor Cyan
    $sqlSess = @'
SET NOCOUNT ON;
SELECT CONCAT(RIGHT(REPLICATE(' ', 28) + s.name, 28), '  started=', CONVERT(varchar(19), x.create_time, 121),
              '  dropped=', x.dropped_event_count, '  buffers=', x.total_regular_buffers)
FROM sys.dm_xe_sessions x
JOIN sys.server_event_sessions s ON s.name = x.name
ORDER BY x.create_time;
'@
    $sess = Get-NonEmpty (Invoke-Sql -DatabaseName 'master' -Sql $sqlSess)
    if ($sess.Count -eq 0) { Write-Host "  （无）" } else { $sess | ForEach-Object { Write-Host "  $_" } }

    Write-Host ""
    Write-Host "=== XEL 文件 ===" -ForegroundColor Cyan
    $files = @(Get-ChildItem -LiteralPath $XelDir -Filter '*.xel' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 10)
    if ($files.Count -eq 0) { Write-Host "  （无：$XelDir）" }
    else {
        $files | ForEach-Object {
            Write-Host ("  {0}  {1,8:N2} MB  {2}" -f $_.LastWriteTime.ToString('MM-dd HH:mm:ss'), ($_.Length / 1MB), $_.Name)
        }
    }
}

# ================================================================ report / watch

$script:XE_RowSelect = @'
SELECT TOP {0}
       CONVERT(varchar(23), e.timestamp_utc, 121) AS ts,
       e.name AS evt, e.session_id AS spid, e.database_name AS dbn,
       e.client_app_name AS app, e.username AS usr,
       e.duration AS dur_us, e.row_count AS rows, e.result AS res,
       REPLACE(REPLACE(CAST(COALESCE(e.statement, e.batch_text) AS nvarchar(max)), CHAR(13), ' '), CHAR(10), ' ') AS sql_text
FROM sys.fn_xe_file_target_read_file(N'{1}', NULL, NULL, NULL) r
CROSS APPLY (SELECT CAST(r.event_data AS xml) AS xd) c
CROSS APPLY (
    SELECT xd.value('(event/@name)[1]', 'varchar(64)') AS name,
           xd.value('(event/@timestamp)[1]', 'datetime2') AS timestamp_utc,
           xd.value('(event/action[@name="session_id"]/value)[1]', 'int') AS session_id,
           xd.value('(event/action[@name="database_name"]/value)[1]', 'nvarchar(128)') AS database_name,
           xd.value('(event/action[@name="client_app_name"]/value)[1]', 'nvarchar(128)') AS client_app_name,
           xd.value('(event/action[@name="username"]/value)[1]', 'nvarchar(128)') AS username,
           xd.value('(event/data[@name="duration"]/value)[1]', 'bigint') AS duration,
           xd.value('(event/data[@name="row_count"]/value)[1]', 'bigint') AS row_count,
           xd.value('(event/data[@name="result"]/value)[1]', 'nvarchar(64)') AS result,
           xd.value('(event/data[@name="statement"]/value)[1]', 'nvarchar(max)') AS statement,
           xd.value('(event/data[@name="batch_text"]/value)[1]', 'nvarchar(max)') AS batch_text
) e
WHERE e.database_name = N'{2}' {3}
ORDER BY e.timestamp_utc DESC;
'@

function Get-TraceRows {
    $target = Join-Path $XelDir '*'
    $spidFilter = if ($SessionId -gt 0) { "AND e.session_id = $SessionId" } else { '' }
    $sql = ($script:XE_RowSelect -f $Last, $target, $Database, $spidFilter)
    return Get-NonEmpty (Invoke-Sql -DatabaseName 'master' -Sql $sql)
}

function Show-Rows {
    param([string[]]$Rows)
    if (-not $Rows -or $Rows.Count -eq 0) { Write-Host "（无记录）"; return }

    $shown = 0
    foreach ($line in $Rows) {
        if ($line -notmatch '^\d{4}-\d{2}-\d{2}') { Write-Host $line -ForegroundColor Yellow; continue }
        $p = $line -split '\|', 10
        if ($p.Count -lt 10) { continue }
        $sql = $p[9].Trim()
        if ($WritesOnly -and $sql -notmatch '^\s*(?i)(INSERT|UPDATE|DELETE|EXEC|MERGE)') { continue }
        if ($MaxSqlTextLength -gt 0 -and $sql.Length -gt $MaxSqlTextLength) {
            $sql = $sql.Substring(0, $MaxSqlTextLength) + ' …'
        }
        $shown++
        Write-Host ("[{0}] {1}  {2}  spid={3}  app={4}  {5}us  rows={6}" -f `
            $shown, $p[0], $p[1], $p[2], $p[4], $p[6], $p[7]) -ForegroundColor DarkGray
        Write-Host ("    $sql")
        if ($p[8] -and $p[8] -notin @('0','OK','')) {
            Write-Host ("    result=" + $p[8]) -ForegroundColor DarkYellow
        }
    }
    Write-Host ("--- 显示 {0} 条 ---" -f $shown) -ForegroundColor Cyan
}

function Invoke-Report { Show-Rows -Rows (Get-TraceRows) }

function Invoke-Watch {
    Write-Host "每 $WatchIntervalSeconds 秒刷新（Ctrl+C 退出）" -ForegroundColor Cyan
    $seen = @{}
    while ($true) {
        $rows = Get-TraceRows
        $fresh = @()
        foreach ($r in $rows) {
            if ($r -notmatch '^\d{4}') { continue }
            $key = ($r -split '\|', 4)[0..2] -join '|'
            if (-not $seen.ContainsKey($key)) { $seen[$key] = $true; $fresh += $r }
        }
        if ($fresh.Count -gt 0) { Show-Rows -Rows ($fresh | Select-Object -First 50) }
        Start-Sleep -Seconds $WatchIntervalSeconds
    }
}

function Invoke-Sessions {
    Write-Host "=== 当前用户会话（找 DataServer 的连接）===" -ForegroundColor Cyan
    $sqlSess = @'
SET NOCOUNT ON;
SELECT CONCAT(RIGHT(REPLICATE(' ', 6) + CAST(s.session_id AS varchar(6)), 6), ' | ',
              RIGHT(REPLICATE(' ', 22) + s.login_name, 22), ' | ',
              RIGHT(REPLICATE(' ', 16) + ISNULL(s.host_name, ''), 16), ' | ',
              RIGHT(REPLICATE(' ', 28) + ISNULL(s.program_name, ''), 28), ' | ',
              ISNULL(DB_NAME(s.database_id), ''), ' | ', s.status)
FROM sys.dm_exec_sessions s
WHERE s.is_user_process = 1
ORDER BY s.session_id;
'@
    $rows = Get-NonEmpty (Invoke-Sql -DatabaseName 'master' -Sql $sqlSess)
    if ($rows.Count -eq 0) { Write-Host "  （无用户会话）" } else { $rows | ForEach-Object { Write-Host "  $_" } }
}

# ================================================================ export

function Save-Export {
    $outDir = Join-Path $XelDir 'export'
    if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

    $files = @(Get-ChildItem -LiteralPath $XelDir -Filter '*.xel' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime)
    if ($files.Count -eq 0) {
        Write-Host "（XEL 目录里没有文件：$XelDir）" -ForegroundColor Yellow
        return
    }

    # 会话运行中也能读（XEL 是只追加的），但先停一下更稳
    $wasRunning = $false
    $running = Get-NonEmpty (Invoke-Sql -DatabaseName 'master' `
        -Sql "SET NOCOUNT ON; SELECT name FROM sys.dm_xe_sessions WHERE name = N'$SessionName'")
    if ($running.Count -gt 0) {
        $wasRunning = $true
        Invoke-Sql -DatabaseName 'master' -Sql "ALTER EVENT SESSION [$SessionName] ON SERVER STATE = STOP;" | Out-Null
        Write-Host "（导出期间暂停了会话，稍后用 -Action start 重开，或 -Action stop 收工）" -ForegroundColor Yellow
    }

    $target = Join-Path $XelDir '*'
    $spidFilter = if ($SessionId -gt 0) { "AND e.session_id = $SessionId" } else { '' }
    $sql = ($script:XE_RowSelect -f 200000, $target, $Database, $spidFilter)
    $rows = Get-NonEmpty (Invoke-Sql -DatabaseName 'master' -Sql $sql)

    $stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
    $tsv = Join-Path $outDir ("sql_trace_{0}.tsv" -f $stamp)
    $sqlFile = Join-Path $outDir ("sql_trace_{0}.sql" -f $stamp)

    ($rows -join "`r`n") | Set-Content -LiteralPath $tsv -Encoding UTF8
    $rows | Where-Object { $_ -match '^\d{4}-\d{2}-\d{2}' } |
        ForEach-Object { ($_ -split '\|', 10)[9].Trim() + ';' } |
        Set-Content -LiteralPath $sqlFile -Encoding UTF8

    Write-Host ("✅ 导出完成：{0} 行" -f $rows.Count) -ForegroundColor Green
    Write-Host ("   TSV : {0}" -f $tsv)
    Write-Host ("   SQL : {0}" -f $sqlFile)
}

# ================================================================ 分发

switch ($Action) {
    'probe'    { Invoke-Probe }
    'start'    { Invoke-Start }
    'stop'     { Invoke-Stop }
    'status'   { Invoke-Status }
    'report'   { Invoke-Report }
    'watch'    { Invoke-Watch }
    'sessions' { Invoke-Sessions }
    'export'   { Save-Export }
}

<#
────────────────────────────────────────────────────────────────────────────
提权说明（为什么引擎必须管理员启动）

LiteSQL 是 SQL Server 2014 精简版，**没有 Windows 服务**，以控制台进程
`sqlservr.exe -c -s MSSQLSERVER` 运行。启动时它要写"网络库"注册表项
(HKLM\...\MSSQLServer\SuperSocketNetLib\Tcp\IPAll)，非管理员会失败于
17182 / 17826 / 17120。另外 LiteSQL.exe 的 manifest 是 requireAdministrator，
双击即弹 UAC。

本脚本的 T-SQL 部分（probe/report/status/sessions/export）只需要一个能连上
1433 的 SQL 登录，**不需要管理员**——前提是引擎已经在跑。
只有"把引擎拉起来"这一步需要管理员。

引擎不在跑时，二选一：
  A) 双击 <PKG>\000.运行MSSQL数据库.bat（自动弹 UAC），再跑本脚本；
  B) 管理员 PowerShell：
       & "<PKG>\WWNMP\SQL\LiteSQL.exe"
     或直接拉引擎（便于看错误输出）：
       & "<PKG>\WWNMP\SQL\MSSQL\Binn\sqlservr.exe" -c -s MSSQLSERVER

端口/账号：127.0.0.1,1433   sa / <环境变量 MU_DB_PASS，2026-10-25 P1-6 起不再落库>   默认IP 192.168.200.100
────────────────────────────────────────────────────────────────────────────
#>
