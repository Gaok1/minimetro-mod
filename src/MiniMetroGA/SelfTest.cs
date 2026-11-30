using System;
using System.Collections.Generic;
using MiniMetroGA.Core;
using MiniMetroGA.Ga;
using UnityEngine;

namespace MiniMetroGA
{
    /// <summary>
    /// Teste de ponta a ponta sem mao humana. So existe se a variavel de ambiente
    /// MINIMETROGA_SELFTEST tiver o id de uma cidade (ex.: "london"):
    ///
    ///   1. abre a cidade no modo classico;
    ///   2. joga sozinho, como o modo automatico do painel: a cada
    ///      MINIMETROGA_SELFTEST_EVERY segundos (default 6) pausa, otimiza, mexe
    ///      na rede (Applier, so no que mudou) e despausa, em velocidade 2x, ate
    ///      MINIMETROGA_SELFTEST_SECONDS (default 180) ou o game over. Com
    ///      MINIMETROGA_SELFTEST_PAUSE=0 o jogo segue rodando enquanto calcula;
    ///   3. segunda-feira: o UpgradeAdvisor escolhe o upgrade pela recomendacao
    ///      do nucleo e poe o interchange onde ele mandar;
    ///   4. loga o placar e, com MINIMETROGA_SELFTEST_QUIT=1, fecha o jogo.
    ///
    /// Com MINIMETROGA_SELFTEST_START_WEEK=N a partida pula para a semana N antes
    /// da primeira rodada (Core/WeekJump): estacoes, upgrades e demanda daquela
    /// semana, rede vazia.
    ///
    /// A cidade sai de MINIMETROGA_SELFTEST_SEED, como no desafio diario (um
    /// Randomator so para City e Game): o CityPlanner sorteia com ele as
    /// estacoes (lugar, forma, hora de abrir), o StationSchedule o spawn de
    /// passageiros e a NewAssetScreen as ofertas de upgrade. Sem a variavel a
    /// semente e sorteada e logada, entao toda partida da para repetir. O fim
    /// vai tambem para MiniMetroGA/selftest.jsonl, uma linha por partida, com
    /// MINIMETROGA_SELFTEST_LABEL para separar configuracoes
    /// (tools/selftest/summary.py compara).
    ///
    /// Com MINIMETROGA_SELFTEST_MODE=validate, de tempos em tempos (a cada
    /// MINIMETROGA_VALIDATE_GAP s reais, default 20) aplica a melhor rede e a
    /// CONGELA por MINIMETROGA_VALIDATE_WINDOW s de jogo (default 30), medindo no
    /// jogo o que o modelo previu (ValidationWindow -> validation.jsonl).
    ///
    /// Tudo vai para o MiniMetroGA.log com o prefixo "SELFTEST".
    /// </summary>
    public sealed class SelfTest
    {
        private enum Phase { WaitMenu, WaitGame, Jump, FirstSolve, Play, Solving, Done }

        private readonly string _city;
        private readonly float _duration;
        private readonly float _every;
        private readonly bool _quit;
        private readonly bool _freezeStations;
        private readonly bool _singleSolution;
        private readonly float _releaseStationsAfter;
        private bool _stationsReleased;
        private int _fixedStationCount;
        private Phase _phase = Phase.WaitMenu;
        private float _t0, _phaseAt, _nextSolve;
        private readonly EngineHost _host = new EngineHost();
        private readonly bool _pauseWhileSolving;
        private bool _pausedByUs;

        /// <summary>Quem escolhe o upgrade (do ModBehaviour, dividido com o painel).</summary>
        public UpgradeAdvisor Advisor;
        private Snapshot _snap;
        private int _rounds, _applied;
        private long _nativeMsTotal;
        private int _maxStations;
        private int _skipped;
        private int _passLost;
        private int _settleWaits;
        private readonly int _startWeek;
        private WeekJump _jump;
        private readonly bool _validate;
        private readonly float _valWindow, _valGap;
        private readonly int _valFromDay;
        private float _nextWindow;
        private ValidationWindow _window;
        private int _windows;
        private readonly uint _seed;
        private readonly string _label;
        private string _map = "";
        private int _linesRemoved;
        /// <summary>Linhas apagadas em cada uma das ultimas 10 aplicacoes.</summary>
        private readonly List<int> _removedRecent = new List<int>();
        private readonly Autopsy _autopsy = new Autopsy();
        private float _nextAlarmCheck;
        private string _overflow;

