# Telecharge les bibliotheques de lecture des capteurs dans .\lib, uniquement depuis les depots GitHub officiels :
#   - Libre Hardware Monitor 0.9.6 (github.com/LibreHardwareMonitor) : empreinte SHA-256 verifiee ;
#   - installateur du pilote PawnIO 2.2.0 (github.com/namazso/PawnIO.Setup) : signature numerique namazso verifiee.
# Ces fichiers ne sont pas dans le depot TempGauge : ils appartiennent a leurs auteurs (voir THIRD-PARTY.md).
# -ZipPath / -PawnIOPath : utiliser un fichier deja telecharge au lieu de le telecharger.
param([string]$ZipPath, [string]$PawnIOPath)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$lib = Join-Path $PSScriptRoot 'lib'
New-Item -ItemType Directory -Force $lib | Out-Null

$LhmUrl  = 'https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/download/v0.9.6/LibreHardwareMonitor.zip'
$LhmHash = '086d9f1b5a99e643edc2cfaaac16051685b551e4c5ac0b32a57c58c0e529c001'
$PawnUrl = 'https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe'
$Dlls = 'LibreHardwareMonitorLib.dll', 'BlackSharp.Core.dll', 'DiskInfoToolkit.dll', 'HidSharp.dll', 'RAMSPDToolkit-NDD.dll',
        'System.Buffers.dll', 'System.Memory.dll', 'System.Numerics.Vectors.dll', 'System.Runtime.CompilerServices.Unsafe.dll'

# 1. Libre Hardware Monitor
if (-not $ZipPath) {
    $ZipPath = Join-Path $env:TEMP 'LibreHardwareMonitor-0.9.6.zip'
    Write-Host "Telechargement de Libre Hardware Monitor 0.9.6 (GitHub officiel)..."
    Invoke-WebRequest $LhmUrl -OutFile $ZipPath -UseBasicParsing
}
$h = (Get-FileHash $ZipPath -Algorithm SHA256).Hash.ToLower()
if ($h -ne $LhmHash) { throw "Empreinte inattendue pour LibreHardwareMonitor.zip ($h) : fichier refuse." }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($ZipPath)
try {
    foreach ($d in $Dlls) {
        $e = $zip.Entries | Where-Object { $_.FullName -eq $d }
        if (-not $e) { throw "$d absent du zip." }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($e, (Join-Path $lib $d), $true)
    }
} finally { $zip.Dispose() }
Write-Host "Libre Hardware Monitor : empreinte OK, $($Dlls.Count) fichiers dans lib\"

# 2. PawnIO
$dest = Join-Path $lib 'PawnIO_setup.exe'
if ($PawnIOPath) { Copy-Item $PawnIOPath $dest -Force }
else {
    Write-Host "Telechargement de l'installateur PawnIO 2.2.0 (GitHub officiel)..."
    Invoke-WebRequest $PawnUrl -OutFile $dest -UseBasicParsing
}
$sig = Get-AuthenticodeSignature $dest
if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=namazso') {
    Remove-Item $dest -Force
    throw "Signature de PawnIO_setup.exe invalide ($($sig.Status)) : fichier refuse."
}
Write-Host "PawnIO : signature namazso valide."
