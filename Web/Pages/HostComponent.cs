using System;
using Microsoft.AspNetCore.Components;
using SpaceTrader.Sim;
using SpaceTrader.Web.Services;

namespace SpaceTrader.Web.Pages
{
    /// <summary>Base des vues : se redessine à chaque notification de l'hôte (environ 5 fois par seconde).</summary>
    public abstract class HostComponent : ComponentBase, IDisposable
    {
        [Inject] protected GameHost Host { get; set; }
        protected GameState G => Host.G;

        protected override void OnInitialized() { Host.Changed += OnChanged; }
        private void OnChanged() { _ = InvokeAsync(StateHasChanged); }
        public void Dispose() { Host.Changed -= OnChanged; }

        protected void Do(string error) => Host.Done(error);
    }
}
