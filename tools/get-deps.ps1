# Downloads the pinned cores and the WebView2 SDK. Every file is checked against the checksum written here.
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'; [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
$root = Split-Path $PSScriptRoot; $pk = "$root\packages"; $cores = "$root\cores"; New-Item -ItemType Directory -Force $pk, $cores | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem

$xray = 'v26.11.9'; $singbox = '1.14.10'; $webview = '1.0.2903.40'
$files = @(
    @{ Name = "Xray-$xray.zip"; Url = "https://github.com/XTLS/Xray-core/releases/download/$xray/Xray-windows-64.zip"; Hash = 'SHA256'; Sum = '1262522266337b824f07beb8e1375786b437683b3890105469088f8e17e0a69d' }
    @{ Name = "sing-box-$singbox.zip"; Url = "https://github.com/SagerNet/sing-box/releases/download/v$singbox/sing-box-$singbox-windows-amd64.zip"; Hash = 'SHA256'; Sum = 'd7511909646e200c4e37ca518755d9c111d890eb41db7314e88c92c5f8005a77' }
    @{ Name = "webview2-$webview.zip"; Url = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$webview/microsoft.web.webview2.$webview.nupkg"; Hash = 'SHA512'; Sum = [BitConverter]::ToString([Convert]::FromBase64String('pDLSrpyma3xyOGXlw3Aowy7XceBdeJbukZzKLVdPCFvyfnn8PrCLylMn6c456ja0TcOOal8IdQCVONDRU2OGkw==')).Replace('-', '') }
)
foreach ($f in $files) {
    $p = "$pk\$($f.Name)"
    if (-not (Test-Path $p) -or (Get-FileHash $p -Algorithm $f.Hash).Hash -ne $f.Sum) {
        Write-Host "Downloading $($f.Name)"; for ($i = 1; ; $i++) { try { Invoke-WebRequest $f.Url -OutFile "$p.part" -UseBasicParsing; break } catch { if ($i -ge 4) { throw }; Start-Sleep 5 } }
        $h = (Get-FileHash "$p.part" -Algorithm $f.Hash).Hash; if ($h -ne $f.Sum) { Remove-Item "$p.part"; throw "$($f.Name) has the wrong checksum: $h" }; Move-Item "$p.part" $p -Force
    }
}
function Expand-One($Zip, $Match, $To) {
    $z = [IO.Compression.ZipFile]::OpenRead($Zip); try { $e = $z.Entries | Where-Object { $_.FullName -like $Match } | Select-Object -First 1; if (-not $e) { throw "$Match is not in $Zip" }; [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $To, $true) } finally { $z.Dispose() }
}
foreach ($n in 'xray.exe', 'geoip.dat', 'geosite.dat') { Expand-One "$pk\Xray-$xray.zip" $n "$cores\$n" }
Expand-One "$pk\sing-box-$singbox.zip" '*/sing-box.exe' "$cores\sing-box.exe"
New-Item -ItemType Directory -Force "$pk\webview2" | Out-Null
Expand-One "$pk\webview2-$webview.zip" 'lib/net4*/Microsoft.Web.WebView2.Core.dll' "$pk\webview2\Microsoft.Web.WebView2.Core.dll"
Expand-One "$pk\webview2-$webview.zip" 'runtimes/win-x64/native/WebView2Loader.dll' "$pk\webview2\WebView2Loader.x64.dll"
& "$cores\xray.exe" version | Select-Object -First 1; & "$cores\sing-box.exe" version | Select-Object -First 1
