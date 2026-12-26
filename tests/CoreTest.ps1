$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
Set-Location $root
$csc = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -find "MSBuild\**\Bin\Roslyn\csc.exe" | Select-Object -First 1
New-Item -ItemType Directory -Force dist | Out-Null
$sources = @(Get-ChildItem src -Recurse -Filter *.cs | ForEach-Object FullName)
& $csc /nologo /target:exe /main:CoreTest /out:dist/CoreTest.exe /r:System.Runtime.Serialization.dll /r:System.Security.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll @sources installer/InstallerProgram.cs tests/CoreTest.cs
if ($LASTEXITCODE) {throw 'Compilation failed'}
& ./dist/CoreTest.exe
if ($LASTEXITCODE) {throw 'Core tests failed'}
