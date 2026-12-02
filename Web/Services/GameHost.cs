using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.JSInterop;
using SpaceTrader.Sim;

namespace SpaceTrader.Web.Services
{
    /// <summary>État de la partie, boucle de temps, sauvegarde locale et assistants idle.</summary>
    public sealed class GameHost : IDisposable
    {
        public static readonly int[] Speeds = { 0, 1, 2, 5, 20 };
        private const string SaveKey = "spacetrader.save";

        private readonly IJSRuntime js;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private DotNetObjectReference<GameHost> self;
        private double acc, lastTime, saveTimer, toastTimer;
        private long lastDay = -1;
        private int lastLog;

        public GameState G;
        public int SpeedIndex = 1;
        public bool AutoSell, AutoLogistics;   // désactivés au départ : le joueur apprend la boucle à la main
        public bool ShowHelp;
        public List<Advice> Advice = new List<Advice>();
        private readonly HashSet<string> announced = new HashSet<string>();
        private double adviceTimer;
        public bool Ended, ShowMenu, HasSave, Ready;
        public string Toast;
        public int OpenPlanetId = -1;
        public int Tab;

        public event Action Changed;

        public GameHost(IJSRuntime js) { this.js = js; }

        public void Notify() => Changed?.Invoke();

        public async Task InitAsync()
        {
            self = DotNetObjectReference.Create(this);
            await js.InvokeVoidAsync("st.onHidden", self);
            string b64 = await js.InvokeAsync<string>("st.load", SaveKey);
            HasSave = !string.IsNullOrEmpty(b64);
            string opts = await js.InvokeAsync<string>("st.load", "spacetrader.opts");
            if (opts != null && opts.Length >= 3) { AutoSell = opts[0] == '1'; AutoLogistics = opts[2] == '1'; }
            if (HasSave && !TryLoad(b64)) { G = null; HasSave = false; }
            ShowMenu = G == null;
            Ready = true;
            lastTime = clock.Elapsed.TotalSeconds;
            Notify();
        }

        // ---------- Boucle ----------

        /// <summary>Avance la simulation du temps réel écoulé. Un onglet suspendu ne rattrape jamais (cap à 0,5 s).</summary>
        public void Advance()
        {
            double now = clock.Elapsed.TotalSeconds;
            double dt = Math.Min(0.5, now - lastTime);
            lastTime = now;
            if (G == null) return;
            if (toastTimer > 0) { toastTimer -= dt; if (toastTimer <= 0) Toast = null; }
            if (!Ended && G.Outcome == GameOutcome.Ongoing && SpeedIndex > 0 && !ShowMenu)
            {
                acc += dt * Speeds[SpeedIndex] * GameConfig.TicksPerDay / (double)GameConfig.RealSecondsPerDayAtX1;
                int n = (int)acc; acc -= n;
                if (n > 0) { G.Run(Math.Min(n, 6000)); AfterTicks(); }
            }
            if (!Ended && G.Outcome != GameOutcome.Ongoing) { Ended = true; _ = SaveAsync(); }
            adviceTimer += dt;
            if (adviceTimer >= 0.5) { adviceTimer = 0; if (!Ended) UpdateAdvice(); }
            saveTimer += dt;
            if (saveTimer >= 30) { saveTimer = 0; _ = SaveAsync(); }
        }

        private void AfterTicks()
        {
            if (G.Day != lastDay)
            {
                lastDay = G.Day;
                if (AutoSell) AutoSellOrders();
                if (AutoLogistics) BotTools.AssignOneToOne(G);
            }
            for (int i = lastLog; i < G.Log.Count; i++)
            {
                string l = G.Log[i];
                if (l.Contains("ALERTE") || l.Contains("tombe") || l.Contains("INVASION")) SetToast(l);
            }
            lastLog = G.Log.Count;
        }

        public void AutoSellOrders()
        {
            for (int x = 0; x < G.Exchanges.Count; x++)
            {
                if (G.ExchangePlanets[x] < 0) continue;
                for (int r = 0; r < G.Inventories[x].Length; r++)
                    G.AddSellOrder(r, G.Exchanges[x].Entries[r].BasePrice * 92 / 100, 0, x);
            }
        }

        /// <summary>Recalcule les conseils ; un conseil urgent met le jeu en pause une fois pour demander une décision.</summary>
        public void UpdateAdvice()
        {
            if (G == null) return;
            Advice = Advisor.Compute(this);
            var keys = new HashSet<string>(Advice.Select(a => a.Key));
            announced.RemoveWhere(k => !keys.Contains(k));
            foreach (var a in Advice)
                if (a.Urgent && announced.Add(a.Key) && SpeedIndex > 0)
                {
                    SpeedIndex = 0; Tab = 0; OpenPlanetId = -1;
                    SetToast("Décision requise : " + a.Title);
                }
        }

        public void SaveOptions() { _ = js.InvokeVoidAsync("st.save", "spacetrader.opts", (AutoSell ? "1" : "0") + "," + (AutoLogistics ? "1" : "0")); }

        public void SetToast(string msg) { Toast = msg; toastTimer = 5; }

        /// <summary>Action du joueur : affiche l'erreur éventuelle et rafraîchit tout.</summary>
        public void Done(string error = null)
        {
            if (error != null) SetToast(error);
            UpdateAdvice();
            SaveOptions();
            Notify();
        }

        public void SetSpeed(int i) { SpeedIndex = i; Notify(); }

        // ---------- Parties et sauvegarde ----------

        public void NewGame(ulong seed)
        {
            G = GameState.New(seed);
            Ended = false; acc = 0; lastDay = -1; lastLog = G.Log.Count; SpeedIndex = 3; ShowMenu = false; OpenPlanetId = -1;
            AutoSell = false; AutoLogistics = false; announced.Clear(); Tab = 0; ShowHelp = true;
            UpdateAdvice();
            _ = SaveAsync();
            Notify();
        }

        private bool TryLoad(string b64)
        {
            try
            {
                G = SaveGame.FromBytes(Convert.FromBase64String(b64));
                Ended = G.Outcome != GameOutcome.Ongoing;
                lastLog = G.Log.Count; lastDay = G.Day; SpeedIndex = 0;
                return true;
            }
            catch (Exception) { return false; }
        }

        public async Task ContinueAsync()
        {
            string b64 = await js.InvokeAsync<string>("st.load", SaveKey);
            if (!string.IsNullOrEmpty(b64) && TryLoad(b64)) { ShowMenu = false; Notify(); }
            else SetToast("Sauvegarde illisible");
        }

        public async Task SaveAsync()
        {
            if (G == null) return;
            try { await js.InvokeVoidAsync("st.save", SaveKey, Convert.ToBase64String(SaveGame.ToBytes(G))); HasSave = true; }
            catch (Exception) { }
        }

        public async Task ExportAsync()
        {
            if (G == null) return;
            await js.InvokeVoidAsync("st.download", "spacetrader-" + G.Seed + "-j" + G.Day + ".sav", Convert.ToBase64String(SaveGame.ToBytes(G)));
        }

        public async Task ImportAsync()
        {
            string b64 = await js.InvokeAsync<string>("st.pickFile");
            if (string.IsNullOrEmpty(b64)) return;
            if (TryLoad(b64)) { ShowMenu = false; await SaveAsync(); SetToast("Sauvegarde importée"); }
            else SetToast("Fichier invalide");
            Notify();
        }

        [JSInvokable]
        public void OnHidden()
        {
            if (G != null && !Ended) SpeedIndex = 0; // onglet masqué : pause
            _ = SaveAsync();
            Notify();
        }

        public void Dispose() => self?.Dispose();
    }
}
