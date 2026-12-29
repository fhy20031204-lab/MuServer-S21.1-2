<#
.SYNOPSIS
    S21 DataServer / 原版 DataServer 的 SQL Server XEvent 跟踪工具。

.DESCRIPTION
    通过 SQL Server 扩展事件捕获 MuOnline 库上的 SQL 批处理与存储过程调用，
    用于核实原版/重写版 DataServer 的真实 SQL 文本、参数、行数和执行顺序。

    动作:
      start    创建并启动跟踪会话（可选 -SessionId 只跟踪某个 SPID）
      stop     停止并删除会话（XEL 文件保留，仍可 report）
      status   查看当前运行中的会话
      report   读取 XEL 文件并打印 SQL 记录
      watch    每隔 N 秒打印最近记录（Ctrl+C 退出）
      sessions 列出当前 MuOnline 相关用户会话，便于找 DataServer 的 SPID

.EXAMPLE
    pwsh .\sql_trace.ps1 -Action start
    pwsh .\sql_trace.ps1 -Action sessions
    pwsh .\sql_trace.ps1 -Action start -SessionId 88
    pwsh .\sql_trace.ps1 -Action report -Last 100
    pwsh .\sql_trace.ps1 -Action report -SessionId 88 -Last 500
    pwsh .\sql_trace.ps1 -Action stop
#>
[CmdletBinding()]
param(
    [ValidateSet('start', 'stop', 'status', 'report', 'watch', 'sessions')]
    [string]$Action = 'status',

    [string]$Server = '127.0.0.1',
    [string]$User = 'sa',
    # P1-C（2026-10-26）：不再内置口令；从环境变量 MU_DB_PASS 读，或显式传 -Password。
    [string]$Password = $env:MU_DB_PASS,
    [string]$Database = 'MuOnline',

    [string]$SessionName = 'S21_DataServer_SQLTrace',

    # 只跟踪/筛选某个 SQL Server SPID（0 表示不筛选）。
    [int]$SessionId = 0,

    # event_file 基础路径，不要带 .xel；会在后面追加 *.xel。
    [string]$XelPath = 'C:\Program Files\Microsoft SQL Server\MSSQL15.MSSQLSERVER\MSSQL\Log\S21_DataServer_SQLTrace',

    [int]$MaxFileSizeMB = 64,
    [int]$MaxRolloverFiles = 5,

    [int]$Last = 200,
    [int]$WatchIntervalSeconds = 5,

    # start 前删除旧 XEL 文件（默认保留，避免误删证据）。
    [switch]$ClearOld,
    # stop 时只停止但不删除会话定义。
    [switch]$KeepSession,
    # report 输出的最大 sql_text 字符数（默认完整打印）。
    [int]$MaxSqlTextLength = 0
)

$ErrorActionPreference = 'Stop'

function Invoke-SqlFile {
    param(
        [Parameter(Mandatory = $true)][string]$Sql,
        [string]$DatabaseName = 'master'
    )

    if ([string]::IsNullOrWhiteSpace($Password)) {
        throw "缺少 sa 口令：请设置环境变量 MU_DB_PASS，或显式传 -Password（P1-C 起不再内置默认口令）。"
    }

    $tmp = Join-Path $env:TEMP ("s21_sql_trace_{0}.sql" -f [guid]::NewGuid().ToString('N'))
    try {
        Set-Content -Path $tmp -Value $Sql -Encoding UTF8
        & sqlcmd -S $Server -U $User -P $Password -d $DatabaseName -b -W -i $tmp
        if ($LASTEXITCODE -ne 0) {
            throw "sqlcmd failed with exit code $LASTEXITCODE"
        }
    }
    finally {
        Remove-Item $tmp -Force -ErrorAction SilentlyContinue
    }
}

function Get-XelBase {
    if ($XelPath.EndsWith('.xel', [StringComparison]::OrdinalIgnoreCase)) {
        return $XelPath.Substring(0, $XelPath.Length - 4)
    }
    return $XelPath
}

function Start-Trace {
    $xelBase = Get-XelBase

    if ($ClearOld) {
        Remove-Item "$xelBase*.xel" -Force -ErrorAction SilentlyContinue
        Write-Host "[TRACE] cleared old files: $xelBase*.xel"
    }

    $filter = "sqlserver.database_name = N'$Database'"
    if ($SessionId -gt 0) {
        $filter += " AND sqlserver.session_id = N'$SessionId'"
        Write-Host "[TRACE] filtering only session_id = $SessionId"
    }

    $sql = @"
IF EXISTS (SELECT 1 FROM sys.server_event_sessions WHERE name = N'$SessionName')
    DROP EVENT SESSION [$SessionName] ON SERVER;
CREATE EVENT SESSION [$SessionName] ON SERVER
ADD EVENT sqlserver.sql_batch_completed(
    ACTION (sqlserver.session_id, sqlserver.client_app_name, sqlserver.client_hostname, sqlserver.database_name, sqlserver.username, sqlserver.sql_text)
    WHERE $filter),
ADD EVENT sqlserver.rpc_completed(
    ACTION (sqlserver.session_id, sqlserver.client_app_name, sqlserver.client_hostname, sqlserver.database_name, sqlserver.username, sqlserver.sql_text)
    WHERE $filter)
ADD TARGET package0.event_file (
    SET filename = N'$xelBase',
        max_file_size = $MaxFileSizeMB,
        max_rollover_files = $MaxRolloverFiles)
WITH (MAX_MEMORY = 8 MB,
      EVENT_RETENTION_MODE = ALLOW_SINGLE_EVENT_LOSS,
      MAX_DISPATCH_LATENCY = 3 SECONDS,
      STARTUP_STATE = OFF);
ALTER EVENT SESSION [$SessionName] ON SERVER STATE = START;
"@

    Invoke-SqlFile $sql
    Write-Host "[TRACE] started: $SessionName"
    Write-Host "[TRACE] xel = $xelBase*.xel"
}

