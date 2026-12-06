namespace MiniMetroGA.Control
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using MiniMetroGA.Integration;
    using MiniMetroGA.Optimizer.Algorithms;
    using MiniMetroGA.Optimizer.Model;
    using UnityEngine;

    /// <summary>
    /// Teste A/B do modelo com frota no jogo, sem mao humana. Roda depois do
    /// roteiro do <see cref="AutoCapture"/> (mesma cidade, semente e semana, entao
    /// o mesmo mapa) quando MINIMETROGA_VALIDATE tem o modelo:
    ///
    ///   MINIMETROGA_VALIDATE            static | fleet
    ///   MINIMETROGA_VALIDATE_GASEED     semente do AG (padrao 1)
    ///   MINIMETROGA_VALIDATE_POP/GENS   populacao e geracoes (120 / 300)
    ///   MINIMETROGA_VALIDATE_CARRIAGES  vagoes concedidos antes do snapshot (0)
    ///   MINIMETROGA_VALIDATE_DAYS       dias medidos (10), depois de WARMUP dias (1)
    ///   MINIMETROGA_VALIDATE_SPEED      escala de tempo do jogo (4)
    ///
    /// static: AG do artigo e a frota extra pela regra fixa do Aplicar.
    /// fleet:  AG com o modelo com frota e a frota que ele escolheu.
    /// Com as estacoes congeladas e sem fim de jogo por lotacao, mede: passageiros
    /// criados e entregues, passageiros vivos (Little: tempo medio no sistema =
    /// vivos / taxa de chegada), fila acima da capacidade e a maior lotacao
    /// continua de uma estacao (o jogo perde com ~47 s), e o tempo de volta dos trens.
    /// Grava uma linha em experiments/validate.csv.
    /// </summary>
    public sealed class AutoValidate
    {
        private enum Phase { Run, Done }

        private readonly string _model;
        private readonly int _gaSeed, _pop, _gens, _days, _warmup;
        private readonly float _speed;
        public readonly int Carriages;

        private Phase _phase = Phase.Run;
        private Game _game;
        private string _tag;
        private Evaluation _pred;       // modelo com frota, com a frota que ficou no jogo
        private Evaluation _predStatic; // modelo estatico
        private Network _net;
        private Problem _problem;
        private NetworkApplier.Result _apply;
        private double _gaSeconds;

        // medicao
        private float _t0, _tEnd, _tWarm;
        private bool _measuring;
        private int _score0, _spawn0;
        private double _aliveInt, _stationInt, _overInt, _dtSum;
        private int _maxQueue;
        private float[] _overRun;
        private float _maxOverRun;
        private int _overStations;
        private Station[] _stations;
        private float _beatAt;

        public static AutoValidate TryCreate()
        {
            string m = Env("MINIMETROGA_VALIDATE");
            if (string.IsNullOrEmpty(m)) return null;
            return new AutoValidate(m.ToLowerInvariant());
        }

        private AutoValidate(string model)
        {
            _model = model == "fleet" ? "fleet" : "static";
            _gaSeed = EnvInt("MINIMETROGA_VALIDATE_GASEED", 1);
            _pop = EnvInt("MINIMETROGA_VALIDATE_POP", 120);
            _gens = EnvInt("MINIMETROGA_VALIDATE_GENS", 300);
            Carriages = EnvInt("MINIMETROGA_VALIDATE_CARRIAGES", 0);
            _days = EnvInt("MINIMETROGA_VALIDATE_DAYS", 10);
            _warmup = EnvInt("MINIMETROGA_VALIDATE_WARMUP", 1);
            _speed = EnvInt("MINIMETROGA_VALIDATE_SPEED", 4);
            Log.Info(string.Format("VALIDATE ativo: modelo {0}, semente do AG {1}, pop {2}, ger {3}, vagoes {4}, {5}+{6} dias a {7}x",
                _model, _gaSeed, _pop, _gens, Carriages, _warmup, _days, _speed));
        }

        public bool Done { get { return _phase == Phase.Done; } }

        /// <summary>Otimiza o snapshot, aplica a rede e liga a medicao. Devolve null ou o motivo da falha.</summary>
        public string Start(Game game, string tag)
        {
            _game = game;
            _tag = tag;
            game.IsPaused = true;
            StationFreeze.Freeze(game); // antes da captura: nenhuma estacao abre depois do snapshot
            var sc = SnapshotReader.Capture(game);
            string invalid = sc.Problem.Validate();
            if (invalid != null) return "cenario rejeitado: " + invalid;
            var p = sc.Problem;
            _problem = p;
            ExperimentLog.SaveSnapshot(p, tag);

            var stat = new FitnessWeights();
            var fleet = new FitnessWeights { Fleet = true };
            var prm = new GaParameters { PopulationSize = _pop, Generations = _gens, Seed = _gaSeed };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var ga = new GeneticAlgorithm(p, prm, _model == "fleet" ? fleet : stat);
            ga.Run();
            _gaSeconds = sw.Elapsed.TotalSeconds;
            _net = ga.Best;

            var evFleet = new Evaluator(p, fleet);
            int[] trains = null, cars = null;
            if (_model == "fleet")
            {
                var plan = evFleet.Evaluate(_net);
                trains = plan.Trains; cars = plan.Carriages;
            }
            _apply = NetworkApplier.Apply(sc, _net, -1, trains, cars);
            Log.Info("VALIDATE aplicado: " + _apply.Message);
            if (_apply.TrainsByLine == null) return "aplicar falhou: " + _apply.Message;

            _pred = evFleet.EvaluateWithFleet(_net, _apply.TrainsByLine, _apply.CarriagesByLine);
            _predStatic = new Evaluator(p, stat).Evaluate(_net);
            Log.Info(string.Format(CultureInfo.InvariantCulture,
                "VALIDATE previsto: F-frota {0:F4}, F-estatico {1:F4}, tempo {2:F1} s (espera {3:F1}), nao cabe {4:P1}, sem caminho {5:P1}, AG {6:F1} s",
                _pred.Fitness, _predStatic.Fitness, _pred.MeanTime, _pred.MeanWait, _pred.StrandedShare, _pred.UnservedShare, _gaSeconds));

            _stations = sc.Stations;
            _overRun = new float[_stations.Length];
            try { game.ScheduledTimeScale = new TimeScale(_speed); } catch (Exception e) { Log.Warn("VALIDATE escala: " + e.Message); }
            try { QualitySettings.vSyncCount = 0; Application.targetFrameRate = 240; } catch (Exception e) { Log.Warn("VALIDATE quadros: " + e.Message); }
            game.IsPaused = false;
            float day = game.City.Clock.DayLength;
            _t0 = game.City.Clock.Time;
            _lastT = _t0;
            _stallSince = Time.realtimeSinceStartup;
            _tWarm = _t0 + _warmup * day;
            _tEnd = _tWarm + _days * day;
            return null;
        }

        public void Tick()
        {
            if (_phase == Phase.Done) return;
            var game = GameHook.Current;
            if (game != _game || game == null || game.City == null) { Finish("a partida sumiu"); return; }
            if (game.IsPaused) game.IsPaused = false; // o jogo pausa ao perder o foco
            if (game.Screen == GameScreen.NewAsset) game.Screen = GameScreen.None;
            var clock = game.City.Clock;
            float t = clock.Time;
            float now = Time.realtimeSinceStartup;

            // fim de jogo de verdade (regra do jogo): anota quando e segue medindo sem lotacao
            if (game.IsOver || game.Screen == GameScreen.GameOver)
            {
                if (_gameOverAt < 0f)
                {
                    _gameOverAt = t - _t0;
                    Log.Info(string.Format(CultureInfo.InvariantCulture, "VALIDATE fim de jogo em t={0:F1} s (dia {1})", _gameOverAt, clock.Day));
                }
                try
                {
                    game.CanStationsOvercrowd = false;
                    game.ResetOvercrowdedStation();
                    game.IsOver = false;
                    game.Screen = GameScreen.None;
                }
                catch (Exception e) { Log.Warn("VALIDATE retomar: " + e.Message); }
            }
            if (_gameOverAt >= 0f && game.CanStationsOvercrowd) game.CanStationsOvercrowd = false;

            if (now > _beatAt)
            {
                _beatAt = now + 10f;
                Log.Info(string.Format(CultureInfo.InvariantCulture, "VALIDATE t={0:F0}/{1:F0} pontos={2} vivos={3}",
                    t - _t0, _tEnd - _t0, game.Score, CountAlive()));
            }

            float dt = t - _lastT;
            _lastT = t;
            // relogio parado (fim de jogo que nao retomou): fecha com o que tem
            if (dt > 0f) _stallSince = now;
            else if (now - _stallSince > 20f) { _stalled = true; Report(game); return; }
            if (dt <= 0f) return;

            int queued = 0, over = 0;
            for (int i = 0; i < _stations.Length; i++)
            {
                var st = _stations[i];
                int c = st.PeepCount, cap = st.PeepCapacity;
                queued += c;
                if (c > cap)
                {
                    over += c - cap;
                    if (_measuring && _overRun[i] == 0f) _overStations++;
                    _overRun[i] += dt;
                    if (_overRun[i] > _maxOverRun) _maxOverRun = _overRun[i];
                }
                else _overRun[i] = 0f;
                if (_measuring && c > _maxQueue) _maxQueue = c;
            }

            if (!_measuring)
            {
                if (t < _tWarm) return;
                _measuring = true;
                _score0 = game.Score;
                _spawn0 = game.City.NextPeepId;
                return;
            }
            _dtSum += dt;
            _aliveInt += CountAlive() * (double)dt;
            _stationInt += queued * (double)dt;
            _overInt += over * (double)dt;
            if (t >= _tEnd) Report(game);
        }

        private float _gameOverAt = -1f, _stallSince;
        private bool _stalled;
        private float _lastT;

        /// <summary>Passageiros nas estacoes e a bordo (City.PeepCount nao bate com isso).</summary>
        private int CountAlive()
        {
            int n = 0;
            for (int i = 0; i < _stations.Length; i++) n += _stations[i].PeepCount;
            for (int l = 0; l < _apply.LineByGenome.Length; l++)
            {
                var line = _apply.LineByGenome[l];
                if (line == null) continue;
                try
                {
                    int tc = line.TrainCount;
                    for (int k = 0; k < tc; k++) { var tr = line.GetTrain(k); if (tr != null) n += tr.PeepCount; }
                }
                catch (Exception) { }
            }
            return n;
        }

        private void Report(Game game)
        {
            double T = Math.Max(1e-6, _dtSum);
            int delivered = game.Score - _score0;
            int spawned = game.City.NextPeepId - _spawn0;
            double arrival = spawned / T;
            double alive = _aliveInt / T;
            double timeInSystem = arrival > 0 ? alive / arrival : 0;

            // volta dos trens: o que o jogo estima x o que o modelo preve, por linha do genoma
            var cyc = new StringBuilder();
            double ratioSum = 0, stopNum = 0, stopDen = 0; int ratioN = 0;
            for (int l = 0; l < _apply.LineByGenome.Length; l++)
            {
                var line = _apply.LineByGenome[l];
                if (line == null) continue;
                int tc = 0;
                double est = 0;
                try
                {
                    tc = line.TrainCount;
                    for (int k = 0; k < tc; k++) { var tr = line.GetTrain(k); if (tr != null) est += tr.EstimatedCycleTime; }
                }
                catch (Exception) { }
                if (tc > 0) est /= tc;
                double model = _pred.CycleSeconds != null ? _pred.CycleSeconds[l] : 0;
                var r = _net.Lines[l];
                double len = 0;
                for (int k = 1; k < r.Count; k++) len += _problem.Distance(r[k - 1], r[k]);
                cyc.Append(string.Format(CultureInfo.InvariantCulture, "{0}L{1}:n{2},len{3:F0},t{4},c{5},jogo{6:F1},modelo{7:F1}",
                    cyc.Length > 0 ? " " : "", l + 1, r.Count, len, _apply.TrainsByLine[l], _apply.CarriagesByLine[l], est, model));
                if (est > 0 && model > 0) { ratioSum += est / model; ratioN++; }
                // parada efetiva: o que sobra da volta depois do trilho a velocidade de cruzeiro
                if (est > 0 && r.Count > 1) { stopNum += est - 2 * len / _problem.TrainSpeed; stopDen += 2 * (r.Count - 1); }
            }

            var inv = CultureInfo.InvariantCulture;
            int trains = 0, cars = 0;
            foreach (var x in _apply.TrainsByLine) trains += x;
            foreach (var x in _apply.CarriagesByLine) cars += x;
            string row = string.Join(";", new[]
            {
                DateTime.Now.ToString("s", inv), _tag, _model, _gaSeed.ToString(inv), _speed.ToString(inv),
                _stations.Length.ToString(inv), _pred.LinesUsed.ToString(inv), trains.ToString(inv), cars.ToString(inv),
                _apply.SpareTrains.ToString(inv), _apply.SpareCarriages.ToString(inv), _apply.LinesMismatched.ToString(inv),
                _predStatic.Fitness.ToString("F5", inv), _pred.Fitness.ToString("F5", inv),
                _pred.MeanTime.ToString("F2", inv), _pred.MeanWait.ToString("F2", inv),
                _pred.StrandedShare.ToString("F4", inv), _pred.UnservedShare.ToString("F4", inv),
                T.ToString("F1", inv), spawned.ToString(inv), delivered.ToString(inv),
                (delivered / (double)Math.Max(1, spawned)).ToString("F4", inv),
                alive.ToString("F2", inv), (_stationInt / T).ToString("F2", inv), timeInSystem.ToString("F2", inv),
                (_overInt / T).ToString("F3", inv), _overStations.ToString(inv), _maxOverRun.ToString("F1", inv),
                _gameOverAt.ToString("F1", inv), (_stalled ? "1" : "0"), _maxQueue.ToString(inv), (ratioN > 0 ? ratioSum / ratioN : 0).ToString("F3", inv), (stopDen > 0 ? stopNum / stopDen : 0).ToString("F2", inv), cyc.ToString(),
                _gaSeconds.ToString("F1", inv),
            });
            try
            {
                Directory.CreateDirectory(ExperimentLog.Folder);
                string path = Path.Combine(ExperimentLog.Folder, "validate.csv");
                if (!File.Exists(path))
                    File.WriteAllText(path, "quando;cenario;modelo;semente_ag;escala;estacoes;linhas;trens;vagoes;trens_sobra;vagoes_sobra;linhas_diferentes;"
                        + "F_estatico;F_frota;prev_tempo_s;prev_espera_s;prev_nao_cabe;prev_sem_caminho;"
                        + "medido_s;criados;entregues;entregues_frac;vivos_medio;fila_estacoes_media;tempo_no_sistema_s;"
                        + "acima_capacidade_media;estacoes_que_lotaram;maior_lotacao_continua_s;fim_de_jogo_s;relogio_parou;maior_fila;volta_jogo_sobre_modelo;parada_efetiva_s;linhas_detalhe;ag_s\n");
                using (var w = new StreamWriter(path, true)) w.Write(row + "\n");
            }
            catch (Exception e) { Log.Warn("VALIDATE csv: " + e.Message); }
            Finish(string.Format(inv, "{0} {1}: fim de jogo {9:F0} s, criados {2}, entregues {3} ({4:P1}), tempo no sistema {5:F1} s (previsto {6:F1}), maior lotacao continua {7:F1} s, volta jogo/modelo {8:F2}",
                _tag, _model, spawned, delivered, delivered / (double)Math.Max(1, spawned), timeInSystem, _pred.MeanTime, _maxOverRun, ratioN > 0 ? ratioSum / ratioN : 0, _gameOverAt));
        }

        private void Finish(string why)
        {
            _phase = Phase.Done;
            Log.Info("VALIDATE fim: " + why);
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
