# Installe TempGauge : pilote PawnIO, fichiers dans Program Files, tache planifiee a l'ouverture de session.
# Demande UNE invite UAC (s'eleve tout seul). Journal : %TEMP%\TempGauge-install.log
param([string]$ForUser, [string]$Log)
$ErrorActionPreference = 'Stop'
if (-not $ForUser) { $ForUser = "$env:USERDOMAIN\$env:USERNAME" }
if (-not $Log)     { $Log = Join-Path $env:TEMP 'TempGauge-install.log' }

# Premiere installation depuis le code source : telecharge les bibliotheques et compile, sans droits admin.
if (-not (Test-Path (Join-Path $PSScriptRoot 'bin\TempGauge.exe'))) {
    & (Join-Path $PSScriptRoot 'build.ps1')
}

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) {
    $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList @(
        '-NoProfile','-ExecutionPolicy','Bypass','-File',"`"$PSCommandPath`"",'-ForUser',"`"$ForUser`"",'-Log',"`"$Log`"")
    Get-Content $Log -ErrorAction SilentlyContinue
    exit $p.ExitCode
}

Start-Transcript -Path $Log -Force | Out-Null
try {
    $src  = $PSScriptRoot
    $dest = Join-Path $env:ProgramFiles 'TempGauge'
    $task = 'TempGauge'

    # 1. Pilote PawnIO (signe par namazso, fourni dans Libre Hardware Monitor 0.9.6)
    if (Get-Service -Name 'PawnIO' -ErrorAction SilentlyContinue) {
        Write-Host "PawnIO deja installe."
    } else {
        Write-Host "Installation du pilote PawnIO..."
        $pi = Start-Process (Join-Path $src 'lib\PawnIO_setup.exe') -ArgumentList '-install','-silent' -Wait -PassThru
        Write-Host "PawnIO_setup code de sortie : $($pi.ExitCode)"
        if ($pi.ExitCode -eq 3010) { Write-Warning "PawnIO demande un redemarrage." }
        elseif ($pi.ExitCode -ne 0) { throw "Echec installation PawnIO ($($pi.ExitCode))" }
    }
    Get-Service -Name 'PawnIO' -ErrorAction SilentlyContinue | Format-Table Name, Status, StartType | Out-String | Write-Host

    # 2. Fichiers
    Get-Process TempGauge -ErrorAction SilentlyContinue | Stop-Process -Force
    New-Item -ItemType Directory -Force $dest, "$dest\src", "$dest\lib" | Out-Null
    # Garde les seuils deja personnalises lors d'une reinstallation.
    $keepIni = Test-Path "$dest\TempGauge.ini"
    Get-ChildItem "$src\bin" | Where-Object { -not ($keepIni -and $_.Name -eq 'TempGauge.ini') } | Copy-Item -Destination $dest -Recurse -Force
    # Nouveaux reglages de la mascotte : ajoutes a un INI deja personnalise, sans toucher aux valeurs existantes.
    if ($keepIni) {
        $have = (Get-Content "$dest\TempGauge.ini") -replace '=.*','' | ForEach-Object { $_.Trim().ToLower() }
        $add = Get-Content "$src\bin\TempGauge.ini" | Where-Object { $_ -match '^\s*(\w+)\s*=' -and $have -notcontains $Matches[1].ToLower() }
        if ($add) { Add-Content "$dest\TempGauge.ini" $add -Encoding UTF8 }
    }
    Copy-Item "$src\README.md", "$src\uninstall.ps1", "$src\install.ps1", "$src\build.ps1" $dest -Force
    foreach ($f in 'get-libs.ps1', 'desinstaller.cmd', 'LICENSE', 'THIRD-PARTY.md') {
        if (Test-Path "$src\$f") { Copy-Item "$src\$f" $dest -Force } }
    Copy-Item "$src\src\*" "$dest\src" -Force
    Copy-Item "$src\lib\*" "$dest\lib" -Force
    # De quoi refaire l'avatar et ses images : portrait, modele 3D, scripts Blender, images des etats.
    New-Item -ItemType Directory -Force "$dest\images", "$dest\images\icone", "$dest\mascotte\modele" | Out-Null
    Copy-Item "$src\images\*.png" "$dest\images" -Force
    Copy-Item "$src\images\icone\*.png" "$dest\images\icone" -Force
    foreach ($f in 'finition.py', 'etats.py', 'icones.ps1', 'planche_etats.ps1', 'memoji_reference.png') {
        if (Test-Path "$src\mascotte\$f") { Copy-Item "$src\mascotte\$f" "$dest\mascotte" -Force } }
    if (Test-Path "$src\mascotte\modele\alec_memoji.glb") { Copy-Item "$src\mascotte\modele\alec_memoji.glb" "$dest\mascotte\modele" -Force }
    Write-Host "Fichiers copies dans $dest"

    # 3. Tache planifiee : a l'ouverture de session de $ForUser, droits eleves, sans limite de duree.
    $action    = New-ScheduledTaskAction -Execute "$dest\TempGauge.exe" -WorkingDirectory $dest
    $trigger   = New-ScheduledTaskTrigger -AtLogOn -User $ForUser
    $principal = New-ScheduledTaskPrincipal -UserId $ForUser -LogonType Interactive -RunLevel Highest
    $settings  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
                   -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -StartWhenAvailable
    Register-ScheduledTask -TaskName $task -Action $action -Trigger $trigger -Principal $principal `
        -Settings $settings -Description 'Jauge de temperature CPU/SSD dans la zone de notification (TempGauge).' -Force | Out-Null
    Write-Host "Tache planifiee '$task' creee pour $ForUser."

    # 4. Demarrage immediat
    Start-ScheduledTask -TaskName $task
    Start-Sleep -Seconds 3
    Get-Process TempGauge -ErrorAction SilentlyContinue | Format-Table Id, @{n='RAM (Mo)';e={[math]::Round($_.WorkingSet64/1MB,1)}} | Out-String | Write-Host
    Write-Host "INSTALLATION OK"
} catch {
    Write-Host "ERREUR : $_"
    Stop-Transcript | Out-Null
    exit 1
}
Stop-Transcript | Out-Null