function Stop-Trace {
    $xelBase = Get-XelBase

    if ($KeepSession) {
        $sql = @"
IF EXISTS (SELECT 1 FROM sys.dm_xe_sessions WHERE name = N'$SessionName')
    ALTER EVENT SESSION [$SessionName] ON SERVER STATE = STOP;
"@
        Invoke-SqlFile $sql
        Write-Host "[TRACE] stopped (session kept): $SessionName"
    }
    else {
        $sql = @"
IF EXISTS (SELECT 1 FROM sys.server_event_sessions WHERE name = N'$SessionName')
    DROP EVENT SESSION [$SessionName] ON SERVER;
"@
        Invoke-SqlFile $sql
        Write-Host "[TRACE] stopped and dropped: $SessionName"
    }
    Write-Host "[TRACE] xel files retained at $xelBase*.xel"
}

function Show-Status {
    $sql = @"
SET NOCOUNT ON;
SELECT s.name, s.create_time,
       (SELECT COUNT(*) FROM sys.dm_xe_session_events e WHERE e.event_session_address = s.address) AS events,
       t.target_name AS target
FROM sys.dm_xe_sessions s
LEFT JOIN sys.dm_xe_session_targets t ON t.event_session_address = s.address
WHERE s.name = N'$SessionName';
"@
    Invoke-SqlFile $sql
}

function Show-Sessions {
    $sql = @"
SET NOCOUNT ON;
SELECT session_id, login_name, host_name, program_name,
       DB_NAME(database_id) AS db, client_interface_name, status, login_time
FROM sys.dm_exec_sessions
WHERE is_user_process = 1
ORDER BY session_id;
"@
    Invoke-SqlFile $sql
}

function Read-Trace {
    $xelBase = Get-XelBase

    $sqlTextExpr = if ($MaxSqlTextLength -gt 0) {
        "LEFT(ed.event_data.value('(event/action[@name=`"sql_text`"]/value)[1]','nvarchar(max)'), $MaxSqlTextLength)"
    } else {
        "ed.event_data.value('(event/action[@name=`"sql_text`"]/value)[1]','nvarchar(max)')"
    }

    $where = ''
    if ($SessionId -gt 0) {
        $where = "WHERE ed.event_data.value('(event/action[@name=`"session_id`"]/value)[1]','int') = $SessionId"
    }

    $sql = @"
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SELECT TOP ($Last)
    ed.event_data.value('(event/@timestamp)[1]','datetime2') AS event_time,
    ed.event_data.value('(event/@name)[1]','nvarchar(100)') AS event_name,
    ed.event_data.value('(event/data[@name="duration"]/value)[1]','bigint') AS duration_us,
    ed.event_data.value('(event/data[@name="row_count"]/value)[1]','bigint') AS row_count,
    ed.event_data.value('(event/data[@name="result"]/text)[1]','nvarchar(50)') AS result,
    ed.event_data.value('(event/action[@name="session_id"]/value)[1]','int') AS session_id,
    ed.event_data.value('(event/action[@name="client_app_name"]/value)[1]','nvarchar(256)') AS app_name,
    ed.event_data.value('(event/action[@name="client_hostname"]/value)[1]','nvarchar(256)') AS host_name,
    ed.event_data.value('(event/action[@name="username"]/value)[1]','nvarchar(128)') AS login_name,
    ed.event_data.value('(event/action[@name="database_name"]/value)[1]','nvarchar(128)') AS database_name,
    $sqlTextExpr AS sql_text
FROM (SELECT CAST(event_data AS XML) AS event_data
      FROM sys.fn_xe_file_target_read_file(N'$xelBase*.xel', NULL, NULL, NULL)) AS ed
$where
ORDER BY ed.event_data.value('(event/@timestamp)[1]','datetime2') DESC;
"@
    Invoke-SqlFile $sql
}

function Watch-Trace {
    Write-Host "[TRACE] watch every ${WatchIntervalSeconds}s, Ctrl+C to quit"
    try {
        while ($true) {
            Read-Trace
            Write-Host ""
            Start-Sleep -Seconds $WatchIntervalSeconds
        }
    }
    catch [System.Management.Automation.PipelineStoppedException] {
        # Ctrl+C
    }
}

switch ($Action) {
    'start'    { Start-Trace }
    'stop'     { Stop-Trace }
    'status'   { Show-Status }
    'report'   { Read-Trace }
    'watch'    { Watch-Trace }
    'sessions' { Show-Sessions }
}
