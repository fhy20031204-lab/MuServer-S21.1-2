$url = 'https://github.com/x64dbg/x64dbg/releases/download/snapshot/snapshot_2024-12-10_16-10.zip'
$output = 'C:\Users\apple\Desktop\x64dbg.zip'
Write-Host 'Downloading x64dbg...'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
Invoke-WebRequest -Uri $url -OutFile $output -UseBasicParsing
Write-Host "Downloaded to: $output"