        /// <summary>O self-test esta dirigindo a partida (o painel nao pode aplicar rede).</summary>
        public bool OwnsGame => _phase != Phase.Done && _phase != Phase.WaitMenu;

        public static SelfTest TryCreate()
        {
            string city = Env("MINIMETROGA_SELFTEST");
            if (string.IsNullOrEmpty(city)) return null;
            return new SelfTest(city);
        }

        private SelfTest(string city)
        {
            _city = city;
            _duration = ParseF(Env("MINIMETROGA_SELFTEST_SECONDS"), 180f);
            _every = ParseF(Env("MINIMETROGA_SELFTEST_EVERY"), 6f);
            _quit = Env("MINIMETROGA_SELFTEST_QUIT") == "1";
            _freezeStations = Env("MINIMETROGA_SELFTEST_FREEZE_STATIONS") == "1";
            _singleSolution = Env("MINIMETROGA_SELFTEST_SINGLE_SOLUTION") == "1";
            _releaseStationsAfter = ParseF(Env("MINIMETROGA_SELFTEST_RELEASE_STATIONS_AFTER"), 0f);
            _validate = Env("MINIMETROGA_SELFTEST_MODE") == "validate";
            _valWindow = ParseF(Env("MINIMETROGA_VALIDATE_WINDOW"), 30f);
            _valGap = ParseF(Env("MINIMETROGA_VALIDATE_GAP"), 20f);
            _valFromDay = (int)ParseF(Env("MINIMETROGA_VALIDATE_FROM_DAY"), 0f);
            _pauseWhileSolving = Env("MINIMETROGA_SELFTEST_PAUSE") != "0";
            _startWeek = (int)ParseF(Env("MINIMETROGA_SELFTEST_START_WEEK"), 0f);
            _label = Env("MINIMETROGA_SELFTEST_LABEL") ?? "";
            if (!uint.TryParse(Env("MINIMETROGA_SELFTEST_SEED"), out _seed) || _seed == 0)
                _seed = (uint)new System.Random().Next(1, int.MaxValue);
            Log.Info("SELFTEST ativo: cidade=" + city + " semente=" + _seed + " duracao=" + _duration + "s intervalo=" + _every + "s reinicio sem filas"
                     + (_startWeek > 0 ? " largada na semana " + _startWeek : "") + (_label.Length > 0 ? " rotulo=" + _label : ""));
        }

        public static GaConfig Cfg()
        {
            // Cada aplicacao reinicia a rede; nao ha pesos de transicao.
            return new GaConfig
            {
                PopulationSize = 200, Generations = 5000, TimeBudgetMs = 1500, Seed = 4242, DumpProblem = true,
                ChangeWeight = 0f, TransientWeight = 0f,
            };
        }

