<p align="center"><b>Français</b> · <a href="README.en.md">English</a></p>

<h1 align="center"><img src="../assets/perlia-logo.png" alt="" width="72"><br>Perlia</h1>

<p align="center"><b>Une IA privée qui tourne chez vous, sur une carte graphique AMD.</b><br>
Un programme Windows pour discuter, lire vos documents, regarder vos photos et travailler dans vos dossiers.<br>
Sans compte, sans abonnement, sans CUDA.</p>

<p align="center">
  <a href="https://github.com/ulrikadam/perlia/releases/latest"><img src="https://img.shields.io/github/v/release/ulrikadam/perlia?label=version&color=0f6e5c" alt="Dernière version"></a>
  <img src="https://img.shields.io/badge/Windows-11-0f6e5c" alt="Windows 11">
  <img src="https://img.shields.io/badge/AMD%20Radeon-Vulkan%201.3-0f6e5c" alt="AMD Radeon, Vulkan 1.3">
  <a href="../LICENSE"><img src="https://img.shields.io/badge/licence-Apache%202.0-0f6e5c" alt="Licence Apache 2.0"></a>
</p>

<p align="center">
  <a href="https://github.com/ulrikadam/perlia/releases/latest"><b>⬇ Télécharger pour Windows</b></a> ·
  <a href="#installer">Installer</a> ·
  <a href="#ce-quil-faut">Ce qu’il faut</a> ·
  <a href="#vos-données">Vos données</a> ·
  <a href="#questions-fréquentes">Questions</a>
</p>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-photo-fr-dark.png">
  <img src="../assets/perlia-photo-fr-light.png" alt="Perlia lit la photo d’un ticket de caisse, met les trois articles les plus chers dans un tableau et vérifie le total" width="100%">
</picture>

Perlia fait tourner **Qwen4-35B-A3B**, un grand modèle de langage, directement sur votre PC. Vos questions, vos documents et vos images y restent. Toutes les images de cette page montrent de vraies réponses du modèle, sur des documents inventés.

## À vitesse réelle

<img src="../assets/perlia-film-fr.gif" alt="Une question posée à Perlia, puis la réponse qui s’écrit en quelques secondes avec un tableau" width="100%">

Filmé sur une Radeon RX 7800 XT 16 Go, sans accélération de l’image.

## Un petit site, du premier mot à la correction

<img src="../assets/perlia-site-fr.gif" alt="On demande à Perlia un livre d’or en PHP. Il écrit la page, attend l’accord, lance un petit serveur et ouvre le site. On signe le livre, puis Perlia change la couleur et la place de la date." width="100%">

Perlia écrit le site, le lance sur le PC, puis le corrige. Les moments où le modèle écrit sont accélérés, et l’image dit de combien. PHP était déjà installé sur ce PC.

## Ce que vous pouvez faire

### Lui confier un dossier

Le modèle range, renomme, corrige et crée des fichiers, Word et Excel compris. **Il montre chaque changement et attend votre accord.** Tout changement qu’il fait ainsi peut être annulé.

**Il demande avant de créer.** « Crée-moi un petit jeu » laisse beaucoup de choix ouverts : Perlia vous demande où vous y jouerez et ce que vous voulez, et vous cliquez sur vos réponses. Une page web s’ouvre ensuite d’elle-même dans une fenêtre, sans Internet, et s’enregistre d’un clic. Il n’y a rien à installer.

**Il lance et essaie ce qu’il écrit.** PHP, Node, npm, git, Python : le modèle lance ces programmes dans votre dossier, lit les erreurs et corrige. Un site en PHP s’ouvre dans sa propre fenêtre. **Perlia vous montre chaque commande et attend votre accord**, ou vous l’autorisez pour toute la discussion. Ce qui peut effacer des fichiers ou changer Windows est signalé et redemandé. **Perlia copie le dossier avant chaque programme** : vous voyez ce qu’il y a changé, et vous pouvez l’annuler. Ces programmes ont les mêmes droits que vous sur le PC, et ce qu’ils font hors du dossier ou sur Internet ne s’annule pas : lisez avant d’accepter.

