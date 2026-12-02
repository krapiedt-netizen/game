# Space Trader

Jeu de commerce spatial idle : minage, logistique, bourses par capitale d'alliance, carburant, guerre entre alliances, menace finale. Jouable sur téléphone dans le navigateur (Blazor WebAssembly), simulation C# déterministe testée.

- `Sim/` : simulation sans dépendance au moteur.
- `Sim.Tests/` : tests xUnit (`dotnet test Sim.Tests`).
- `Sim.Headless/` : comparaison de bots (`dotnet run -c Release --project Sim.Headless -- compare 30`).
- `Web/` : interface (`dotnet publish Web -c Release -o out`).
- `docs/` : conception de l'interface et notes web.

Publication : chaque push sur `main` lance les tests puis déploie `Web` sur GitHub Pages (réglage à faire une fois : Settings, Pages, Source : GitHub Actions).