        public void Tick()
        {
            float now = Time.realtimeSinceStartup;
            var game = GameHook.Current;
            switch (_phase)
            {
                case Phase.WaitMenu:
                    if (now < 6f || Main.Instance == null) return;
                    if (game == null)
                    {
                        var def = CityDatabase.Instance[_city];
                        if (def == null) { Fail("cidade desconhecida: " + _city); return; }
                        Log.Info("SELFTEST abrindo " + _city + " (classico, semente " + _seed + ")");
                        // o mesmo caminho do desafio diario (DailyChallengeScreen.Play)
                        var rnd = new Randomator(_seed);
                        Main.Instance.StartGame(new Game(GameMode.CLASSIC, null, new City(def, rnd), rnd));
                    }
                    Enter(Phase.WaitGame);
                    return;

                case Phase.WaitGame:
                    if (game == null || game.City == null) { if (now - _phaseAt > 30f) Fail("a partida nao abriu"); return; }
                    if (game.City.Clock.Time < 1.5f) return;
                    if (_map.Length == 0)
                    {
                        _map = MapPrint(game.City);
                        Log.Info("SELFTEST mapa: " + _map);
                    }
                    if (_startWeek > 0 && _jump == null)
                    {
                        _jump = WeekJump.Start(game, _startWeek);
                        Enter(Phase.Jump);
                        return;
                    }
                    StartFirstSolve(game);
                    return;

                case Phase.Jump:
                    if (game == null) { Finish("a partida sumiu"); return; }
                    // o jogo abre as estacoes e agenda os premios das semanas
                    // puladas nos proximos pulsos; o recomendador escolhe cada um
                    if (Advisor != null && Advisor.Tick(game, Cfg(), true)) return;
                    if (now - _phaseAt < 2f || SafePendingAssets(game) > 0) return;
                    _jump.Finish(game);
                    StartFirstSolve(game);
                    return;

                case Phase.FirstSolve:
                    if (_host.IsRunning) return;
                    if (_host.Status == GaState.Failed) { Fail("nativo falhou: " + _host.Error); return; }
                    Log.Info(string.Format("SELFTEST nativo: {0} geracoes, {1} avaliacoes em {2} ms ({3:N1} us/aval de CPU, {4} do cache), melhor {5:N2}, rede atual {6}",
                        _host.Generation, _host.EvaluationsDone, _host.ElapsedMs, _host.MicrosPerEval,
                        _host.CacheHits, _host.BestFitness, Fmt(_host.CurrentNetworkFitness)));
                    _autopsy.Predict(game, _host, _host.SnapshotRef, ApplyBest(game), Cfg());
                    if (_phase == Phase.Done) return;
                    try { game.ScheduledTimeScale = TimeScale.Double; } catch (Exception) { }
                    _t0 = now;
                    _nextSolve = now + _every;
                    _nextWindow = now + _valGap;
                    Enter(Phase.Play);
                    return;

                case Phase.Play:
                    if (game == null) { Finish("a partida sumiu"); return; }
                    if (SafeOver(game))
                    {
                        if (_window != null) _window.Abort(game, "game over");
                        _overflow = _autopsy.Report(game);
                        Finish("game over");
                        return;
                    }
                    if (now >= _nextAlarmCheck)
                    {
                        _autopsy.CheckAlarms(game);
                        _nextAlarmCheck = now + 0.5f;
                    }
                    if (Advisor != null && Advisor.Tick(game, Cfg(), true)) return;
                    if (now - _t0 > _duration)
                    {
                        if (_window != null) _window.Abort(game, "tempo esgotado");
                        Finish("tempo esgotado");
                        return;
                    }
                    if (_window != null)
                    {
                        // rede congelada: so mede
                        _window.Tick(game);
                        if (!_window.Done) return;
                        _window = null;
                        _nextWindow = now + _valGap;
                        _nextSolve = now;
                    }
                    int stationCount = GameHook.GetAllStations(game.City).Count;
                    _maxStations = Math.Max(_maxStations, stationCount);
                    if (_freezeStations && !_stationsReleased && _releaseStationsAfter > 0f && now - _t0 >= _releaseStationsAfter)
                    {
                        StationGrowth.SetFrozen(game, false);
                        _stationsReleased = true;
                        Log.Info("SELFTEST bloqueio conferido; liberando apos " + _releaseStationsAfter + "s com " + stationCount + " estacoes.");
                    }
                    if (_freezeStations && !_stationsReleased && stationCount != _fixedStationCount)
                    { Fail("o numero de estacoes mudou com o bloqueio ligado"); return; }
                    if (_singleSolution) return;
                    if (now < _nextSolve) return;
                    if (Advisor != null && Advisor.Busy) return;
                    _snap = Snapshot.Capture(game, Cfg());
                    if (_snap == null) { _nextSolve = now + _every; return; }
                    if (_snap.N > _maxStations) _maxStations = _snap.N;
                    _autopsy.Record(game);
                    if (_pauseWhileSolving && !SafePaused(game))
                    {
                        // o jogador pode pausar e pensar; o modo automatico do painel faz igual
                        game.IsPaused = true;
                        _pausedByUs = true;
                    }
                    _host.Start(_snap, Cfg());
                    Enter(Phase.Solving);
                    return;

                case Phase.Solving:
                    if (_host.IsRunning) return;
                    _rounds++;
                    _nativeMsTotal += _host.ElapsedMs;
                    if (_host.Status == GaState.Done && game != null && !SafeOver(game))
                    {
                        string why;
                        Genome applied = null;
                        if (_validate && now >= _nextWindow && SafeDay(game) >= _valFromDay)
                        {
                            // janela de validacao: aplica e congela
                            var best = _host.BestClone();
                            applied = ApplyBest(game);
                            if (_phase == Phase.Done) return;
                            _window = ValidationWindow.Begin(++_windows, game, _host.SnapshotRef, best, _host, _valWindow);
                            if (_window == null) Log.Warn("VALIDACAO: sem previsao do modelo, janela pulada");
                            else Log.Info("VALIDACAO janela " + _windows + " aberta por " + _valWindow + " s de jogo");
                        }
                        else if (_host.WorthApplying(_host.BestClone(), Cfg().AutoApplyMinGain, out why)) applied = ApplyBest(game);
                        else { _skipped++; Log.Info("SELFTEST mantida: " + why); }
                        _autopsy.Predict(game, _host, _host.SnapshotRef, applied, Cfg());
                    }
                    if (_phase == Phase.Done) return;
                    if (_pausedByUs && game != null)
                    {
                        // Game.IsPaused conta as locomotivas de toda linha: se o
                        // jogo ficou num estado quebrado, a rodada segue mesmo assim
                        try { game.IsPaused = false; }
                        catch (Exception e) { Log.Warn("SELFTEST: despausar estourou: " + e.Message); }
                        _pausedByUs = false;
                    }
                    Log.Info(string.Format("SELFTEST rodada {0}: semana {1}, {2} estacoes, placar {3}, {4} ms, melhor {5:N1} (rede atual {6}){7}",
                        _rounds, SafeWeek(game), _snap.N, SafeScore(game), _host.ElapsedMs, _host.BestFitness,
                        Fmt(_host.CurrentNetworkFitness), _host.Status == GaState.Failed ? " ERRO " + _host.Error : ""));
                    _nextSolve = now + _every;
                    Enter(Phase.Play);
                    return;
            }
        }

