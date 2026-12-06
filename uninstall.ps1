# Desinstalle completement TempGauge : tache planifiee, dossier Program Files, pilote PawnIO.
# Demande une invite UAC. Option -KeepPawnIO pour garder le pilote (s'il sert a un autre logiciel,
# ex. Libre Hardware Monitor ou FanControl).
param([switch]$KeepPawnIO, [string]$Log)
$ErrorActionPreference = 'Continue'
if (-not $Log) { $Log = Join-Path $env:TEMP 'TempGauge-uninstall.log' }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) {
    # Copie temporaire du script, car il supprime son propre dossier.
    $tmp = Join-Path $env:TEMP 'TempGauge-uninstall.ps1'
    Copy-Item $PSCommandPath $tmp -Force
    $a = @('-NoProfile','-ExecutionPolicy','Bypass','-File',"`"$tmp`"",'-Log',"`"$Log`"")
    if ($KeepPawnIO) { $a += '-KeepPawnIO' }
    $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList $a
    Get-Content $Log -ErrorAction SilentlyContinue
    exit $p.ExitCode
}

Start-Transcript -Path $Log -Force | Out-Null
$dest = Join-Path $env:ProgramFiles 'TempGauge'

# 1. Tache planifiee
if (Get-ScheduledTask -TaskName 'TempGauge' -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName 'TempGauge' -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName 'TempGauge' -Confirm:$false
    Write-Host "Tache planifiee 'TempGauge' supprimee."
} else { Write-Host "Tache planifiee absente." }

# 2. Processus
Get-Process TempGauge -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1

# 3. Pilote PawnIO (avant de supprimer le dossier qui contient son desinstalleur)
if (-not $KeepPawnIO) {
    $setup = Join-Path $dest 'lib\PawnIO_setup.exe'
    if (Test-Path $setup) {
        $tmpSetup = Join-Path $env:TEMP 'PawnIO_setup.exe'
        Copy-Item $setup $tmpSetup -Force
        $p = Start-Process $tmpSetup -ArgumentList '-uninstall','-silent' -Wait -PassThru
        Write-Host "PawnIO desinstalle (code $($p.ExitCode))."
        Remove-Item $tmpSetup -Force -ErrorAction SilentlyContinue
    } else {
        Write-Host "Desinstalleur PawnIO introuvable : passer par Parametres > Applications > PawnIO."
    }
} else { Write-Host "Pilote PawnIO conserve (-KeepPawnIO)." }

# 4. Dossier
if (Test-Path $dest) { Remove-Item $dest -Recurse -Force; Write-Host "Dossier $dest supprime." }

Write-Host "Restant : tache=$([bool](Get-ScheduledTask -TaskName TempGauge -ErrorAction SilentlyContinue)) dossier=$(Test-Path $dest) PawnIO=$([bool](Get-Service PawnIO -ErrorAction SilentlyContinue))"
Write-Host "DESINSTALLATION TERMINEE"
Stop-Transcript | Out-Null
