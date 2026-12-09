<div align="center">

<img src="docs/mascotte.png" width="150" alt="La mascotte TempGauge">

# TempGauge

**Un petit avatar dans ta barre des tâches qui te dit, en mots simples, comment va ton ordi.**

Il chauffe ? Trop d'onglets ouverts ? Ton SSD s'use ? La mascotte te le montre, t'explique pourquoi et te dit quoi faire.

![Windows 10 et 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows&logoColor=white)
![C#](https://img.shields.io/badge/C%23-.NET%20Framework%204.8-512BD4?logo=dotnet&logoColor=white)
![Licence MIT](https://img.shields.io/badge/licence-MIT-green)
![En français](https://img.shields.io/badge/langue-fran%C3%A7ais-blue)

<img src="docs/demo.png" alt="Les 6 humeurs de la mascotte : tout va bien, je travaille fort, trop d'onglets, j'ai chaud, SSD en danger, dodo">

</div>

## Pourquoi

J'ai déjà perdu des fichiers quand un SSD a lâché sans prévenir. Les outils qui surveillent l'ordi existent,
mais ils affichent des dizaines de chiffres que personne ne comprend.
TempGauge fait l'inverse : **une seule petite tête**, qui change d'humeur, et une phrase claire quand tu cliques dessus.

<div align="center">
<img src="docs/bulles.png" width="820" alt="Exemples de bulles : trop d'onglets ouverts, j'ai chaud, ton disque s'use">
</div>

## Installer (2 minutes)

1. **Télécharge** : bouton vert **Code** > **Download ZIP**, puis extrais le dossier (clic droit > Extraire tout).
2. **Double-clique sur `installer.cmd`**, puis accepte l'invite de Windows (« Voulez-vous autoriser… » > Oui).
3. **C'est tout.** La mascotte apparaît près de l'horloge et redémarre toute seule avec Windows.

> Il faut Windows 10 ou 11 (64 bits). L'installation télécharge deux composants depuis GitHub
> (voir [Sécurité](#sécurité)). Si la mascotte n'apparaît pas, regarde dans les icônes cachées (flèche **^**).

## Les 6 humeurs

| Ce que tu vois | Ce que ça veut dire | Exemple de conseil |
|---|---|---|
| Elle respire doucement | **Tout va bien** | Rien à faire ! |
| Gouttes de sueur | **Je travaille fort** : un programme fait forcer le processeur | « Chrome utilise beaucoup le processeur : ferme les onglets que tu n'utilises plus. » |
| Fenêtres qui tournent | **Trop de choses ouvertes** : la mémoire est presque pleine | « Ferme les onglets de Chrome que tu n'utilises plus. » |
| Joues rouges et vapeur | **J'ai chaud !** | « Pose l'ordi sur une table pour que l'air passe. » |
| Panneau jaune « ! » | **Alerte** : SSD usé ou en mauvaise santé, ou surchauffe qui dure | « Copie tes fichiers importants maintenant. » |
| Yeux fermés et « Z » | **Dodo** : personne n'a touché l'ordi depuis 10 minutes | Rien à faire. |

- **Survol** : une phrase courte, par exemple « Tout va bien · 58 °C ».
- **Clic** : une carte explique la situation en quatre temps : **État** (le titre), **C'est quoi** (le terme technique en mots de tous les jours), **Cause** et **Solution**. La barre de couleur sur le côté suit l'humeur, et la carte suit le thème clair ou sombre de Windows. **Détails** déplie les chiffres, rangés par sections.
- **Notification** : seulement pour les vraies urgences, au plus une fois aux 6 heures pour la même.
- La mascotte traduit les noms techniques : `node` devient « ton projet de programmation »,
  `MsMpEng` devient « l'antivirus de Windows (il fait un scan) ».

## Sécurité

Avant d'installer un programme trouvé sur internet, c'est normal de se poser des questions. Voici ce que fait TempGauge :

- **Il demande les droits administrateur une seule fois**, à l'installation. Windows ne laisse lire la température
  du processeur qu'avec un pilote système. Ensuite, une tâche planifiée le lance à l'ouverture de session.
- **Il installe le pilote [PawnIO](https://github.com/namazso/PawnIO.Setup)**, signé par son auteur.
  C'est le même pilote qu'utilisent Libre Hardware Monitor et FanControl.
- **Il ne télécharge que depuis GitHub**, dans les dépôts officiels, et vérifie chaque fichier
  (empreinte SHA-256 ou signature numérique) : voir [`get-libs.ps1`](get-libs.ps1) et [THIRD-PARTY.md](THIRD-PARTY.md).
- **Il ne change aucun réglage** : pas de BIOS, pas de plan d'alimentation, pas de ventilateurs. Il ne fait que lire.
- **Il n'envoie rien sur internet** après l'installation.
- **Tout le code est ici**, environ 700 lignes de C# dans [`src/TempGauge.cs`](src/TempGauge.cs). Le programme est compilé
  sur ton ordi pendant l'installation, avec le compilateur fourni avec Windows.

## Désinstaller

Double-clique sur **`desinstaller.cmd`** (ou lance `C:\Program Files\TempGauge\desinstaller.cmd`).
Le script retire la tâche planifiée, le programme et le pilote PawnIO, puis affiche ce qui reste : tout doit être à `False`.

<details>
<summary><b>Le SSD : ce qui est surveillé</b></summary>

1. **Santé selon Windows** : bonne, avertissement ou en panne.
2. **Usure** : le pourcentage de la durée de vie prévue déjà utilisé (alerte à 90 %). Ça monte lentement, de quelques pour cent par année.
3. **Réserve** : les zones de secours qui remplacent les zones usées. Si elles sont épuisées, il y a alerte.
4. **Température** : alerte à 70 °C.

Aucun outil ne peut prévoir un court-circuit soudain : garde toujours une copie de tes fichiers importants ailleurs.
</details>

<details>
<summary><b>Changer les seuils</b></summary>

Les seuils sont dans `C:\Program Files\TempGauge\TempGauge.ini`. Ouvre le Bloc-notes **en tant qu'administrateur** pour l'enregistrer :

```ini
GreenMax=70        ; processeur jusqu'à cette température (°C) : calme
RedMin=90          ; processeur à partir de cette température : « J'ai chaud ! »
CpuAlertC=95       ; processeur à cette température pendant 30 s : alerte et notification
CpuBusyPct=70      ; processeur occupé en moyenne à ce pourcentage : « Je travaille fort »
RamHighPct=85      ; mémoire utilisée à ce pourcentage : « Trop de choses ouvertes »
SsdHotC=65         ; SSD à cette température : « J'ai chaud ! »
SsdAlertC=70       ; SSD à cette température : alerte et notification
SsdWearAlertPct=90 ; usure du SSD : alerte et notification
IdleMinutes=10     ; minutes sans clavier ni souris : dodo
```

Ensuite : clic droit sur la mascotte > **Quitter**, puis dans PowerShell :

```powershell
Start-ScheduledTask -TaskName TempGauge
```
</details>

<details>
<summary><b>Comment l'avatar a été fait</b></summary>

1. Une photo transformée en portrait style Memoji avec [Meshy](https://www.meshy.ai) : [`mascotte/memoji_reference.png`](mascotte/memoji_reference.png).
2. Un modèle 3D fait à partir du portrait avec [Tripo](https://www.tripo3d.ai) : [`mascotte/modele/alec_memoji.glb`](mascotte/modele/alec_memoji.glb).
3. [Blender](https://www.blender.org), piloté par script :
   - [`mascotte/finition.py`](mascotte/finition.py) : peau, reflets dans les yeux, éclairage ;
   - [`mascotte/etats.py`](mascotte/etats.py) : les 6 humeurs animées, 24 images chacune, en grand pour la bulle
     et en gros plan pour l'icône (sueur, fenêtres, vapeur, panneau, yeux fermés, « Z »).
4. [`mascotte/vitrine.ps1`](mascotte/vitrine.ps1) fabrique les images animées de cette page (PNG animés).

Tu veux ta propre tête ? Remplace le modèle 3D, puis relance `finition.py` et `etats.py` dans Blender.
</details>

<details>
<summary><b>Pour les développeurs</b></summary>

| Fichier | Rôle |
|---|---|
| `src/TempGauge.cs` | Tout le programme : mesures, décision de l'humeur, textes, icône animée, bulle |
| `get-libs.ps1` | Télécharge et vérifie Libre Hardware Monitor et PawnIO dans `lib\` |
| `build.ps1` | Compile `bin\TempGauge.exe` avec `csc.exe` (.NET Framework 4.8, déjà dans Windows), sans SDK |
| `install.ps1` / `uninstall.ps1` | Installation dans `C:\Program Files\TempGauge` et tâche planifiée / désinstallation complète |
| `images/` | Les 6 humeurs × 24 images (bulle) ; `images/icone/` : gros plan pour la barre des tâches |

Tester sans installer, après `build.ps1` :

```powershell
bin\TempGauge.exe --etat chaud --bulle     # une humeur de démonstration, bulle ouverte
bin\TempGauge.exe --capture C:\temp\bulles # enregistre la bulle de chaque humeur en image
bin\TempGauge.exe --dump capteurs.txt      # liste tous les capteurs lus
```

Le programme utilise environ 1 % d'un cœur de processeur et 90 Mo de mémoire.
Il a été testé sur un Lenovo ThinkPad E16 Gen 1 (Intel Core i5-1335U, Windows 11).
D'autres ordinateurs devraient fonctionner, mais n'ont pas encore été testés : les retours sont les bienvenus dans les *Issues*.
</details>

## Licence

Code sous licence [MIT](LICENSE). Libre Hardware Monitor et PawnIO appartiennent à leurs auteurs : voir [THIRD-PARTY.md](THIRD-PARTY.md).
« Memoji » est une marque d'Apple ; ce projet n'est pas lié à Apple.