        private void StartFirstSolve(Game game)
        {
            if (_freezeStations)
            {
                StationGrowth.SetFrozen(game, true);
                _fixedStationCount = GameHook.GetAllStations(game.City).Count;
            }
            _snap = Snapshot.Capture(game, Cfg());
            if (_snap == null) { Fail("snapshot nulo"); return; }
            _maxStations = Math.Max(_maxStations, _snap.N);
            Log.Info(string.Format("SELFTEST snapshot: {0} estacoes ativas, {1} futuras",
                _snap.N, GameHook.GetFutureStations(game.City).Count));
            _host.Start(_snap, Cfg());
            if (!_host.IsNative) { Fail("nucleo nativo nao iniciou: " + _host.NativeNote); return; }
            Enter(Phase.FirstSolve);
        }

        /// <summary>Aplica a melhor rede; devolve o genoma aplicado (null se nao havia).</summary>
        private Genome ApplyBest(Game game)
        {
            var best = _host.BestClone();
            if (best == null || game == null) return null;
            var res = Applier.Apply(game, _host.SnapshotRef, best);
            if (!res.Ok) { _pausedByUs = false; Fail("aplicacao: " + res.Message); return null; }
            _applied++;
            _linesRemoved += res.LinesRemoved;
            _removedRecent.Add(res.LinesRemoved);
            if (_removedRecent.Count > 10) _removedRecent.RemoveAt(0);
            // Passageiros removidos intencionalmente pelo reinicio de cada solucao.
            if (res.PassengersAfter < res.PassengersBefore) _passLost += res.PassengersBefore - res.PassengersAfter;
            Log.Info("SELFTEST aplicado: " + res.Message + " | " + best.Describe(_host.SnapshotRef).Replace("\n", " ; "));
            return best;
        }

        private void Finish(string why)
        {
            var game = GameHook.Current;
            if (_pausedByUs && game != null) { try { game.IsPaused = false; } catch (Exception) { } }
            Log.Info(string.Format("SELFTEST FIM ({0}): placar {1}, semana {2}, {3} rodadas, {4} aplicadas, {5} mantidas, {6} upgrades, {7} interchanges, ate {8} estacoes, {9:N0} ms medios por rodada, {10} janelas de validacao, {11} passageiros zerados ao aplicar, {12} rodadas esperaram a rede assentar",
                why, SafeScore(game), SafeWeek(game), _rounds, _applied, _skipped,
                Advisor != null ? Advisor.Picks : 0, Advisor != null ? Advisor.InterchangesPlaced : 0, _maxStations,
                _rounds > 0 ? _nativeMsTotal / (double)_rounds : 0.0, _windows, _passLost, _settleWaits));
            WriteSummary(game, why);
            Enter(Phase.Done);
            if (_quit) Application.Quit();
        }