**Les pages web qu’il écrit sont essayées.** Après votre accord, Perlia ouvre la page dans un navigateur caché, sans Internet, clique sur les boutons et appuie sur les touches. Le modèle reçoit les erreurs trouvées et peut proposer une correction. Cet essai se désactive dans Réglages.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-dossier-fr-dark.png">
  <img src="../assets/perlia-dossier-fr-light.png" alt="Perlia demande l’accord pour deux changements dans un fichier de budget, avec les lignes retirées en rouge et ajoutées en vert" width="100%">
</picture>

### Lui faire analyser un tableau

Joignez un classeur Excel ou un fichier CSV et posez votre question. Au lieu de calculer de tête, le modèle écrit un petit programme Python, le lance et répond avec un graphique si vous en voulez un. Dans un dossier ouvert, il peut aussi renommer des photos d’après leur date, réunir plusieurs classeurs ou faire un PDF.

Un simple calcul se lance sans question. **Pour le reste, Perlia vous montre le programme et attend votre accord.** Si vous préférez, un réglage enferme les calculs dans une boîte de Windows, sans Internet et sur des copies de vos fichiers. Python se télécharge une seule fois (53 Mo) si vous l’activez dans Réglages.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-calcul-fr-dark.png">
  <img src="../assets/perlia-calcul-fr-light.png" alt="Un graphique des ventes par mois tracé par Perlia à partir d’un fichier CSV, avec le meilleur mois et son écart avec le plus faible" width="100%">
</picture>

### Lui faire utiliser un navigateur

Activez-le dans Réglages, « Navigateur », puis demandez par exemple « Trouve la tente deux places la moins chère sur ce site » ou « Remplis ce formulaire ». Le modèle ouvre une fenêtre de Chrome ou d’Edge à part, sans vos comptes, et vous le voyez faire.

**Vous gardez la main.** Il attend votre accord pour chaque nouveau site, et avant un clic qui peut envoyer, publier ou commander. Il ne paie pas et ne remplit ni mot de passe ni carte bancaire : c’est à vous de le faire. Vous pouvez aussi connecter votre propre Chrome, avec vos comptes ouverts, mais seulement à la main et pour la durée de la séance.

### Lui faire programmer une carte électronique

Branchez un Arduino, un ESP32 ou un Raspberry Pi Pico en USB, activez-le dans Réglages, « Cartes », puis demandez par exemple « Fais clignoter la LED de ma carte » ou « Lis la température de mon capteur ». Le modèle reconnaît la carte, écrit le programme, corrige ses erreurs, l’envoie et lit ce que la carte répond.

**Rien ne part sans votre accord.** Vous voyez le programme avant chaque envoi.

**Il dessine le montage.** Avec un capteur ou un moteur, le modèle dessine d’abord les fils à brancher, avec leur couleur. Envoyez-lui ensuite une photo : il la compare au dessin, fil par fil. Il peut se tromper : vérifiez aussi vous-même, surtout l’alimentation.

**Vous suivez la carte en direct.** « Voir en direct » montre ce qu’elle écrit, avec une courbe par valeur. Dites « préviens-moi si ça dépasse 30 degrés » ou « note la température dans Excel toute la nuit » : Perlia continue près de l’horloge, même fenêtre fermée, tant que le PC reste allumé.

**Le modèle ne voit pas votre mot de passe Wi-Fi.** Vous l’écrivez dans une case de Perlia, qui le garde chiffré sur votre PC et le met dans le programme au moment de l’envoi. La carte, elle, le contient.

**En Python aussi.** Perlia peut installer MicroPython sur un ESP32 (S2, S3, C3 et C6 compris) ou un Raspberry Pi Pico.

**L’ancien programme n’est pas perdu.** Avant de le remplacer, Perlia le copie sur votre PC, et « Remettre l’ancien programme » le remet sur la carte. Cela marche avec la plupart des Arduino et des ESP32, pas avec les cartes comme l’Arduino Leonardo ou le Raspberry Pi Pico. La copie d’un Arduino contient seulement son programme. Celle d’un ESP32 contient aussi ses réglages, donc parfois un mot de passe Wi-Fi : elle reste avec la discussion, et le modèle ne la voit pas.

