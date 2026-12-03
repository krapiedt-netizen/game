# Space Trader

Jeu de commerce spatial idle : minage, logistique, bourses par capitale d'alliance, carburant, guerre entre alliances, menace finale. Jouable sur téléphone dans le navigateur (Blazor WebAssembly), simulation C# déterministe testée.

- `Sim/` : simulation sans dépendance au moteur.
- `Sim.Tests/` : tests xUnit (`dotnet test Sim.Tests`).
- `Sim.Headless/` : comparaison de bots (`dotnet run -c Release --project Sim.Headless -- compare 30`).
- `Web/` : interface (`dotnet publish Web -c Release -o out`).
- `docs/` : conception de l'interface et notes web.

Publication : chaque push sur `main` lance les tests puis déploie `Web` sur GitHub Pages (réglage à faire une fois : Settings, Pages, Source : GitHub Actions).

## Négoce (mise à jour)

Le jeu est centré sur l'arbitrage entre bourses : on achète sur une bourse (quantité bornée par la soute, le stock et les crédits), on envoie le cargo, la vente se fait à l'arrivée. Les mines restent un investissement : leur transporteur et la vente de leur production sont automatiques. Un délai de 8 h de jeu au dock borne le nombre de trajets. Expérience : `dotnet run -c Release --project Sim.Headless -- arb <seeds> <cargos> <pas en ticks>`.
