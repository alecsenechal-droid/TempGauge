# Compile TempGauge.exe avec le compilateur C# fourni avec Windows (.NET Framework 4.x).
# Aucun SDK a installer. Resultat dans .\bin
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$lib  = Join-Path $root 'lib'
$bin  = Join-Path $root 'bin'
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fx   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'

if (-not (Test-Path "$lib\LibreHardwareMonitorLib.dll") -or -not (Test-Path "$lib\PawnIO_setup.exe")) {
    & (Join-Path $root 'get-libs.ps1')
}
New-Item -ItemType Directory -Force $bin | Out-Null
& $csc /nologo /target:winexe /optimize+ /platform:x64 `
    /out:"$bin\TempGauge.exe" `
    /win32manifest:"$root\src\app.manifest" `
    /reference:"$lib\LibreHardwareMonitorLib.dll" `
    /reference:"$fx\System.Windows.Forms.dll" `
    /reference:"$fx\System.Drawing.dll" `
    /reference:"$fx\System.Management.dll" `
    /reference:"$fx\System.Core.dll" `
    "$root\src\TempGauge.cs"
if ($LASTEXITCODE -ne 0) { throw "Echec de compilation" }

Copy-Item "$root\src\TempGauge.exe.config" $bin -Force
Get-ChildItem $lib -Filter *.dll | Copy-Item -Destination $bin -Force
Copy-Item "$root\TempGauge.ini" $bin -Force
# images de la mascotte (6 etats x 24 images, rendues dans Blender par mascotte\etats.py ; icone\ = cadrage serre pour la barre des taches)
New-Item -ItemType Directory -Force "$bin\mascotte", "$bin\mascotte\icone" | Out-Null
Copy-Item "$root\images\*.png" "$bin\mascotte" -Force
Copy-Item "$root\images\icone\*.png" "$bin\mascotte\icone" -Force
Write-Host "OK -> $bin"