Perlia se sert de votre Arduino IDE si vous l’avez, sinon il télécharge les outils d’Arduino quand vous le demandez : 20 Mo, puis ceux de votre carte, de 65 Mo pour un Arduino Uno à 2 Go pour un ESP32.

### Lui faire piloter un appareil Android

Téléphone, tablette ou téléviseur : activez-le dans Réglages, « Android », suivez les trois étapes pour connecter l’appareil, en USB ou par le Wi-Fi, puis demandez par exemple « Mets un réveil à 7 h sur mon téléphone », « Réponds à Paul que j’arrive » ou « Lance YouTube sur la télé ». Le modèle lit l’écran, touche et écrit, et vous le voyez faire sur l’appareil.

**Vous gardez la main.** Il attend votre accord pour chaque nouvelle application, et avant ce qui peut envoyer, publier, appeler, installer ou effacer : vous voyez alors l’écran et le bouton qu’il va toucher. Il ne paie pas, ne remplit ni mot de passe ni code, et n’ouvre pas les applications de banque.

**Ses limites.** Il n’écrit pas les emojis. Dans un jeu ou une vidéo, il regarde l’image et vous demande avant chaque geste. Cette nouveauté n’a encore été essayée que sur très peu d’appareils : dites-nous ce qui ne va pas avec le vôtre.

Perlia se sert de l’outil gratuit de Google, adb, qu’il télécharge quand vous le demandez (8 Mo). Le débogage USB laisse un PC accepté tout faire sur l’appareil : désactivez-le quand vous avez fini.

### Chercher sur le web, avec les sources

Seulement si vous l’activez. Les mots cherchés s’affichent au-dessus de la réponse, et chaque source s’ouvre d’un clic.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-web-fr-dark.png">
  <img src="../assets/perlia-web-fr-light.png" alt="Une réponse de Perlia sur la prochaine éclipse totale de Soleil, avec ses sources numérotées" width="100%">
</picture>

### Lui demander un dessin

Un logo, une icône, un schéma ou une illustration simple : le modèle le dessine, et Perlia le montre dans la réponse. Vous l’enregistrez en image ou en SVG, un format qui reste net à toutes les tailles. Il n’y a rien de plus à télécharger.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-dessin-fr-dark.png">
  <img src="../assets/perlia-dessin-fr-light.png" alt="Un logo de boulangerie dessiné par le modèle dans la réponse, avec les boutons pour l’enregistrer" width="100%">
</picture>

### Lui demander une image

Une photo, une illustration, une affiche : Perlia la crée sur votre carte graphique, en 25 à 30 secondes sur une RX 7800 XT. Vous la voyez se former, puis vous l’enregistrez. Dites « la même, mais sous la neige », et il la refait. Un second modèle s’en charge, Z-Image-Turbo : il pèse 6,2 Go et ne se télécharge que si vous activez la création d’images dans Réglages. Un texte court s’écrit bien dans l’image, un long texte presque jamais. Le fichier dit qu’il vient d’une IA.

<img src="../assets/perlia-images.jpg" alt="Cinq images créées par Perlia : un phare au coucher du soleil, le même sous la neige, une affiche de fête des vendanges, un renard à l’aquarelle et une barque sur un lac de montagne" width="100%">

Cinq images créées par Perlia pendant les essais : un phare au coucher du soleil, « la même, mais avec de la neige et une tempête », une affiche de village, un renard à l’aquarelle et une barque au petit matin.

### Lui faire retoucher une image

Joignez une photo et dites ce qu’il faut changer : « enlève le fond », « ajoute de la neige », « mets la porte en bleu », « installe le chat de la deuxième photo devant la boulangerie ». Le résultat arrive en 20 à 30 secondes sur une RX 7800 XT, et vous pouvez continuer à partir de lui. Sans fond, l’image s’enregistre en PNG transparent. Votre fichier n’est jamais modifié, et « Voir l’original » permet de comparer.

