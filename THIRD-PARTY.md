# Logiciels d'autres auteurs

Le code de TempGauge est sous licence MIT (fichier `LICENSE`).
TempGauge se sert des logiciels suivants. Ils **ne sont pas inclus** dans ce dépôt :
`get-libs.ps1` les télécharge au moment de l'installation, depuis les dépôts GitHub officiels de leurs auteurs,
et vérifie qu'ils n'ont pas été modifiés.

| Logiciel | Rôle dans TempGauge | Source officielle | Vérification |
|---|---|---|---|
| Libre Hardware Monitor 0.9.6 (`LibreHardwareMonitorLib.dll` et ses dépendances) | Lire les températures du processeur et l'état du SSD | [github.com/LibreHardwareMonitor/LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (licence MPL 2.0) | Empreinte SHA-256 du zip |
| PawnIO 2.2.0 (`PawnIO_setup.exe`) | Pilote signé qui donne accès aux capteurs du processeur | [github.com/namazso/PawnIO.Setup](https://github.com/namazso/PawnIO.Setup) | Signature numérique de namazso |

Chaque logiciel reste sous la licence de son auteur. Consulte leurs dépôts pour les conditions exactes.

## Outils qui ont servi à faire l'avatar

- **Meshy** (meshy.ai) : portrait de style Memoji à partir d'une photo.
- **Tripo** (tripo3d.ai) : modèle 3D à partir du portrait.
- **Blender** (blender.org) : finition et rendu des images animées (`mascotte\finition.py`, `mascotte\etats.py`).

« Memoji » est une marque d'Apple. TempGauge n'est pas lié à Apple : le mot décrit seulement le style de l'avatar.
