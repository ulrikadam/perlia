<p align="center">
  <img src="../assets/perlia.png" alt="La fenêtre de Perlia, avec une discussion et un travail sur des fichiers" width="100%">
</p>

# Perlia

**Une IA qui tourne chez vous, sur une carte graphique AMD.** Perlia est un programme Windows pour discuter avec le modèle Qwen4-35B-A3B, sans compte et sans abonnement. Vos discussions restent sur votre PC.

Son nom veut dire **P**rogramme d’**É**change, de **R**édaction et de **L**ecture par **I**ntelligence **A**rtificielle.

*English: Perlia is a Windows desktop app (in English, French, Dutch, German and Spanish) that runs Qwen4-35B-A3B locally on AMD Radeon GPUs through Vulkan, without CUDA. It is built on [Extensa](https://github.com/dialectmaterial/extensa) by dialectmaterial, with a new Vulkan backend. The engine also works on its own, with an OpenAI and Anthropic compatible API: see [the engine documentation](../README.md#experimental-vulkan-backend-on-discrete-gpus).*

## Ce que fait Perlia

- **Discuter.** Les discussions sont enregistrées. On peut les rouvrir, y chercher un mot, corriger une question ou refaire une réponse.
- **Interroger des documents.** Textes, Word, Excel, CSV et PDF même scannés, par un bouton, en les déposant dans la fenêtre ou avec Ctrl+V. D’un PDF scanné, le modèle voit les pages elles-mêmes, huit au plus par document.
- **Garder une réponse.** Un bouton l’enregistre en document Word. Si elle contient un tableau, un autre en fait un classeur Excel.
- **Montrer une image.** Photo, dessin, graphique, ticket ou capture d’écran : le modèle la voit, la décrit et recopie ce qui y est écrit. Rien n’est envoyé sur Internet.
- **Parler et écouter.** On peut dicter sa question et écouter la réponse. Tout se passe sur le PC : votre voix n’est ni envoyée ni enregistrée. La dictée demande un modèle de 0,4 Go, téléchargé au premier usage. La lecture utilise les voix de Windows.
- **Travailler dans un dossier.** Le modèle range, renomme, corrige et crée des fichiers, Word et Excel compris. Il montre chaque changement et attend votre accord. Tout changement peut être annulé. Il ne peut ni supprimer un fichier, ni lancer un programme.
- **Chercher sur le web**, si vous l’activez, en citant ses sources.
- **Ajouter des compétences et des outils.** Une compétence est un mode d’emploi que le modèle suit, écrit par vous ou installé. Une connexion MCP lui donne les outils d’un programme ou d’un service. Il demande votre accord avant de s’en servir.
- **Voir les coulisses.** Un panneau dépliable, à droite, montre la place prise dans la mémoire de la discussion, la vitesse de la réponse en direct, les outils et connexions utilisés, et ce qui est sorti du PC.
- **Poursuivre une longue discussion.** Quand sa mémoire est presque pleine, le modèle peut en résumer le début pour faire de la place. Rien ne s’efface de l’écran, et vous pouvez lire le résumé, le corriger ou l’annuler.
- **Dans votre langue.** La fenêtre existe en français, anglais, néerlandais, allemand et espagnol. Elle prend la langue de Windows, et se change dans Réglages.
- **Rester à jour.** Quand une nouvelle version paraît, un bouton l’installe et rouvre la fenêtre. Rien ne s’installe sans votre clic.

## Vos données

Le modèle est téléchargé une seule fois, depuis Hugging Face, comme celui de la dictée si vous l’utilisez. Ensuite, sans la recherche web ni connexion MCP, vos discussions ne quittent pas le PC. À son ouverture, Perlia demande seulement à GitHub s’il existe une nouvelle version, ce qui se désactive dans Réglages ; comme tout site, GitHub voit alors votre adresse Internet. Avec la recherche web, les mots cherchés et les adresses lues partent vers le service Parallel (parallel.ai) et s’affichent au-dessus de la réponse. Une connexion reçoit ce que la fenêtre vous montre avant votre accord ; si c’est un programme, il a les mêmes droits que vous sur le PC. Les discussions sont gardées sans chiffrement dans `%LOCALAPPDATA%\perlia`.

## Ce qu’il faut

| | |
|---|---|
| Système | Windows 11 |
| Carte graphique | Vulkan 1.3 avec un pilote à jour, 8 Go de mémoire au moins, 16 Go conseillés |
| Mémoire | 16 Go |
| Disque | Un SSD, avec environ 47 Go libres pour le modèle et son accélération DFlash2, et 0,4 Go pour la dictée |

Cette version est un **essai**. La fenêtre n’a été essayée que sur **une seule machine** : Radeon RX 7800 XT 16 Go, 16 Go de mémoire vive, Windows 11. Le moteur seul a aussi [fonctionné chez une autre personne](https://github.com/dialectmaterial/extensa/issues/25), sur une Radeon RX 6950 XT 16 Go. Sur la première, Perlia écrit environ 58 à 78 tokens par seconde. Sur cette même carte limitée à la place d’une carte de 12 Go, il en écrit environ 47, et 26 avec celle d’une carte de 8 Go ; une vraie carte plus petite calcule aussi moins vite. D’autres cartes peuvent fonctionner, sans garantie. Avant de télécharger le modèle, Perlia essaie la carte et prévient si elle ne convient pas. La vue des images n’a été essayée que sur des images fabriquées. Le modèle peut inventer les très petits détails d’une grande image, et quelques lettres et chiffres d’un PDF scanné peuvent être mal lus : vérifiez ce qui compte.

## Installer

1. Téléchargez `Perlia-Setup-….exe` depuis la [dernière version](https://github.com/ulrikadam/perlia/releases/latest) et lancez-le. Il s’installe pour votre compte, sans droits d’administrateur.
2. L’installateur n’est pas signé : Windows peut afficher « Windows a protégé votre ordinateur ». Si le fichier vient bien de la page ci-dessus, cliquez sur « Informations complémentaires », puis « Exécuter quand même ».
3. Ouvrez Perlia et cliquez sur « Télécharger le modèle » (44 Go). Vous pouvez mettre en pause ou fermer la fenêtre : le téléchargement reprend ensuite presque où il en était. Si vous avez déjà le modèle, indiquez son dossier avec « J’ai déjà le modèle ».
4. Posez votre question. La page Aide explique le reste.

## Compiler soi-même

Il faut [Visual Studio 2022](https://visualstudio.microsoft.com/fr/downloads/) avec les outils C++, Python 3, [Ninja](https://ninja-build.org/) et PCRE2 (par exemple `vcpkg install pcre2:x64-windows-static`).

Dans « x64 Native Tools Command Prompt for VS 2022 » :

```bat
git clone https://github.com/ulrikadam/perlia.git
cd perlia
python configure.py --vulkan --pcre2-dir C:\vcpkg\installed\x64-windows-static
ninja
```

Lancez `build\Perlia.exe`. Le programme doit rester à côté de `extensa.exe`, le moteur.

Pour que le modèle glisse moins de mots anglais dans les autres langues, placez dans `build\Qwen4-35B-A3B-Multilingual-Fix-LoRA` les deux fichiers `adapter_config.json` et `adapter_model.safetensors` du [correctif de LPFchan](https://huggingface.co/LPFchan/Qwen4-35B-A3B-Multilingual-Fix-LoRA/tree/7aa8b663942e660f6b672b4584799778d4dac50c/peft) (18,5 Mo). La dictée demande un dossier `build\dictation` : copiez-y `parakeet-cli.exe`, `parakeet.dll` et les fichiers `ggml*.dll` de `whisper-bin-x64.zip`, dans la [version b5907 de whisper.cpp](https://github.com/ggml-org/whisper.cpp/releases/tag/b5907). Ajoutez `msvcp140.dll`, `vcruntime140.dll`, `vcruntime140_1.dll` et `vcomp140.dll`, qui se trouvent dans `VC\Redist\MSVC` de Visual Studio. Sans ce dossier, le bouton « Dicter » n’apparaît pas.

[Inno Setup](https://jrsoftware.org/isinfo.php) 6.7 fabrique ensuite un installateur avec `ISCC.exe /DPcre2Dir=<dossier de PCRE2> tools\installer\Perlia.iss`.

## D’où vient Perlia

Le moteur est [Extensa](https://github.com/dialectmaterial/extensa), créé par dialectmaterial pour les cartes NVIDIA. Perlia y ajoute un moteur Vulkan pour les cartes AMD et la fenêtre Windows. Le nom Extensa est conservé à l’intérieur du moteur, pour continuer à profiter des améliorations du projet d’origine.

Perlia est un projet indépendant : dialectmaterial ne l’a ni réalisé ni approuvé. Pour un problème avec Perlia, écrivez ici et non sur le projet Extensa. Le bouton « Signaler un problème », dans les pages Aide et Journal, prépare un rapport sans données personnelles, que vous relisez avant de l’envoyer.

- [Documentation du moteur Extensa](../README.md), en anglais
- [Détails du portage sur AMD et mesures](../PORTAGE_AMD_VULKAN.md)

Développé avec l’aide de Claude Code.

## Licence

[Apache 2.0](../LICENSE), comme Extensa. Les auteurs et les travaux utilisés sont cités dans [NOTICE](../NOTICE).