Un troisième modèle s’en charge, FLUX.2 klein 4B : il pèse 2,4 Go si vous créez déjà des images, 4,8 Go sinon, et ne se télécharge que si vous le demandez dans Réglages. Le résultat compte deux millions de pixels au plus. Le modèle change parfois un petit détail, et corrige mal une faute dans un texte. Perlia a pour consigne de ne pas déshabiller, ridiculiser ou mettre en scène une vraie personne, et la retouche est coupée avec le modèle sans barrière.

<img src="../assets/perlia-retouches.jpg" alt="Six images : une cabane au bord d’un lac, la même sous la neige, un chat sur un toit, le chat sans fond, le même avec un bonnet de Noël, et le chat devant une boulangerie" width="100%">

Retouches faites par Perlia pendant les essais, à partir d’images qu’elle avait créées : « ajoute de la neige et une lumière chaude à la fenêtre », « enlève le fond, je veux juste le chat », « mets-lui un petit chapeau de Noël » et « installe le chat sur le trottoir, devant la boulangerie ».

### Et aussi

| Fonction | En bref |
|---|---|
| 📄 **Interroger des documents** | Textes, Word, Excel, CSV et PDF, même scannés. Par un bouton, en les déposant dans la fenêtre ou avec Ctrl+V. D’un PDF scanné, le modèle voit les pages elles-mêmes, huit au plus par document. |
| 🖼️ **Montrer une image** | Photo, dessin, graphique, ticket ou capture d’écran : le modèle la voit, la décrit et recopie ce qui y est écrit. |
| 💾 **Garder une réponse** | Un bouton l’enregistre en document Word. Si elle contient un tableau, un autre en fait un classeur Excel. |
| 🎙️ **Parler et écouter** | Dictez votre question, écoutez la réponse. Votre voix n’est ni envoyée ni enregistrée. La dictée demande un modèle de 0,4 Go, téléchargé au premier usage. La réponse est lue par une voix naturelle, créée sur votre PC : 0,7 Go à télécharger une fois, en français, anglais, néerlandais, allemand ou espagnol. Sans elle, Perlia prend les voix de Windows. |
| 🧩 **Ajouter des compétences et des outils** | Une compétence est un mode d’emploi que le modèle suit, écrit par vous ou installé. Une connexion MCP lui donne les outils d’un programme ou d’un service. Il demande votre accord avant de s’en servir. |
| 📬 **Consulter vos services Google** | Gmail, Google Agenda, Drive, Tasks et Contacts : un bouton vous guide pas à pas, et le modèle peut seulement lire. Vous vous identifiez dans votre navigateur, Perlia ne voit jamais votre mot de passe. Google demande de créer d’abord un identifiant gratuit, une seule fois pour les cinq. |
| ⚡ **Attendre moins** | Pendant que vous écrivez votre question, Perlia démarre le moteur et lit déjà la discussion et les documents joints. La réponse commence donc plus tôt. |
| 🛡️ **Choisir quand il demande** | En mode automatique, le modèle cherche et lit sans attendre. Il demande toujours votre accord avant de changer un fichier, et une fois par discussion avant une recherche si elle contient vos données. |
| 🧠 **Lui apprendre vos habitudes** | Dites « Retiens que je m’appelle Anna » ou « Réponds toujours en trois phrases » : Perlia en tient compte dans toutes les discussions. Il ne retient rien de lui-même. La liste est dans Réglages, où vous pouvez la corriger et l’effacer. |
| 📝 **Voir et compléter ses consignes** | Réglages, « Consignes », montre tout ce que Perlia dit au modèle, morceau par morceau. Ajoutez vos propres consignes, comme « Tutoie-moi », et coupez les habitudes qui ne vous plaisent pas. Les règles qui protègent se lisent, mais ne se coupent pas. |
| 🔎 **Retrouver une discussion** | Elles sont enregistrées. On peut les rouvrir, y chercher un mot, corriger une question ou refaire une réponse. |
| 📌 **Le garder sous la main** | Si vous le voulez, Perlia s’ouvre avec Windows et reste près de l’horloge quand vous fermez sa fenêtre. Il n’occupe la carte graphique que s’il sert, puis la libère après un délai que vous choisissez. |
| 🌍 **Dans votre langue** | Français, anglais, néerlandais, allemand et espagnol. Thème clair ou sombre. |
| 🔄 **Rester à jour** | Quand une nouvelle version paraît, un bouton l’installe et rouvre la fenêtre sur ce qui a changé. Rien ne s’installe sans votre clic. |

