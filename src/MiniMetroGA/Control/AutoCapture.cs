namespace MiniMetroGA.Control
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using MiniMetroGA.Integration;
    using UnityEngine;

    /// <summary>
    /// Captura de snapshot sem mao humana, para os experimentos. So existe se a
    /// variavel de ambiente MINIMETROGA_CAPTURE tiver o id de uma cidade:
    ///
    ///   MINIMETROGA_CAPTURE       cidade (ex.: london)
    ///   MINIMETROGA_CAPTURE_WEEK  semana do snapshot (padrao 4)
    ///   MINIMETROGA_CAPTURE_SEED  semente do mapa (padrao 1): mesma semente, mesmo mapa
    ///   MINIMETROGA_CAPTURE_QUIT  1 fecha o jogo ao terminar (padrao 1)
    ///
    /// Roteiro: abre a cidade no modo classico com a semente dada; pula o relogio
    /// para a meia-noite de segunda da semana N (as estacoes agendadas ate la
    /// abrem no proximo Station.Update); responde as telas de upgrade das semanas
    /// puladas (linha, senao tunel/ponte, senao a primeira oferta); garante uma
    /// locomotiva por semana; captura o snapshot como o F10 e grava em
    /// experiments/snapshots/&lt;cidade&gt;_w&lt;N&gt;_s&lt;semente&gt;.txt.
    ///
    /// Tudo vai para o MiniMetroGA.log com o prefixo "CAPTURE".
    /// </summary>
    public sealed class AutoCapture
    {
        private enum Phase { WaitMenu, WaitGame, Settle, Validate, Done }

        private readonly string _city;
        private readonly int _week, _seed;
        private readonly bool _quit;
        private readonly AutoValidate _validate = AutoValidate.TryCreate();
        private Phase _phase = Phase.WaitMenu;
        private float _phaseAt, _clickAt, _screenAt;
        private int _locosBefore, _picks, _choices; // _choices: escolhas da semana (alem da locomotiva)

        public static AutoCapture TryCreate()
        {
            string city = Env("MINIMETROGA_CAPTURE");
            return string.IsNullOrEmpty(city) ? null : new AutoCapture(city);
        }

        private AutoCapture(string city)
        {
            _city = city;
            _week = EnvInt("MINIMETROGA_CAPTURE_WEEK", 4);
            _seed = EnvInt("MINIMETROGA_CAPTURE_SEED", 1);
            _quit = EnvInt("MINIMETROGA_CAPTURE_QUIT", 1) == 1;
            // a janela abre sem foco quando lancada por script: sem isso o Unity para o Update
            // (a propriedade some no strip; o capture.ps1 tambem traz a janela para frente)
            bool bg = false;
            try
            {
                var rib = typeof(Application).GetProperty("runInBackground", BindingFlags.Public | BindingFlags.Static);
                if (rib != null && rib.CanWrite) { rib.SetValue(null, true, null); bg = true; }
            }
            catch (Exception) { }
            Log.Info(string.Format("CAPTURE ativo: {0}, semana {1}, semente do mapa {2}, roda sem foco: {3}", city, _week, _seed, bg));
        }

        private float _beatAt;

        public void Tick()
        {
            if (_phase == Phase.Done) return;
            float now = Time.realtimeSinceStartup;
            var game = GameHook.Current;
            if (now > _beatAt)
            {
                _beatAt = now + 5f;
                string st = "";
                if (game != null && game.City != null)
                {
                    var scr = ScreenOf(game);
                    var bs = scr != null ? ButtonsOf(scr) : null;
                    st = string.Format(" tela={0} pendentes={1} botoes={2} pausado={3} dia={4} estacoes={5} escala={6}",
                        game.Screen, game.PendingAssetCount, bs != null ? bs.Count : -1, game.IsPaused,
                        game.City.Clock.Day, GameHook.GetAllStations(game.City).Count, game.ScheduledTimeScale);
                }
                Log.Info(string.Format("CAPTURE fase {0}, t={1:N0}s, main={2}, jogo={3}{4}", _phase, now, Main.Instance != null, game != null, st));
            }
            try
            {
                switch (_phase)
                {
                    case Phase.WaitMenu:
                        if (now < 6f || Main.Instance == null) return;
                        if (game == null)
                        {
                            var def = CityDatabase.Instance[_city];
                            if (def == null) { Finish("cidade desconhecida: " + _city); return; }
                            // o mesmo caminho do desafio diario: a semente fixa o mapa
                            var rnd = new Randomator((uint)_seed);
                            Main.Instance.StartGame(new Game(GameMode.CLASSIC, null, new City(def, rnd), rnd));
                        }
                        Enter(Phase.WaitGame, now);
                        return;

                    case Phase.WaitGame:
                        if (game == null || game.City == null) { if (now - _phaseAt > 30f) Finish("a partida nao abriu"); return; }
                        if (game.City.Clock.Time < 1.5f) return;
                        _locosBefore = GameHook.TotalLocomotives(game);
                        if (_week > 0)
                        {
                            var clock = game.City.Clock;
                            clock.Time = _week * 7 * clock.DayLength;
                        }
                        Enter(Phase.Settle, now);
                        return;

                    case Phase.Settle:
                        if (game == null) { Finish("a partida sumiu"); return; }
                        if (game.Screen == GameScreen.NewAsset) { AnswerUpgrade(game, now); return; }
                        // espera as estacoes abrirem e os premios das semanas puladas
                        if (now - _phaseAt < 2.5f) return;
                        if (game.PendingAssetCount > 0)
                        {
                            // depois do pulo a tela de upgrade nao abre sozinha: pede a tela;
                            // se ela nao montar os botoes, concede os premios direto
                            if (_screenAt == 0f) { _screenAt = now; game.Screen = GameScreen.NewAsset; return; }
                            if (now - _screenAt < 3f) return;
                            GrantDirect(game);
                            return;
                        }
                        // o jogo pode consumir os premios das semanas puladas numa tela so:
                        // completa uma locomotiva e uma escolha por semana
                        int missing = Math.Max(0, _week - (GameHook.TotalLocomotives(game) - _locosBefore));
                        for (int k = 0; k < missing; k++) game.City.UnlockUpgrade(0, AssetType.Locomotive);
                        while (_choices < _week) GrantChoice(game);
                        if (_validate != null)
                        {
                            for (int k = 0; k < _validate.Carriages; k++) game.City.UnlockUpgrade(0, AssetType.Carriage);
                            string err = _validate.Start(game, string.Format("{0}_w{1}_s{2}", _city, _week, _seed));
                            if (err != null) { Finish("VALIDATE " + err); return; }
                            Enter(Phase.Validate, now);
                            return;
                        }
                        Save(game, missing);
                        return;

                    case Phase.Validate:
                        _validate.Tick();
                        if (_validate.Done) Finish("validacao concluida");
                        return;
                }
            }
            catch (Exception e)
            {
                Finish("erro: " + e);
            }
        }

        private void AnswerUpgrade(Game game, float now)
        {
            if (now < _clickAt) return;
            var screen = ScreenOf(game);
            var buttons = screen != null ? ButtonsOf(screen) : null;
            if (buttons == null || buttons.Count == 0) return;
            NewAssetButton pick = Find(buttons, AssetType.Line) ?? Find(buttons, AssetType.Crossing)
                               ?? Find(buttons, AssetType.Bridge) ?? buttons[0];
            Log.Info("CAPTURE upgrade: " + pick.Type + " x" + pick.Count);
            screen.OnAsset(pick);
            _picks++;
            if (pick.Type != AssetType.Locomotive) _choices++;
            _clickAt = now + 0.8f; // deixa o painel seguinte entrar
        }

        /// <summary>Um premio por semana pendente: locomotiva + linha (tunel/ponte no teto de linhas).</summary>
        private void GrantDirect(Game game)
        {
            int pending = game.PendingAssetCount;
            var db = game.AssetDatabase;
            for (int k = 0; k < pending; k++)
            {
                game.City.UnlockUpgrade(0, AssetType.Locomotive);
                bool lineOk = db.GetTotalAssets(AssetType.Line) < game.City.MaxLineCount;
                var pick = lineOk && k % 2 == 0 ? AssetType.Line : AssetType.Crossing;
                game.City.UnlockUpgrade(0, pick);
                Log.Info("CAPTURE upgrade direto: Locomotive + " + pick);
                _picks++;
                _choices++;
            }
            game.PendingAssetCount = 0;
            if (game.Screen == GameScreen.NewAsset) game.Screen = GameScreen.None;
        }

        /// <summary>Escolha completada: linha e tunel/ponte alternados, linha so ate o teto da cidade.</summary>
        private void GrantChoice(Game game)
        {
            bool lineOk = game.AssetDatabase.GetTotalAssets(AssetType.Line) < game.City.MaxLineCount;
            var pick = lineOk && _choices % 2 == 0 ? AssetType.Line : AssetType.Crossing;
            game.City.UnlockUpgrade(0, pick);
            Log.Info("CAPTURE escolha completada: " + pick);
            _choices++;
        }

        private void Save(Game game, int extraLocos)
        {
            var sc = SnapshotReader.Capture(game); // pausa e congela as estacoes, como o F10
            string invalid = sc.Problem.Validate();
            if (invalid != null) { Finish("cenario rejeitado: " + invalid); return; }
            string name = string.Format("{0}_w{1}_s{2}", _city, _week, _seed);
            string path = ExperimentLog.SaveSnapshot(sc.Problem, name);
            var p = sc.Problem;
            Finish(string.Format("snapshot {0}: {1} estacoes, {2} pares, linhas {3}, locomotivas {4}, travessias {5}, {6} escolhas, +{7} locomotivas completadas",
                path ?? "(nao gravado)", p.N, p.Demands.Length, p.Lines, p.Locomotives, p.CrossingBudget, _choices, extraLocos));
        }

        private void Finish(string why)
        {
            _phase = Phase.Done;
            Log.Info("CAPTURE fim: " + why);
            if (_quit) Application.Quit();
        }

        private void Enter(Phase p, float now) { _phase = p; _phaseAt = now; }

        private static NewAssetButton Find(List<NewAssetButton> buttons, AssetType t)
        {
            foreach (var b in buttons) if (b.Type == t) return b;
            return null;
        }

        // reflexao: Game.screens -> NewAssetScreen.newAssetPanel -> buttons
        private static NewAssetScreen ScreenOf(Game game)
        {
            var f = typeof(Game).GetField("screens", BindingFlags.NonPublic | BindingFlags.Instance);
            var screens = f != null ? f.GetValue(game) as global::UI.Screen[] : null;
            return screens != null ? screens[(int)GameScreen.NewAsset] as NewAssetScreen : null;
        }

        private static List<NewAssetButton> ButtonsOf(NewAssetScreen screen)
        {
            var pf = typeof(NewAssetScreen).GetField("newAssetPanel", BindingFlags.NonPublic | BindingFlags.Instance);
            var panel = pf != null ? pf.GetValue(screen) : null;
            if (panel == null) return null;
            var bf = panel.GetType().GetField("buttons", BindingFlags.NonPublic | BindingFlags.Instance);
            return bf != null ? bf.GetValue(panel) as List<NewAssetButton> : null;
        }

        private static string Env(string k)
        {
            try { return Environment.GetEnvironmentVariable(k); } catch (Exception) { return null; }
        }

        private static int EnvInt(string k, int def)
        {
            int v;
            return int.TryParse(Env(k), out v) ? v : def;
        }
    }
}