        /// <summary>Uma linha por partida em selftest.jsonl.</summary>
        private void WriteSummary(Game game, string why)
        {
            int recent = 0;
            foreach (int r in _removedRecent) recent += r;
            var sb = new System.Text.StringBuilder(512);
            sb.Append("{\"label\":").Append(Jsonl.Str(_label))
              .Append(",\"city\":").Append(Jsonl.Str(_city))
              .Append(",\"seed\":").Append(_seed)
              .Append(",\"map\":").Append(Jsonl.Str(_map))
              .Append(",\"start_week\":").Append(_startWeek)
              .Append(",\"change_weight\":").Append(Jsonl.Num(Cfg().ChangeWeight))
              .Append(",\"transient_weight\":").Append(Jsonl.Num(Cfg().TransientWeight))
              .Append(",\"end\":").Append(Jsonl.Str(why))
              .Append(",\"score\":").Append(SafeScore(game))
              .Append(",\"week\":").Append(SafeWeek(game))
              .Append(",\"day\":").Append(SafeDay(game))
              .Append(",\"seconds\":").Append(Jsonl.Num(Time.realtimeSinceStartup - _t0))
              .Append(",\"rounds\":").Append(_rounds)
              .Append(",\"applied\":").Append(_applied)
              .Append(",\"kept\":").Append(_skipped)
              .Append(",\"lines_removed\":").Append(_linesRemoved)
              .Append(",\"lines_removed_last10\":").Append(recent)
              .Append(",\"max_stations\":").Append(_maxStations)
              .Append(",\"upgrades\":").Append(Advisor != null ? Advisor.Picks : 0)
              .Append(",\"interchanges\":").Append(Advisor != null ? Advisor.InterchangesPlaced : 0)
              .Append(",\"passengers_lost\":").Append(_passLost)
              .Append(",\"stations_frozen\":").Append(_freezeStations ? "true" : "false")
              .Append(",\"single_solution\":").Append(_singleSolution ? "true" : "false")
              .Append(",\"settle_waits\":").Append(_settleWaits)
              .Append(",\"alarms\":").Append(_autopsy.AlarmsJson())
              .Append(",\"overflow\":").Append(_overflow ?? "null")
              .Append('}');
            Jsonl.Append("selftest.jsonl", sb.ToString());
        }

        /// <summary>
        /// Impressao digital da cidade sorteada: lugar, forma e hora de abrir de
        /// todas as estacoes (as futuras ja existem na largada). Mesma semente,
        /// mesma impressao; e o que prova que a semente pegou.
        /// </summary>
        private static string MapPrint(City city)
        {
            uint h = 2166136261u;
            var all = GameHook.GetAllStations(city);
            int active = all.Count;
            foreach (var s in GameHook.GetFutureStations(city)) all.Add(s);
            foreach (var s in all)
            {
                try
                {
                    h = Mix(h, (int)Math.Round(s.Position.x * 100f));
                    h = Mix(h, (int)Math.Round(s.Position.y * 100f));
                    h = Mix(h, (int)s.Type);
                    h = Mix(h, (int)Math.Round(s.ActiveTime * 10f));
                }
                catch (Exception) { }
            }
            return string.Format("{0} estacoes ({1} ativas), {2}", all.Count, active, h.ToString("x8"));
        }

        /// <summary>FNV-1a, byte a byte.</summary>
        private static uint Mix(uint h, int v)
        {
            unchecked
            {
                for (int k = 0; k < 4; k++)
                {
                    h ^= (uint)(v >> (8 * k)) & 0xffu;
                    h *= 16777619u;
                }
            }
            return h;
        }

        private void Fail(string why)
        {
            Log.Error("SELFTEST FALHOU: " + why);
            Enter(Phase.Done);
            if (_quit) Application.Quit();
        }

        private void Enter(Phase p)
        {
            _phase = p;
            _phaseAt = Time.realtimeSinceStartup;
        }

        private static string Fmt(double v)
        {
            return double.IsNaN(v) || v > double.MaxValue * 0.5 ? "-" : v.ToString("N1");
        }

        private static bool SafeOver(Game g) { try { return g.IsOver; } catch (Exception) { return false; } }
        private static bool SafePaused(Game g) { try { return g.IsPaused; } catch (Exception) { return false; } }
        private static int SafePendingAssets(Game g) { try { return g.PendingAssetCount; } catch (Exception) { return 0; } }
        private static int SafeScore(Game g) { try { return g != null ? g.Score : -1; } catch (Exception) { return -1; } }
        private static int SafeWeek(Game g) { try { return g != null ? g.City.Clock.Week : -1; } catch (Exception) { return -1; } }
        private static int SafeDay(Game g) { try { return g != null ? g.City.Clock.Day : -1; } catch (Exception) { return -1; } }

        private static string Env(string k)
        {
            try { return Environment.GetEnvironmentVariable(k); } catch (Exception) { return null; }
        }

        private static float ParseF(string s, float def)
        {
            float v;
            return !string.IsNullOrEmpty(s) && float.TryParse(s, out v) ? v : def;
        }
    }
}