### Voir les coulisses

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/perlia-coulisses-fr-dark.png">
  <img src="../assets/perlia-coulisses-fr-light.png" alt="Le panneau Coulisses : mémoire de la discussion, vitesse de la réponse et temps passé à lire, réfléchir et écrire" width="270" align="right">
</picture>

Un panneau dépliable, à droite de la fenêtre, montre ce que fait le modèle :

- la place prise dans la mémoire de la discussion ;
- la vitesse de la réponse, en direct ;
- le temps passé à lire, à réfléchir et à écrire ;
- les outils et les connexions utilisés ;
- **ce qui est sorti du PC**, s’il en est sorti quelque chose.

**Poursuivre une longue discussion.** Quand sa mémoire est presque pleine, le modèle peut en résumer le début pour faire de la place. Rien ne s’efface de l’écran, et vous pouvez lire le résumé, le corriger ou l’annuler.

**Régler la réflexion.** Le modèle peut réfléchir plus ou moins longtemps avant de répondre. Vous le choisissez sous la question.

<br clear="right">

## Ce qu’il faut

| Élément | Minimum |
|---|---|
| **Système** | Windows 11 |
| **Carte graphique** | Vulkan 1.3 avec un pilote à jour, 8 Go de mémoire au moins, 16 Go conseillés |
| **Mémoire vive** | 16 Go |
| **Disque** | Un SSD, avec environ 47 Go libres pour le modèle et son accélération DFlash2, 6,2 Go pour créer des images, 2,4 Go de plus pour en retoucher, 0,4 Go pour la dictée, 0,7 Go pour une voix naturelle et 0,2 Go pour les calculs |

Avant de télécharger le modèle, Perlia essaie la carte et prévient si elle ne convient pas.

| Radeon RX 7800 XT | Vitesse d’écriture |
|---|---|
| Avec ses 16 Go | environ 60 à 85 tokens par seconde |
| Limitée à la place d’une carte de 12 Go | environ 45 à 57 |
| Limitée à la place d’une carte de 8 Go | environ 30 à 40 |

Une vraie carte plus petite calcule aussi moins vite.

Perlia garde sur le disque les consignes que le moteur a déjà lues. À partir du deuxième démarrage, une fois le modèle chargé, la réponse commence en moins de 2 secondes au lieu de 3 à 20, selon les outils activés.

