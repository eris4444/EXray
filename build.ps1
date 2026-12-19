# Builds EXray with the C# compiler from Visual Studio / Build Tools. No .NET SDK is needed.
#   .\build.ps1 tests|app|setup|all [-CoreDir <folder with xray.exe, sing-box.exe, geoip.dat, geosite.dat>]
param([ValidateSet('tests', 'app', 'setup', 'all')][string]$Target = 'all', [string]$CoreDir = "$PSScriptRoot\cores", [string]$WebView2 = '')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot; $out = "$root\out"; New-Item -ItemType Directory -Force $out | Out-Null
$version = (Get-Content "$root\VERSION" -Raw).Trim()

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$csc = & $vswhere -latest -products * -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
if (-not $csc) { throw 'The C# compiler was not found. Install Visual Studio Build Tools 2022 or newer.' }
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"

function Invoke-Csc([string]$OutFile, [string]$Kind, [string[]]$Sources, [string[]]$Refs, [string[]]$Extra) {
    $rsp = "$out\$([IO.Path]::GetFileNameWithoutExtension($OutFile)).rsp"
    $lines = @('/nologo', '/nostdlib+', '/langversion:latest', '/optimize+', '/debug-', '/platform:x64', '/warnaserror+', '/nowarn:1701,1702', '/utf8output', "/target:$Kind", "/out:`"$OutFile`"")
    $lines += @('mscorlib', 'System', 'System.Core', 'System.Net.Http') + $Refs | ForEach-Object { if (Test-Path $_) { "/r:`"$_`"" } elseif (Test-Path "$fw\$_.dll") { "/r:`"$fw\$_.dll`"" } else { "/r:`"$fw\WPF\$_.dll`"" } }
    $lines += $Extra; $lines += $Sources | ForEach-Object { "`"$_`"" }
    [IO.File]::WriteAllLines($rsp, $lines)
    & $csc /noconfig "@$rsp"; if ($LASTEXITCODE) { throw "Compiling $([IO.Path]::GetFileName($OutFile)) failed" }
}
function Get-Cs([string[]]$Dirs) { $Dirs | ForEach-Object { Get-ChildItem "$root\$_" -Filter *.cs -Recurse } | ForEach-Object FullName }
function New-Info([string]$Name, [string]$Title) {
    $f = "$out\$Name.Info.cs"
    [IO.File]::WriteAllText($f, "using System.Reflection;`n[assembly: System.Runtime.Versioning.TargetFramework(`".NETFramework,Version=v4.8`", FrameworkDisplayName = `".NET Framework 4.8`")]`n[assembly: AssemblyTitle(`"$Title`")][assembly: AssemblyProduct(`"EXray`")][assembly: AssemblyCompany(`"ERIS Tech`")][assembly: AssemblyCopyright(`"MIT License`")][assembly: AssemblyVersion(`"$version.0`")][assembly: AssemblyFileVersion(`"$version.0`")][assembly: AssemblyInformationalVersion(`"$version`")]`n")
    $f
}

if ($Target -in 'tests', 'all') {
    Invoke-Csc "$out\EXray.Tests.exe" exe (@(Get-Cs 'src\Core', 'src\Sys', 'tests') + (New-Info 'Tests' 'EXray tests')) @() @()
    Write-Host 'Built EXray.Tests.exe'
}
if ($Target -in 'app', 'setup', 'all') {
    if (-not $WebView2) {
        $WebView2 = @("$root\packages\webview2") + @(Get-ChildItem "${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\Common7\IDE\PrivateAssemblies", "$env:ProgramFiles\Microsoft Visual Studio\*\*\Common7\IDE\PrivateAssemblies" -ErrorAction SilentlyContinue | ForEach-Object FullName) | Where-Object { Test-Path "$_\Microsoft.Web.WebView2.Core.dll" } | Select-Object -First 1
        if (-not $WebView2) { throw 'WebView2 libraries were not found. Run tools\get-deps.ps1 first.' }
    }
    $loader = @("$WebView2\WebView2Loader.x64.dll") + @(Get-ChildItem "$WebView2\..\CommonExtensions\Microsoft\Markdown\runtimes\win-x64\native\WebView2Loader.dll" -ErrorAction SilentlyContinue | ForEach-Object FullName) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $loader) { throw 'WebView2Loader.dll (x64) was not found' }
    $app = "$out\app"; New-Item -ItemType Directory -Force $app | Out-Null
    Invoke-Csc "$app\EXray.exe" winexe (@(Get-Cs 'src') + (New-Info 'EXray' 'EXray')) @('System.Drawing', 'System.Windows.Forms', "$WebView2\Microsoft.Web.WebView2.Core.dll") @("/win32manifest:`"$root\assets\app.manifest`"", "/win32icon:`"$root\assets\exray.ico`"")
    Copy-Item "$WebView2\Microsoft.Web.WebView2.Core.dll" $app -Force; Copy-Item $loader "$app\WebView2Loader.dll" -Force
    Copy-Item "$root\assets\EXray.exe.config" $app -Force; Copy-Item "$root\LICENSE" "$app\LICENSE.txt" -Force; Copy-Item "$root\THIRD-PARTY.md" $app -Force
    if (Test-Path "$app\web") { Remove-Item "$app\web" -Recurse -Force }; Copy-Item "$root\web" "$app\web" -Recurse -Force
    New-Item -ItemType Directory -Force "$app\core" | Out-Null; if (Test-Path "$app\core\wintun.dll") { Remove-Item "$app\core\wintun.dll" -Force }
    foreach ($f in 'xray.exe', 'sing-box.exe', 'geoip.dat', 'geosite.dat') {
        if (-not (Test-Path "$CoreDir\$f")) { throw "Missing $f in $CoreDir. Run tools\get-deps.ps1 first." }
        $d = "$app\core\$f"; if (-not (Test-Path $d) -or (Get-Item $d).Length -ne (Get-Item "$CoreDir\$f").Length) { Copy-Item "$CoreDir\$f" $d -Force }
    }
    Write-Host "Built EXray $version in out\app"
}
if ($Target -in 'setup', 'all') {
    $refs = @('System.Drawing', 'System.Windows.Forms', 'System.Xaml', 'WindowsBase', 'PresentationCore', 'PresentationFramework', 'UIAutomationTypes', 'System.IO.Compression', 'System.IO.Compression.FileSystem')
    $look = @("/win32manifest:`"$root\installer\setup.manifest`"", "/win32icon:`"$root\assets\exray.ico`"", "/resource:`"$root\assets\exray.ico`",exray.ico"); $info = New-Info 'Setup' 'EXray Setup'
    # The same program without the package inside is the uninstaller.
    Invoke-Csc "$out\app\Uninstall.exe" winexe (@(Get-Cs 'installer') + $info) $refs $look
    $zip = "$out\payload.zip"; if (Test-Path $zip) { Remove-Item $zip -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory("$out\app", $zip, 'Optimal', $false)
    $setup = "$out\EXray-Setup-$version.exe"
    Invoke-Csc $setup winexe (@(Get-Cs 'installer') + $info) $refs ($look + "/resource:`"$zip`",payload.zip")
    Write-Host "Built $([IO.Path]::GetFileName($setup)) ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)"
}
