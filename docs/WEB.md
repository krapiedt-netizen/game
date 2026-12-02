# Version web (Blazor WebAssembly)

La simulation `Sim` est compilée telle quelle dans `Web/`.

## Construire
`dotnet publish Web -c Release -o out` puis servir `out/wwwroot` avec n'importe quel hébergeur statique (types MIME `.wasm` requis). `index.html` utilise `<base href="./">` : fonctionne dans un sous-dossier (GitHub Pages).

## Structure
- `Services/GameHost` : partie, boucle de temps (pause, x1, x2, x5, x20), sauvegarde `localStorage`, export/import de fichier, pause quand l'onglet est masqué.
- `Pages/*.razor` : Carte (SVG), Bourse, Flotte, Alliances, Plus, fiche planète, menu, fin de partie.
- `wwwroot/sw.js` : cache hors connexion (nécessite un hébergement hors bac à sable).

## Limites
- La sauvegarde vit dans le navigateur : effacer les données du site l'efface.
- Équilibrage validé avec des bots uniquement.
