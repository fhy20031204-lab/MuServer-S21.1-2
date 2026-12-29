$ErrorActionPreference = "Stop"
$dir = "E:\MU单机\S20S21服务端逆向\_功能面对照\build\cs-recheck2\ini"
$ini = Join-Path $dir "num.ini"
$lines = @(
  "[S]",
  "v010 = 010",
  "v0010 = 0010",
  "vneg010 = -010",
  "v0x10 = 0x10",
  "v0X1f = 0X1F",
  "v0 = 0",
  "v000 = 000",
  "v0x = 0x",
  "vspaces =     42",
  "vtabs =	017",
  "vplus = +33",
  "vfloat = 1.5",
  "vhexg = 0x1G",
  "vneg = -3",
  "vbig = 70000"
)
[System.IO.File]::WriteAllText($ini, ($lines -join "`r`n") + "`r`n", [System.Text.Encoding]::GetEncoding(936))

$sig = @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class Q {
  [DllImport("kernel32.dll", CharSet=CharSet.Ansi)]
  public static extern uint GetPrivateProfileIntA(string sec, string key, int def, string file);
  public static long Get(string key, string file) { return (long)GetPrivateProfileIntA("S", key, -12345, file); }
}
'@
Add-Type -TypeDefinition $sig

foreach ($k in @("v010","v0010","vneg010","v0x10","v0X1f","v0","v000","v0x","vspaces","vtabs","vplus","vfloat","vhexg","vneg","vbig")) {
  Write-Host ("{0,-10} => {1}" -f $k, [Q]::Get($k, $ini))
}
