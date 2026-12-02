using System;
using System.Diagnostics;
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
        public bool AutoSell = true, AutoLogistics = true;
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

        public void SetToast(string msg) { Toast = msg; toastTimer = 5; }

        /// <summary>Action du joueur : affiche l'erreur éventuelle et rafraîchit tout.</summary>
        public void Done(string error = null)
        {
            if (error != null) SetToast(error);
            Notify();
        }

        public void SetSpeed(int i) { SpeedIndex = i; Notify(); }

        // ---------- Parties et sauvegarde ----------

        public void NewGame(ulong seed)
        {
            G = GameState.New(seed);
            Ended = false; acc = 0; lastDay = -1; lastLog = G.Log.Count; SpeedIndex = 1; ShowMenu = false; OpenPlanetId = -1;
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
