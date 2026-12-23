param(
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"

$Root = $PSScriptRoot
$DistDir = Join-Path $Root "dist"
$AssetsDir = Join-Path $Root "assets"
$OutExe = Join-Path $DistDir "SilentRDP.exe"
$OutSetup = Join-Path $DistDir "SilentRDP-Setup.exe"
$ChecksumsPath = Join-Path $DistDir "checksums.txt"
$IconPath = Join-Path $AssetsDir "app.ico"
$ManifestPath = Join-Path $Root "app.manifest"
$VersionFile = Join-Path $Root "VERSION"

if ([string]::IsNullOrWhiteSpace($Version)) {
    if (Test-Path $VersionFile) {
        $Version = (Get-Content $VersionFile -Raw).Trim()
    } else {
        $Version = "1.0.0"
    }
}
$CleanVer = $Version.TrimStart('v', 'V')
if ($CleanVer -notmatch '^(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$' -or
    ($CleanVer.Split('.') | Where-Object { [int]$_ -gt 65534 })) {
    throw "Invalid release version."
}
$AssemblyVer = "$CleanVer.0"

New-Item -ItemType Directory -Force -Path $DistDir, $AssetsDir | Out-Null

# 1. Generate a crisp modern app icon if missing
if (-not (Test-Path $IconPath)) {
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap(64, 64)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = 14
    $path.AddArc(2, 2, $r*2, $r*2, 180, 90)
    $path.AddArc(62-$r*2, 2, $r*2, $r*2, 270, 90)
    $path.AddArc(62-$r*2, 62-$r*2, $r*2, $r*2, 0, 90)
    $path.AddArc(2, 62-$r*2, $r*2, $r*2, 90, 90)
    $path.CloseFigure()

    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Point(0,0)),
        (New-Object System.Drawing.Point(64,64)),
        [System.Drawing.Color]::FromArgb(255, 30, 58, 138),
        [System.Drawing.Color]::FromArgb(255, 15, 23, 42)
    )
    $g.FillPath($bgBrush, $path)

    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 96, 165, 250), 3.5)
    $g.DrawRectangle($pen, 13, 15, 38, 25)
    $g.DrawLine($pen, 26, 46, 38, 46)
    $g.DrawLine($pen, 32, 40, 32, 46)

    $dotBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 34, 197, 94))
    $g.FillEllipse($dotBrush, 41, 20, 6, 6)

    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBytes = $ms.ToArray()
    $ms.Dispose()
    $bmp.Dispose()

    $fs = [System.IO.File]::Create($IconPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]1)
    $bw.Write([Byte]64)
    $bw.Write([Byte]64)
    $bw.Write([Byte]0)
    $bw.Write([Byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngBytes.Length)
    $bw.Write([UInt32]22)
    $bw.Write($pngBytes)
    $bw.Close()
    $fs.Close()
}

# 2. Locate Roslyn C# compiler (VS 2022 / VS 2026 / BuildTools / GitHub Actions runner)
$csc = $null
$vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
if (Test-Path $vswhere) {
    $csc = & $vswhere -latest -products * -find "MSBuild\**\Bin\Roslyn\csc.exe" 2>$null | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $csc) {
    $globCandidates = @(
        "C:\Program Files\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe",
        "C:\Program Files (x86)\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe"
    ) | ForEach-Object { Get-Item $_ -ErrorAction SilentlyContinue } | Sort-Object FullName -Descending | Select-Object -ExpandProperty FullName
    $csc = $globCandidates | Select-Object -First 1
}
if (-not $csc) {
    throw "Roslyn C# compiler (csc.exe) not found. Install Visual Studio or Visual Studio Build Tools."
}

$fxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"

# 3. Generate shared AssemblyInfo for versioned binaries
$genInfoApp = Join-Path $DistDir "AssemblyInfo.App.cs"
@"
using System.Reflection;
[assembly: AssemblyTitle("SilentRDP")]
[assembly: AssemblyDescription("Тихий однооконный масштабируемый RDP-клиент для Windows")]
[assembly: AssemblyProduct("SilentRDP")]
[assembly: AssemblyCompany("zloyBarsuk12")]
[assembly: AssemblyVersion("$AssemblyVer")]
[assembly: AssemblyFileVersion("$AssemblyVer")]
[assembly: AssemblyInformationalVersion("$CleanVer")]
"@ | Set-Content -Path $genInfoApp -Encoding UTF8

$genInfoSetup = Join-Path $DistDir "AssemblyInfo.Setup.cs"
@"
using System.Reflection;
[assembly: AssemblyTitle("SilentRDP Setup")]
[assembly: AssemblyDescription("Установщик и обновлялка SilentRDP")]
[assembly: AssemblyProduct("SilentRDP")]
[assembly: AssemblyCompany("zloyBarsuk12")]
[assembly: AssemblyVersion("$AssemblyVer")]
[assembly: AssemblyFileVersion("$AssemblyVer")]
[assembly: AssemblyInformationalVersion("$CleanVer")]
"@ | Set-Content -Path $genInfoSetup -Encoding UTF8

# 4. Build SilentRDP.exe
$appSources = @(Get-ChildItem -Path (Join-Path $Root "src") -Filter "*.cs" -Recurse | ForEach-Object { $_.FullName }) + $genInfoApp
$appArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/out:$OutExe",
    "/win32manifest:$ManifestPath",
    "/win32icon:$IconPath",
    "/lib:$fxDir",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.Security.dll",
    "/r:System.Runtime.Serialization.dll",
    "/r:System.Xml.dll"
) + $appSources

Write-Host "Building SilentRDP v$CleanVer with: $csc"
& $csc @appArgs
if ($LASTEXITCODE -ne 0) { throw "SilentRDP.exe compilation failed ($LASTEXITCODE)" }

# 5. Build SilentRDP-Setup.exe embedding SilentRDP.exe as a resource
$setupSources = @(
    (Join-Path $Root "installer\InstallerProgram.cs"),
    $genInfoSetup
)
$setupArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/out:$OutSetup",
    "/win32manifest:$ManifestPath",
    "/win32icon:$IconPath",
    "/resource:$OutExe,SilentRDP.exe",
    "/lib:$fxDir",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll"
) + $setupSources

Write-Host "Building SilentRDP-Setup.exe v$CleanVer..."
& $csc @setupArgs
if ($LASTEXITCODE -ne 0) { throw "SilentRDP-Setup.exe compilation failed ($LASTEXITCODE)" }

# Clean temporary generated AssemblyInfo files from dist/
Remove-Item $genInfoApp, $genInfoSetup -Force -ErrorAction SilentlyContinue

# 6. Generate SHA-256 checksums for GitHub Release verification
$hashExe = (Get-FileHash $OutExe -Algorithm SHA256).Hash.ToLowerInvariant()
$hashSetup = (Get-FileHash $OutSetup -Algorithm SHA256).Hash.ToLowerInvariant()
@(
    "$hashExe  SilentRDP.exe",
    "$hashSetup  SilentRDP-Setup.exe"
) | Set-Content -Path $ChecksumsPath -Encoding ASCII

$exeKb = [Math]::Round((Get-Item $OutExe).Length / 1KB, 1)
$setupKb = [Math]::Round((Get-Item $OutSetup).Length / 1KB, 1)
Write-Host "Build succeeded (v$CleanVer):"
Write-Host "  Portable : $OutExe ($exeKb KB)"
Write-Host "  Installer: $OutSetup ($setupKb KB)"
Write-Host "  Checksums: $ChecksumsPath"
