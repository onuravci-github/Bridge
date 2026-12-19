param(
    [switch]$NoTests,          # leave the local self-test code out (Package.cmd uses this)
    [string]$OutDir = ''       # default: App\
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if ($env:NoTests -eq 'true') { $NoTests = $true }
# The exe always goes to Bridge\App\Bridge.exe (not in git)
$out = if ($OutDir) { $OutDir } else { Join-Path $root 'App' }
New-Item -ItemType Directory -Force $out | Out-Null

# ---- icon: src\app.ico is the Creaps icon (from _Brand\icons\Bridge), kept in the repo; nothing is drawn here
$icoPath = Join-Path $root 'src\app.ico'
if (-not (Test-Path $icoPath)) { throw "src\app.ico is missing" }

# ---- compile with the .NET Framework compiler built into Windows (C# 5, no extra runtime needed)
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$refs = 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'System.ServiceProcess.dll', 'System.Security.dll', 'Microsoft.CSharp.dll', 'System.Management.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll' | ForEach-Object { "/r:$fw\$_" }
$srcs = @(Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName })
$defines = @()
# Tests\ is local only (not in git). Without it, or with -NoTests, the app builds without any test code.
$tests = Join-Path $root 'Tests'
if (-not $NoTests -and (Test-Path $tests)) {
    $srcs += @(Get-ChildItem $tests -Filter *.cs | ForEach-Object { $_.FullName })
    $defines += '/define:LOCAL_TESTS'
}
$res = @('en', 'tr' | ForEach-Object { "/resource:$root\Localization\Strings.$_.txt,Bridge.Strings.$_.txt" })
$res += "/resource:$icoPath,Bridge.app.ico"   # window, tray and notification icons at their exact sizes
$exe = Join-Path $out 'Bridge.exe'
& $csc /nologo /target:winexe /optimize+ /codepage:65001 /platform:anycpu "/win32icon:$icoPath" "/out:$exe" @defines @refs @res @srcs
if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
Write-Host ("Built $exe" + $(if ($defines.Count) { ' (with local tests)' } else { ' (no tests)' }))