> [!NOTE]
> **Cette version est un essai.** La fenêtre n’a été essayée que sur une seule machine : Radeon RX 7800 XT 16 Go, 16 Go de mémoire vive, Windows 11. Le moteur seul a aussi [fonctionné chez une autre personne](https://github.com/dialectmaterial/extensa/issues/25), sur une Radeon RX 6950 XT 16 Go. D’autres cartes peuvent fonctionner, sans garantie. Si vous essayez la vôtre, [dites-nous ce que cela donne](https://github.com/ulrikadam/perlia/issues), même si tout va bien.

## Installer

1. Téléchargez `Perlia-Setup-….exe` depuis la [dernière version](https://github.com/ulrikadam/perlia/releases/latest) et lancez-le. Il s’installe pour votre compte, sans droits d’administrateur.
2. L’installateur n’est pas signé : Windows peut afficher « Windows a protégé votre ordinateur ». Si le fichier vient bien de la page ci-dessus, cliquez sur « Informations complémentaires », puis « Exécuter quand même ».
3. Ouvrez Perlia et cliquez sur « Télécharger le modèle » (44 Go). Vous pouvez mettre en pause ou fermer la fenêtre : le téléchargement reprend ensuite presque où il en était. Si vous avez déjà le modèle, indiquez son dossier avec « J’ai déjà le modèle ».
4. Posez votre question. La page Aide explique le reste.

## Vos données

- **Sur le PC.** Le modèle est téléchargé une seule fois, depuis Hugging Face, comme ceux de la dictée, de la voix naturelle et des images si vous les utilisez. Python vient de python.org et de pypi.org si vous activez les calculs ; les outils des cartes électroniques, d’arduino.cc, de micropython.org, de GitHub ou du site de leurs auteurs si vous en programmez une ; l’outil pour les appareils Android, de Google. Ensuite, sans la recherche web, le navigateur, un appareil Android, une connexion MCP ni un programme que vous autorisez, vos discussions ne quittent pas le PC.
- **Nouvelle version.** À son ouverture, Perlia demande seulement à GitHub s’il en existe une, ce qui se désactive dans Réglages. Comme tout site, GitHub voit alors votre adresse Internet.
- **Recherche web.** Si vous l’activez, les mots cherchés et les adresses lues partent vers le service Parallel (parallel.ai) et s’affichent au-dessus de la réponse.
- **Connexions MCP.** Une connexion reçoit ce que la fenêtre vous montre avant votre accord, ou au-dessus de la réponse en mode automatique. Si c’est un programme, il a les mêmes droits que vous sur le PC.
- **Navigateur.** Si vous l’activez, les sites ouverts reçoivent ce que le modèle y écrit, comme si vous l’écriviez vous-même. La fenêtre à part garde ses cookies sur ce PC ; un bouton les efface, et la désinstallation aussi. Votre propre Chrome n’est connecté que si vous le demandez dans Réglages ; cette connexion donne alors accès à tout ce Chrome, même si Perlia n’y utilise qu’un onglet.
- **Appareil Android.** Le modèle lit l’écran sur ce PC. Si une recherche web ou une connexion peut ensuite en emporter une partie, Perlia vous le demande avant. Ce qu’il fait dans une application, comme envoyer un message, part par cette application. Pour qu’un PC accepté ne le soit plus, touchez « Révoquer les autorisations de débogage USB » dans les options pour les développeurs de l’appareil.
- **Services Google.** Le modèle lit vos mails et vos fichiers sur ce PC. Google voit seulement les demandes, comme une recherche dans vos mails. La clé d’accès est gardée chiffrée sur le PC, et « Se déconnecter » l’efface.
- **Programmes du modèle.** Ils ont les mêmes droits que vous sur le PC, et Internet. Perlia les montre avant de les lancer, sauf un simple calcul. Réglages, « Programmes », permet de les garder dans une boîte fermée, sans Internet et sur des copies. Ceux du modèle sans barrière y restent toujours.
- **Vos discussions** sont gardées sans chiffrement dans `%LOCALAPPDATA%\perlia`.
- **Ce que Perlia retient pour vous** est une liste de phrases, gardée dans le même dossier, sans chiffrement non plus. Le modèle la reçoit avec vos questions. Un mot peut en partir avec une recherche web si la question en a besoin, comme votre ville pour la météo.
- **Vos consignes** sont un fichier texte du même dossier, sans chiffrement. Le modèle les reçoit avec chaque question. N’y mettez pas de mot de passe.
- **Consignes lues.** Pour répondre plus vite après un démarrage, Perlia garde aussi dans ce dossier ce que le moteur a lu de ses consignes (512 Mo au plus), avec le nom du dossier ouvert et la liste des outils, mais aucune discussion. Un réglage permet de s’en passer et d’effacer ces fichiers.

## Questions fréquentes

<details>
<summary><b>Est-ce gratuit ?</b></summary>

Oui. Perlia est un logiciel libre, sous licence Apache 2.0, comme le modèle qu’il télécharge. Le modèle sans barrière, facultatif, a sa propre licence (voir plus bas). Il n’y a ni compte à créer, ni abonnement. Un compte ne sert que si vous reliez un service en ligne, comme Gmail.
</details>

<details>
<summary><b>Est-ce que cela marche sans Internet ?</b></summary>

Oui, une fois le modèle téléchargé. Seuls la recherche web, le navigateur et les connexions à des services en ligne ont besoin d’Internet.
</details>

<details>
<summary><b>Et avec une carte NVIDIA ?</b></summary>

Peut-être, avec une GeForce RTX 20 ou plus récente et 8 Go de mémoire. Le moteur de Perlia [a fonctionné sur une RTX 5060 portable](https://github.com/dialectmaterial/extensa/pull/44), sous Linux. Perlia lui-même n’a jamais été essayé sur une carte NVIDIA.

**Vous en avez une ?** Suivez [cette marche à suivre](../docs/NVIDIA_TEST.fr.md) et dites-nous ce que cela donne. Pour aller le plus vite possible sur ces cartes, voyez plutôt le moteur d’origine, [Extensa](https://github.com/dialectmaterial/extensa), sans la fenêtre de Perlia. Les GTX 10 et plus anciennes ne conviennent pas.
</details>

<details>
<summary><b>Peut-on se fier aux réponses ?</b></summary>

Pas les yeux fermés. Le modèle peut se tromper ou inventer. La vue des images n’a été essayée que sur des images fabriquées. Le modèle peut inventer les très petits détails d’une grande image, et quelques lettres et chiffres d’un PDF scanné peuvent être mal lus : vérifiez ce qui compte.
</details>

<details>
<summary><b>Le modèle refuse-t-il certaines demandes ?</b></summary>

Oui. Le modèle habituel refuse ce qui est dangereux ou illégal. Pour les adultes qui le demandent, Perlia peut aussi télécharger [Qwen4-35B-A3B-UNCENSORED-NVFP4](https://huggingface.co/dealignai/Qwen4-35B-A3B-UNCENSORED-NVFP4), une version modifiée par DealignAI qui ne refuse presque rien (44 Go de plus). Ses réponses peuvent être dangereuses, illégales, choquantes ou fausses.

Ce modèle n’est jamais choisi d’office. Perlia affiche un avertissement avant de le télécharger et chaque fois que vous le choisissez, en bas à gauche de la fenêtre. Un repère reste visible tant qu’il sert. Il a sa propre licence, qui n’est pas une licence libre : usage personnel ou dans votre entreprise, mais pas de service pour d’autres personnes, même gratuit. Ne le laissez pas à la portée d’un enfant.
</details>

<details>
<summary><b>Peut-on l’utiliser depuis un autre logiciel ?</b></summary>

Oui. Pendant que Perlia tourne, son moteur répond aussi aux logiciels de ce PC qui parlent le langage des API d’OpenAI ou d’Anthropic. L’adresse à leur donner est dans Réglages. La page Aide explique comment s’en servir avec Claude Code.
</details>

<details>
<summary><b>Comment signaler un problème ?</b></summary>

Le bouton « Signaler un problème », dans les pages Aide et Journal, prépare un rapport sans données personnelles, que vous relisez avant de l’envoyer. Vous pouvez aussi [écrire ici](https://github.com/ulrikadam/perlia/issues), en français ou en anglais.
</details>

## Compiler soi-même

<details>
<summary>Les outils et les commandes</summary>

Il faut [Visual Studio 2022](https://visualstudio.microsoft.com/fr/downloads/) avec les outils C++, Python 3, [Ninja](https://ninja-build.org/) et PCRE2 (par exemple `vcpkg install pcre2:x64-windows-static`).

Dans « x64 Native Tools Command Prompt for VS 2022 » :

```bat
git clone https://github.com/ulrikadam/perlia.git
cd perlia
python configure.py --vulkan --pcre2-dir C:\vcpkg\installed\x64-windows-static
ninja
```

Lancez `build\Perlia.exe`. Le programme doit rester à côté de `extensa.exe`, le moteur.

Pour que le modèle glisse moins de mots anglais dans les autres langues, placez dans `build\Qwen4-35B-A3B-Multilingual-Fix-LoRA` les deux fichiers `adapter_config.json` et `adapter_model.safetensors` du [correctif de LPFchan](https://huggingface.co/LPFchan/Qwen4-35B-A3B-Multilingual-Fix-LoRA/tree/7aa8b663942e660f6b672b4584799778d4dac50c/peft) (18,5 Mo).

La dictée demande un dossier `build\dictation` : copiez-y `parakeet-cli.exe`, `parakeet.dll` et les fichiers `ggml*.dll` de `whisper-bin-x64.zip`, dans la [version b5907 de whisper.cpp](https://github.com/ggml-org/whisper.cpp/releases/tag/b5907). Ajoutez `msvcp140.dll`, `vcruntime140.dll`, `vcruntime140_1.dll` et `vcomp140.dll`, qui se trouvent dans `VC\Redist\MSVC` de Visual Studio. Sans ce dossier, le bouton « Dicter » n’apparaît pas.

Les voix naturelles demandent un dossier `build\voice` : copiez-y `pocket-tts.exe` de `pocket-tts-4.0.1-x86_64-pc-windows-msvc.zip`, dans la [version 4.0.2 de Pocket TTS](https://github.com/kyutai-labs/pocket-tts/releases/tag/v4.0.2). Sans ce fichier, Perlia ne propose que les voix de Windows.

La création d’images demande un dossier `build\pictures` : copiez-y `sd-cli.exe`, `stable-diffusion.dll` et les fichiers `ggml*.dll` de `sd-master-d0c29f3-bin-win-vulkan-x64.zip`, dans la [version master-1348-d0c29f3 de stable-diffusion.cpp](https://github.com/leejet/stable-diffusion.cpp/releases/tag/master-1348-d0c29f3). Ajoutez les quatre mêmes fichiers de Visual Studio, et `msvcp140_codecvt_ids.dll`. Sans ce dossier, les réglages « Images » n’apparaissent pas.

[Inno Setup](https://jrsoftware.org/isinfo.php) 6.7 fabrique ensuite un installateur avec `ISCC.exe /DPcre2Dir=<dossier de PCRE2> tools\installer\Perlia.iss`.

</details>

## D’où vient Perlia

Le moteur est [Extensa](https://github.com/dialectmaterial/extensa), créé par dialectmaterial pour les cartes NVIDIA. Perlia y ajoute un moteur Vulkan pour les cartes AMD et la fenêtre Windows. Le nom Extensa est conservé à l’intérieur du moteur, pour continuer à profiter des améliorations du projet d’origine.

Perlia est un projet indépendant : dialectmaterial ne l’a ni réalisé ni approuvé. Pour un problème avec Perlia, écrivez ici et non sur le projet Extensa.

Son nom veut dire **P**rogramme d’**É**change, de **R**édaction et de **L**ecture par **I**ntelligence **A**rtificielle.

- [Documentation du moteur Extensa](../README.md), en anglais
- [Détails du portage sur AMD et mesures](../PORTAGE_AMD_VULKAN.md)

Développé avec l’aide de Claude Code.

## Licence

[Apache 2.0](../LICENSE), comme Extensa. Les auteurs et les travaux utilisés sont cités dans [NOTICE](../NOTICE).

À la première ouverture, Perlia montre ses conditions d’utilisation, que l’on retrouve dans l’Aide. Elles disent en mots simples ce qu’il garantit ou non et ce qui reste de votre responsabilité, sans rien retirer à cette licence.

Le modèle est [Qwen4-35B-A3B](https://huggingface.co/Qwen/Qwen4-35B-A3B), de l’équipe Qwen d’Alibaba Cloud. Perlia télécharge la [version compressée de RadixArk](https://huggingface.co/RadixArk/Qwen4-35B-A3B-NVFP4) et [DFlash2](https://huggingface.co/RadixArk/Qwen4-35B-A3B-Dflash2), leur petit modèle qui accélère les réponses.
