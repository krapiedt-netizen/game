# Interface le moteur : conception

## Principe
Jeu en temps réel avec pause et vitesses x1, x2, x5 et x20, sans progression hors ligne. Le joueur agit : le jeu ne tourne pas seul comme un jeu idle pur. Les automatismes (vaisseaux en mode automatique, ordres de vente) existent, mais les décisions importantes (où investir, qui soutenir, quand financer la coalition) restent manuelles. Interface graphique en 2D, orientation portrait pour Android, utilisable aussi en paysage.

Partie : 260 jours de jeu maximum. À x1, un jour dure 55 secondes réelles (`GameConfig.RealSecondsPerDayAtX1`), soit environ 4 heures au plus, 2 à 3 heures en jouant avec les accélérations.

## Architecture
- `Sim/` : simulation pure, déjà écrite et testée. L'interface ne la modifie jamais directement : elle appelle les actions de `GameState`.
- `Web/Services/GameHost` : possède le `GameState`, accumule le temps réel et appelle `Run()` (1 tick = 1 minute de jeu), avec un plafond par image pour éviter les saccades à x20.
- `Web/Pages/*.razor` : écrans (carte SVG, bourse, flotte, alliances, plus). Chaque écran lit l'état et affiche, sans logique de jeu. Rafraîchissement environ 5 fois par seconde.
- Sauvegarde : sérialisation JSON de `GameState` (à écrire, voir la fin du document).

## Écrans
1. **Carte de la galaxie** (écran principal)
   - Un point par système, positions `StarSystem.X/Y`, planètes en orbite au zoom.
   - Couleur de la planète : neutre (gris), chaque alliance (une couleur), menace (rouge), détruite (fragments), quarantaine (jaune clignotant).
   - Anneau de garnison autour de la planète et éclair sur les planètes attaquées récemment (`IsContested`).
   - Vaisseaux animés le long de leur trajet (interpolation selon `TicksRemaining`), icône de cargaison pleine ou vide.
   - Pincer pour zoomer, toucher une planète pour ouvrir sa fiche.
2. **Fiche de planète** : propriétaire et réputation, garnison, niveau de danger pirate, gisements (ressource, réserves restantes, débit maximal), prix de la concession, bouton « Acheter la concession », puis « Construire » ou « Améliorer » la mine, niveau de sécurité, entrepôt, redevance payée.
3. **Bourse** : une ligne par ressource (prix, variation, stock), courbe d'historique (`MarketEntry.History`), vente manuelle, ordres limites (prix minimum et quantité conservée), inventaire de la capitale.
4. **Flotte** : liste des vaisseaux avec état, cargaison, mission automatique (minage libre sur un gisement, transport pour une mine), amélioration soute ou vitesse, escorte, achat de vaisseau.
5. **Diplomatie** : une carte par alliance (puissance, territoire, réputation, palier et avantages), boutons « Soutenir » (avec avertissement des alliances ennemies qui perdront de la réputation), mouvements séparatistes actifs avec compte à rebours et force estimée, bouton « Financer ».
6. **Menace** : date d'arrivée annoncée dès le départ, type, puissance estimée, planètes tenues, bouton « Financer la coalition » avec jauge de progression, rappel du seuil de victoire et de défaite.
7. **Journal** : `GameState.Log` filtrable, avec événements récents en bandeau.

## Bandeau permanent
Crédits, valeur du stock, jour courant sur 260, vitesse (pause, x1, x2, x5, x20), alerte menace (décompte jusqu'à l'arrivée puis planètes perdues).

## Graphismes
2D vectoriel simple : planètes en sprites avec rotation lente, vaisseaux et traînées, particules pour les attaques, explosions pour la destruction planétaire, voile rouge pour la menace. Les feuilles de sprites peuvent être générées à partir de formes simples (cercles, dégradés) avant de passer à des assets définitifs. Aucun combat jouable : les attaques sont des animations sur la carte.

## Sauvegarde
`SaveGame.ToBytes(GameState)` produit un tableau d'octets ; `SaveGame.FromBytes` le recharge. Format binaire versionné (en-tête « STRD », numéro de version, somme de contrôle), sans dépendance au moteur. Il contient tout l'état, y compris celui des cinq générateurs aléatoires : une partie rechargée évolue exactement comme l'originale. Un fichier corrompu, tronqué, d'une autre version ou incohérent lève `InvalidDataException`.

Côté le moteur (à faire) :
- Écrire les octets dans `Application.persistentDataPath` via un fichier temporaire puis renommage, pour éviter un fichier à moitié écrit.
- Sauvegarde automatique toutes les quelques minutes réelles, à chaque changement de jour, et quand l'application passe en pause (`OnApplicationPause`). Sans progression hors ligne, rien d'autre n'est à rattraper au retour.
- Garder au moins deux fichiers (courant et précédent) : si le chargement échoue, proposer le précédent.
- Ne pas enregistrer l'heure réelle : le jeu est figé tant qu'il n'est pas ouvert.

