$ErrorActionPreference = "Stop"
$dir = "E:\MU单机\S20S21服务端逆向\_功能面对照\build\cs-recheck2\ini"
if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
New-Item -ItemType Directory -Path $dir | Out-Null
$ini = Join-Path $dir "dup.ini"

$lines = @(
  "[ConnectServerInfo]",
  "MaxIpConnection = 20",
  "MaxIpConnection = 77",
  "Quoted = `"44405`"",
  "HalfQuoted = `"44405",
  "TrailComment = 1234 ; tail",
  "#HashKey = 99",
  "EmptyVal =",
  "HexVal = 0x1F",
  "OctVal = 0012",
  "BadVal = 55zz",
  "[Other]",
  "MaxIpConnection = 99",
  "[ConnectServerInfo]",
  "SecondBlock = 5"
)
[System.IO.File]::WriteAllText($ini, ($lines -join "`r`n") + "`r`n", [System.Text.Encoding]::GetEncoding(936))

$sig = @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class P {
  [DllImport("kernel32.dll", CharSet=CharSet.Ansi, SetLastError=true)]
  public static extern uint GetPrivateProfileIntA(string sec, string key, int def, string file);
  [DllImport("kernel32.dll", CharSet=CharSet.Ansi, SetLastError=true)]
  public static extern uint GetPrivateProfileStringA(string sec, string key, string def, StringBuilder buf, uint size, string file);
  public static string Str(string sec, string key, string def, string file) {
    var sb = new StringBuilder(512);
    uint n = GetPrivateProfileStringA(sec, key, def, sb, 512, file);
    return "[" + sb.ToString() + "] (len " + n + ")";
  }
}
'@
Add-Type -TypeDefinition $sig

function T($label, $script) {
  Write-Host ("{0,-42} => {1}" -f $label, (& $script))
}

T "Int MaxIpConnection (dup 20 then 77)" { [P]::GetPrivateProfileIntA("ConnectServerInfo","MaxIpConnection",-1,$ini) }
T "Int MaxIpConnection in [Other]"       { [P]::GetPrivateProfileIntA("Other","MaxIpConnection",-1,$ini) }
T "Int SecondBlock (second same section)"{ [P]::GetPrivateProfileIntA("ConnectServerInfo","SecondBlock",-1,$ini) }
T "Str MaxIpConnection"                  { [P]::Str("ConnectServerInfo","MaxIpConnection","DEF",$ini) }
T "Str Quoted   (\`"44405\`")"           { [P]::Str("ConnectServerInfo","Quoted","DEF",$ini) }
T "Int Quoted   (default -1)"            { [P]::GetPrivateProfileIntA("ConnectServerInfo","Quoted",-1,$ini) }
T "Str HalfQuoted (\`"44405)"            { [P]::Str("ConnectServerInfo","HalfQuoted","DEF",$ini) }
T "Str TrailComment (1234 ; tail)"       { [P]::Str("ConnectServerInfo","TrailComment","DEF",$ini) }
T "Int TrailComment"                     { [P]::GetPrivateProfileIntA("ConnectServerInfo","TrailComment",9999,$ini) }
T "Str #HashKey"                         { [P]::Str("ConnectServerInfo","#HashKey","DEF",$ini) }
T "Str HashKey (no hash)"                { [P]::Str("ConnectServerInfo","HashKey","DEF",$ini) }
T "Str EmptyVal"                         { [P]::Str("ConnectServerInfo","EmptyVal","DEF",$ini) }
T "Int EmptyVal (def 4242)"              { [P]::GetPrivateProfileIntA("ConnectServerInfo","EmptyVal",4242,$ini) }
T "Int HexVal 0x1F"                      { [P]::GetPrivateProfileIntA("ConnectServerInfo","HexVal",-1,$ini) }
T "Int OctVal 0012"                      { [P]::GetPrivateProfileIntA("ConnectServerInfo","OctVal",-1,$ini) }
T "Int BadVal 55zz"                      { [P]::GetPrivateProfileIntA("ConnectServerInfo","BadVal",-1,$ini) }
T "Str MissingKey"                       { [P]::Str("ConnectServerInfo","NoSuchKey","DEF",$ini) }
T "Int MissingKey (def 7)"               { [P]::GetPrivateProfileIntA("ConnectServerInfo","NoSuchKey",7,$ini) }
T "Int section lowercase"                { [P]::GetPrivateProfileIntA("connectserverinfo","MaxIpConnection",-1,$ini) }
T "Int key lowercase"                    { [P]::GetPrivateProfileIntA("ConnectServerInfo","maxipconnection",-1,$ini) }
T "Int from missing file (def 11)"       { [P]::GetPrivateProfileIntA("ConnectServerInfo","MaxIpConnection",11,(Join-Path $dir "nope.ini")) }
