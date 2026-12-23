$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
Set-Location $root
$csc = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -find "MSBuild\**\Bin\Roslyn\csc.exe" | Select-Object -First 1
# Compile isolated copies so the test cannot load real profiles, connect or save.
$main = Get-Content src/UI/MainForm.cs -Raw
$main = $main.Replace('ConfigStore.Save(_config);','').Replace('targetSession.ConnectProfile(profile);','throw new Exception("Unexpected connection");')
if ($main -match 'ConfigStore\.|\.ConnectProfile\(') {throw 'Isolation check failed'}
New-Item -ItemType Directory -Force dist | Out-Null
Set-Content dist/TestMainForm.cs $main -Encoding utf8
$sources = (Get-ChildItem src -Recurse -Filter *.cs | Where-Object Name -ne MainForm.cs).FullName
& $csc /nologo /target:exe /main:RestoreTest /out:dist/RestoreTest.exe /r:System.Runtime.Serialization.dll /r:System.Security.dll @sources dist/TestMainForm.cs tests/RestoreTest.cs
if ($LASTEXITCODE) {throw 'Compilation failed'}
& ./dist/RestoreTest.exe
if ($LASTEXITCODE) {throw 'Restore test failed'}
