# Essayer Perlia sur une carte NVIDIA

**Français** · [English](NVIDIA_TEST.md)

Perlia n’a encore été essayé sous Windows que sur des cartes AMD. Nous cherchons quelqu’un qui a une GeForce RTX pour voir ce que cela donne. Il n’y a rien à programmer : on installe, on pose quelques questions, on envoie un rapport.

## Ce que l’on sait

- **Le moteur a déjà tourné sur une carte NVIDIA**, sous Linux : l’auteur d’Extensa a [passé tous ses tests](https://github.com/dialectmaterial/extensa/pull/44) sur une RTX 5060 portable de 8 Go. Le modèle y écrit environ 20 tokens par seconde avec DFlash2.
- **Perlia lui-même n’a jamais été essayé sur NVIDIA** : ni la fenêtre, ni la création d’images, ni le moteur sous Windows. Il peut ne pas démarrer.
- **C’est plus lent que le moteur NVIDIA d’Extensa.** Perlia passe par Vulkan, que les cartes AMD et NVIDIA comprennent toutes les deux. [Extensa](https://github.com/dialectmaterial/extensa) utilise CUDA, bien plus rapide sur ces cartes. L’essai dira si Perlia est utilisable, pas s’il est le plus rapide.

## Ce qu’il faut

| Élément | Minimum |
|---|---|
| **Carte graphique** | GeForce RTX 20, 30, 40 ou 50, avec 8 Go de mémoire ou plus |
| **Pilote** | Le dernier de NVIDIA. CUDA n’est pas nécessaire |
| **Système** | Windows 11 |
| **Mémoire vive** | 16 Go |
| **Disque** | Un SSD avec 47 Go libres |

Les GTX 10 ne conviennent pas : il leur manque un type de calcul, le FP16, dont le moteur a besoin.

## L’essai

1. Installez le dernier pilote NVIDIA, puis fermez les jeux et les logiciels qui utilisent la carte.
2. Installez Perlia depuis la [dernière version](https://github.com/ulrikadam/perlia/releases/latest). L’installateur n’est pas signé : si Windows affiche un avertissement, cliquez sur « Informations complémentaires », puis « Exécuter quand même ».
3. Ouvrez Perlia. Avant le téléchargement, il essaie la carte : **notez ce qu’il en dit**. S’il dit qu’elle ne convient pas, arrêtez-vous là et envoyez le rapport : c’est déjà utile.
4. Cliquez sur « Télécharger le modèle » (44 Go).
5. Posez une question courte, comme « Explique-moi ce qu’est un trou noir ». La réponse est-elle correcte, sans mots bizarres ?
6. Demandez un texte long, comme « Écris une histoire de deux pages ». Le panneau « Coulisses », à droite (Ctrl+I), montre la vitesse.
7. Joignez un long document sans rien de privé, de vingt pages ou plus, et demandez un résumé. C’est l’étape qui fait le plus travailler la carte. L’écran s’est-il figé ou est-il devenu noir ?
8. Joignez une photo sans personne dessus et demandez ce qu’elle montre.
9. Facultatif : dans Réglages, « Images », activez la création d’images (6,2 Go), puis demandez « Crée une photo de phare sous l’orage ».

Vous pouvez vous arrêter à n’importe quelle étape.

## Ce qu’il faut envoyer

Faites-le **juste après l’essai, sans fermer Perlia** : les vitesses sont dans les messages du moteur, que Perlia oublie quand on le ferme.

1. Arrêtez le moteur, en bas à gauche : le rapport peut alors essayer la carte.
2. Dans la page Aide, cliquez sur « Signaler un problème », même si tout va bien.
3. Écrivez jusqu’à quelle étape vous êtes allé et ce qui n’a pas marché.
4. Relisez le rapport. Il contient le nom de la carte, son pilote, le processeur, la mémoire, vos réglages et les messages du moteur. Il ne contient ni vos discussions, ni vos documents, ni le nom de vos dossiers.
5. Cliquez sur « Copier et ouvrir la page des signalements », donnez un titre comme « Essai sur RTX 4070 » et collez. Il faut un compte GitHub, gratuit. Le message est public.

## Pour tout enlever

Désinstallez Perlia dans les paramètres de Windows. À la fin, un message indique le dossier du modèle, qui reste sur le disque : supprimez-le pour récupérer la place.
