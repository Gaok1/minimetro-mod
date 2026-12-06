namespace MiniMetroGA
{
    using System;
    using MiniMetroGA.Integration;
    using MiniMetroGA.UI;
    using UnityEngine;

    /// <summary>
    /// O unico MonoBehaviour do mod: entrega Update (atalhos e passo do AG) e
    /// OnGUI (painel e overlay). Criado no primeiro sceneLoaded (ver ModBootstrap).
    /// </summary>
    public class ModBehaviour : MonoBehaviour
    {
        public static KeyCode ToggleKey = KeyCode.F8;
        public static KeyCode PauseKey = KeyCode.F9;
        public static KeyCode SolveKey = KeyCode.F10;
        public static KeyCode ApplyKey = KeyCode.F11;
        public static KeyCode StationKey = KeyCode.F7;

        private GaWindow _window;
        private Hud _hud;
        private Control.AutoCapture _capture;

        private void Awake()
        {
            _capture = Control.AutoCapture.TryCreate();
            _hud = new Hud();
            _window = new GaWindow { Visible = true, Hud = _hud };
            _hud.OnChip = OnChip;
            _hud.Say("MiniMetroGA " + ModInfo.Version + " carregado", UI.Theme.Accent);
            Log.Info("UI pronta. " + ToggleKey + " abre/fecha o painel.");
        }

        private void Update()
        {
            try
            {
                GameHook.Refresh();
                StationFreeze.Tick(GameHook.Current);
                if (_capture != null)
                {
                    // roteiro automatico: teclas e painel desligados (entrada humana estragaria a medida)
                    _capture.Tick();
                    _hud.Tick();
                    return;
                }

                // o indice do chip acompanha a ordem dos atalhos no Hud
                if (Input.GetKeyDown(ToggleKey)) { _window.Visible = !_window.Visible; _hud.FlashKey(0); }
                if (Input.GetKeyDown(PauseKey)) { _hud.FlashKey(1); _window.TogglePause(); }
                if (Input.GetKeyDown(SolveKey)) { _hud.FlashKey(2); _window.StartSolve(); }
                if (Input.GetKeyDown(ApplyKey)) { _hud.FlashKey(3); _window.ApplyBest(); }
                if (Input.GetKeyDown(StationKey)) { _hud.FlashKey(4); _window.ForceStations(1); }

                _window.Tick();
                _hud.Tick();
            }
            catch (Exception e)
            {
                Log.Error("Update: " + e);
            }
        }

        /// <summary>Clique nos botoes do canto: mesma acao da tecla de mesmo indice.</summary>
        private void OnChip(int index)
        {
            if (_capture != null) return;
            switch (index)
            {
                case 0: _window.Visible = !_window.Visible; break;
                case 1: _window.TogglePause(); break;
                case 2: _window.StartSolve(); break;
                case 3: _window.ApplyBest(); break;
                case 4: _window.ForceStations(1); break;
            }
        }

        private void OnGUI()
        {
            if (_capture != null) { try { _hud.Draw(); } catch (Exception) { } return; }
            try { _window.Draw(); } catch (Exception e) { Log.Error("OnGUI/window: " + e); }
            try { _hud.Draw(); } catch (Exception e) { Log.Error("OnGUI/hud: " + e); }
        }

        private void OnDestroy()
        {
            try { _window?.Dispose(); } catch (Exception) { }
        }
    }
}