## Planètes
Chaque type de planète change le rendement des mines, leur coût de construction et le risque de pirates :

| Type | Rendement | Coût de construction | Danger |
|---|---|---|---|
| Rocheuse | 100 % | 100 % | 100 % |
| Glacée | 90 % | 85 % | 70 % |
| Gazeuse | 130 % | 140 % | 100 % |
| Volcanique | 150 % | 120 % | 150 % |
| Aride | 80 % | 70 % | 60 % |

Un gisement premium (un sur quatre environ) a des réserves doublées et un rendement de +50 %. Sur une planète d'alliance, il exige le palier Ami. La fiche de planète doit afficher ces trois valeurs et le motif d'un refus de concession (`GameState.ConcessionError`).

## Séparatistes : ce que la fiche de diplomatie doit montrer
- Force du mouvement, garnison actuelle, compte à rebours, montant déjà financé et montant estimé pour passer.
- Récompense en cas de succès financé : concession gratuite sur le meilleur gisement de la planète libérée, palier Ami garanti auprès de la nouvelle alliance (même si sa réputation baisse), accès à ses gisements premium.
- Coût : fonds perdus, et réputation de l'alliance d'origine réduite de 150 si le mouvement réussit (60 s'il échoue). Une sécession non financée ne rapporte rien.

## Ce qui reste à faire côté simulation avant l'interface
- Écran de fin de partie : texte du résultat et score (`GameState.Score()`, `Ending()`).
- Les trois bots (`DumbBot`, `AverageBot`, `SmartBot`) peuvent servir d'adversaires de référence pour afficher un classement.

## Capitales et bourses multiples (version de sauvegarde 3)

- Le port franc (planète 0) garde la bourse centrale. Chaque alliance a une capitale (`Alliance.CapitalPlanetId`) qui héberge sa propre bourse (`Exchanges[alliance + 1]`). Une alliance née d'une sécession reçoit la planète libérée comme capitale (`RegisterAlliance`).
- Chaque bourse a son stock du joueur (`Inventories`). Les bourses d'alliance sont plus étroites (60 % de profondeur) et spécialisées : deux ressources recherchées (prix hauts) et deux en excédent (prix bas).
- Les capitales peuvent tomber (conquête, menace, destruction). Seules la sécession, la maladie et le terrorisme les épargnent. Elles ont 150 % de garnison et une alerte est journalisée sous 40 %.
- Chute : la bourse ferme, 50 % du stock du joueur y est perdu, les vaisseaux dockés sont rapatriés au port franc, les vaisseaux en route sont déroutés. Après 8 jours, l'alliance installe une nouvelle capitale sur sa planète la mieux défendue, avec un nouveau profil de bourse.
- Un vaisseau livre à la capitale choisie (`StartMission`/`StartHaul` avec `destPlanetId`, ou `SetDestination` pour le mode auto). Si la bourse devient inaccessible en route, le vaisseau est dérouté vers le port franc.
- Frais par bourse selon le palier auprès du propriétaire de la capitale. Une bourse hostile est fermée.
- Flux quotidiens (`DailyFlows`) : les stocks se déplacent des bourses saturées vers les bourses en pénurie, sauf entre capitales d'alliances ennemies (embargo).
- UI : l'écran bourse doit proposer un sélecteur de bourse, l'écran flotte une destination par vaisseau.

Limite connue : les bots livrent uniquement au port franc, l'arbitrage entre bourses n'est pas encore exploité par eux.

## Carburant (version de sauvegarde 4)

- Ressource de bourse (id 6), cotée dans chaque bourse, jamais extraite ni stockée par le joueur : elle est achetée au départ de chaque trajet, au dock du vaisseau (aller-retour, proportionnelle à la soute et à la durée du trajet).
- Offre : production mondiale quotidienne = planètes productives (contestée : moitié, menace, détruite, quarantaine : zéro) x 15 unités x un multiplicateur qui dérive entre 0,7 et 1,3. Elle se répartit entre les bourses ouvertes. Les autres flottes consomment 60 % de la production à l'équilibre, moins quand le stock baisse.
- Plafond émergent : prix en hausse quand le stock baisse, puis refus de départ (pénurie) à stock nul.
- Rationnement sous 25 % de remplissage : quota quotidien par bourse selon le palier du joueur (Allié 100 %, Ami 70 %, Neutre 40 %, Méfiant 20 %, Hostile 0).
- Dépression : remplissage moyen sous 18 %, un niveau par jour (max 15), chaque niveau baisse de 1,5 % la demande de toutes les ressources vendables. Reprise d'un niveau par jour.
- Les flux entre bourses déplacent aussi le carburant. Les bots gardent une réserve de trésorerie et cessent d'agrandir leur flotte quand le carburant dépasse 170 % de son prix de base.
- Interface : afficher prix, remplissage, quota et niveau de dépression dans l'écran bourse.
