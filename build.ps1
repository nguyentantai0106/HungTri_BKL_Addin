param(
    [string]$AutoCadDir = "",
    [switch]$RebuildLoader
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

if ([string]::IsNullOrEmpty($AutoCadDir)) {
    $candidates = @(
        "C:\Program Files\Autodesk\AutoCAD 2024",
        "C:\Program Files\Autodesk\AutoCAD 2023",
        "C:\Program Files\Autodesk\AutoCAD 2022",
        "C:\Program Files\Autodesk\AutoCAD 2021",
        "C:\Program Files\Autodesk\AutoCAD 2020",
        "C:\Program Files\Autodesk\AutoCAD 2019"
    )
    foreach ($c in $candidates) {
        if (Test-Path (Join-Path $c "accoremgd.dll")) {
            $AutoCadDir = $c
            break
        }
    }
}

if ([string]::IsNullOrEmpty($AutoCadDir) -or -not (Test-Path (Join-Path $AutoCadDir "accoremgd.dll"))) {
    throw "Khong tim thay thu muc AutoCAD 2021-2024 chua accoremgd.dll."
}

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "Khong tim thay csc.exe (.NET Framework 4.8)."
}

$bundleContents = Join-Path $root "dist\HungTri_BKL.bundle\Contents"
$objDir = Join-Path $root "obj"
New-Item -ItemType Directory -Force -Path $bundleContents, $objDir | Out-Null

$loaderDll = Join-Path $bundleContents "HungTri.BklLoader.dll"
$coreDll = Join-Path $bundleContents "HungTri.BklCore.dll"
$logoPath = Join-Path $root "Resources\hungtri_logo.png"

# 1. Build Thin Loader (only when missing or -RebuildLoader requested)
if ($RebuildLoader -or -not (Test-Path $loaderDll)) {
    Write-Host "Dang bien dich HungTri.BklLoader.dll (Hot-Reload Loader)..." -ForegroundColor Yellow
    $loaderSrc = Join-Path $root "loader\HungTriLoader.cs"
    & $csc /nologo /target:library /platform:x64 /optimize+ /utf8output `
        "/out:$loaderDll" `
        "/reference:$AutoCadDir\accoremgd.dll" `
        "/reference:$AutoCadDir\acdbmgd.dll" `
        "/reference:$AutoCadDir\acmgd.dll" `
        /reference:System.dll `
        /reference:System.Drawing.dll `
        /reference:System.Windows.Forms.dll `
        "$loaderSrc"
    if ($LASTEXITCODE -ne 0) { throw "Bien dich Loader that bai (exit code $LASTEXITCODE)." }
}

# 2. Generate unique auto-increment AssemblyVersion so CLR always loads fresh Hot-Reload bytes!
$now = Get-Date
$verRev = [int](($now.Hour * 3600 + $now.Minute * 60 + $now.Second) / 2)
$verBuild = $now.DayOfYear
$genVerPath = Join-Path $objDir "GeneratedCoreVersion.cs"
@"
using System.Reflection;
[assembly: AssemblyTitle("HungTri.BklCore")]
[assembly: AssemblyCompany("Công ty Cổ phần Công nghiệp Lạnh Hưng Trí")]
[assembly: AssemblyProduct("HungTri BKL Du Thau")]
[assembly: AssemblyVersion("2.1.$verBuild.$verRev")]
[assembly: AssemblyFileVersion("2.1.$verBuild.$verRev")]
"@ | Set-Content -Encoding UTF8 -Path $genVerPath

# Exclude old AssemblyInfo.cs, HungTriCommands.cs, and legacy WinForms UI files (now pure GPU-Accelerated WPF!)
$srcFiles = Get-ChildItem -Path (Join-Path $root "src") -Recurse -Filter "*.cs" |
    Where-Object {
        $_.Name -ne "AssemblyInfo.cs" -and
        $_.Name -ne "HungTriCommands.cs" -and
        $_.Name -ne "DarkControls.cs" -and
        $_.Name -ne "HungTriMainForm.cs"
    } |
    ForEach-Object { $_.FullName }
$srcFiles = @($srcFiles) + @($genVerPath)

$stagedCoreDll = Join-Path $objDir "HungTri.BklCore.dll"
Write-Host "Dang bien dich HungTri.BklCore.dll (v2.2.$verBuild.$verRev) — WPF GPU Zero-Lock Hot-Reload..." -ForegroundColor Cyan
& $csc /nologo /target:library /platform:x64 /optimize+ /utf8output `
    "/out:$stagedCoreDll" `
    "/reference:$AutoCadDir\accoremgd.dll" `
    "/reference:$AutoCadDir\acdbmgd.dll" `
    "/reference:$AutoCadDir\acmgd.dll" `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.IO.Compression.dll `
    /reference:System.IO.Compression.FileSystem.dll `
    /reference:System.Xml.dll `
    /reference:System.Web.Extensions.dll `
    /reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Xaml.dll `
    /reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationFramework.dll `
    /reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll `
    /reference:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll `
    "/resource:$logoPath,HungTri.BklAddin.Resources.hungtri_logo.png" `
    @srcFiles

if ($LASTEXITCODE -ne 0) {
    throw "Bien dich HungTri.BklCore.dll that bai (exit code $LASTEXITCODE)."
}

try {
    Copy-Item -Force $stagedCoreDll $coreDll
    Write-Host "DIST UPDATED -> $coreDll" -ForegroundColor Green
} catch {
    Write-Warning "Khong ghi de duoc $coreDll (file dang bi khoa): $($_.Exception.Message)"
}

# 3. Auto-push HungTri.BklCore.dll straight into installed %APPDATA% bundle -> triggers instant Hot-Reload in running AutoCAD!
$installedBundle = Join-Path $env:APPDATA "Autodesk\ApplicationPlugins\HungTri_BKL.bundle"
$installedCore = Join-Path $installedBundle "Contents\HungTri.BklCore.dll"
if (Test-Path (Join-Path $installedBundle "Contents")) {
    Copy-Item -Force $stagedCoreDll $installedCore
    Write-Host "HOT-RELOAD PUSHED -> $installedCore" -ForegroundColor Green
}

Write-Host "BUILD THANH CONG! (v2.1.$verBuild.$verRev)" -ForegroundColor Green
Write-Host "  - Loader : $loaderDll"
Write-Host "  - Core   : $coreDll"
