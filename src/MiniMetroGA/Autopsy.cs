using System;
using System.Collections.Generic;
using System.Text;
using MiniMetroGA.Core;
using MiniMetroGA.Ga;
using static MiniMetroGA.Jsonl;

namespace MiniMetroGA
{
    /// <summary>
    /// Autopsia do game over, para o self-test. O risco de estacao estourar e o
    /// ponto mais fraco do modelo (vault/Validacao do modelo: correlacao 0,17
    /// com o medido) e e justamente o que da o game over, entao o modelo e
    /// conferido ali:
    ///
    ///   - depois de cada rodada o nucleo preve a rede que ficou no jogo
    ///     (mm_explain, com a configuracao do AG) e as estacoes sao ordenadas
    ///     pelo risco previsto: fracao do tempo acima da capacidade, depois o
    ///     excesso;
    ///   - a cada rodada guarda, por estacao, a fila, o cronometro de lotacao do
    ///     jogo (Station.ExpiryTimerCompletion, 1 = game over) e os trens das
    ///     linhas que passam nela;
    ///   - alarme: o cronometro de uma estacao passa da metade. Conta em que
    ///     posicao do risco previsto ela estava. Da muito mais pontos que o
    ///     game over, que e um por partida;
    ///   - no game over (Game.OvercrowdedStation): a historia da estacao que
    ///     estourou e o que o modelo previa para ela.
    /// </summary>
    public sealed class Autopsy
    {
        private const int History = 8;
        private const float AlarmAt = 0.5f;

        private struct Sample
        {
            public float T, Timer;
            public int Queue, Trains, Lines, Rank;
        }

        private struct Pred
        {
            public int Rank;
            public double POver, Excess, Queue, Growth, Stuck;
        }

        private readonly Dictionary<Station, List<Sample>> _hist = new Dictionary<Station, List<Sample>>();
        private readonly Dictionary<Station, Pred> _pred = new Dictionary<Station, Pred>();
        private Station[] _refs = new Station[0];
        private int _predN;
        private float _predAt = -1f;
        private readonly HashSet<Station> _inAlarm = new HashSet<Station>();
        private readonly List<int> _alarmRanks = new List<int>();
        private readonly List<int> _alarmN = new List<int>();

        /// <summary>
        /// Previsao do modelo para a rede que ficou no jogo depois da rodada
        /// (a aplicada, ou a atual se a rodada nao mexeu). Chamar antes do
        /// proximo Start do nucleo, que troca o problema.
        /// </summary>
        public void Predict(Game game, EngineHost host, Snapshot snap, Genome applied, GaConfig cfg)
        {
            if (host == null || snap == null || snap.StationRefs == null) return;
            var g = applied ?? CurrentGenome(snap);
            double[] p;
            try { p = host.Explain(g, cfg); } catch (Exception) { p = null; }
            if (p == null || p.Length < 8) return;
            int nl = (int)p[1], ns = (int)p[2];
            ns = Math.Min(ns, snap.StationRefs.Length);
            int base0 = 8 + nl * 18;
            if (p.Length < base0 + ns * 18) return;

            var order = new int[ns];
            for (int i = 0; i < ns; i++) order[i] = i;
            // mais arriscada primeiro
            Array.Sort(order, (a, b) =>
            {
                int c = p[base0 + b * 18 + 2].CompareTo(p[base0 + a * 18 + 2]);
                return c != 0 ? c : p[base0 + b * 18 + 3].CompareTo(p[base0 + a * 18 + 3]);
            });
            _pred.Clear();
            for (int k = 0; k < ns; k++)
            {
                int i = order[k], o = base0 + i * 18;
                var st = snap.StationRefs[i];
                if (st == null) continue;
                _pred[st] = new Pred
                {
                    Rank = k + 1,
                    POver = p[o + 2],
                    Excess = p[o + 3],
                    Queue = p[o + 12],
                    Growth = p[o + 14],
                    Stuck = p[o + 6],
                };
            }
            _refs = snap.StationRefs;
            _predN = ns;
            _predAt = GameTime(game);
        }

        /// <summary>Fila, cronometro e atendimento de cada estacao agora (uma vez por rodada).</summary>
        public void Record(Game game)
        {
            if (game == null || game.City == null) return;
            float t = GameTime(game);
            var trains = TrainsServing(game.City);
            foreach (var st in GameHook.GetAllStations(game.City))
            {
                List<Sample> h;
                if (!_hist.TryGetValue(st, out h)) _hist[st] = h = new List<Sample>(History + 1);
                int tr, lines;
                trains.TryGetValue(st, out tr);
                try { lines = st.LineCount; } catch (Exception) { lines = -1; }
                Pred pr;
                h.Add(new Sample
                {
                    T = t,
                    Queue = SafeQueue(st),
                    Timer = SafeTimer(st),
                    Trains = tr,
                    Lines = lines,
                    Rank = _pred.TryGetValue(st, out pr) ? pr.Rank : 0,
                });
                if (h.Count > History) h.RemoveAt(0);
            }
        }

        /// <summary>Confere os cronometros (barato; chamar algumas vezes por segundo).</summary>
        public void CheckAlarms(Game game)
        {
            if (game == null || game.City == null) return;
            foreach (var st in GameHook.GetAllStations(game.City))
            {
                float timer = SafeTimer(st);
                if (timer <= 0f) { _inAlarm.Remove(st); continue; }
                if (timer < AlarmAt || _inAlarm.Contains(st)) continue;
                _inAlarm.Add(st);
                Pred pr;
                int rank = _pred.TryGetValue(st, out pr) ? pr.Rank : 0;
                _alarmRanks.Add(rank);
                _alarmN.Add(_predN);
                Log.Info(string.Format("SELFTEST alarme: estacao #{0} ({1}) com {2}/{3} e o cronometro em {4:P0}; risco previsto {5}",
                    IndexOf(st), SafeType(st), SafeQueue(st), SafeCap(st), timer,
                    rank > 0 ? rank + "a de " + _predN : "sem previsao (estacao nova)"));
            }
        }

        /// <summary>JSON dos alarmes: posicao de cada um no risco previsto (0 = estacao sem previsao).</summary>
        public string AlarmsJson()
        {
            var sb = new StringBuilder(128);
            sb.Append("{\"count\":").Append(_alarmRanks.Count).Append(",\"ranks\":[");
            for (int i = 0; i < _alarmRanks.Count; i++) { if (i > 0) sb.Append(','); sb.Append(_alarmRanks[i]); }
            sb.Append("],\"n\":[");
            for (int i = 0; i < _alarmN.Count; i++) { if (i > 0) sb.Append(','); sb.Append(_alarmN[i]); }
            return sb.Append("]}").ToString();
        }

        /// <summary>
        /// A estacao que deu o game over, com a historia dela e a previsao. Loga
        /// e devolve o JSON (null se o jogo nao disser qual foi).
        /// </summary>
        public string Report(Game game)
        {
            Station st;
            try { st = game != null ? game.OvercrowdedStation : null; } catch (Exception) { st = null; }
            if (st == null) return null;
            Record(game);
            float now = GameTime(game);
            int idx = IndexOf(st);
            Pred pr;
            bool hasPred = _pred.TryGetValue(st, out pr);
            List<Sample> h;
            _hist.TryGetValue(st, out h);
            var last = h != null && h.Count > 0 ? h[h.Count - 1] : new Sample();
            bool inter;
            try { inter = st.IsInterchange; } catch (Exception) { inter = false; }
            float age;
            try { age = now - st.ActiveTime; } catch (Exception) { age = -1f; }

            var sb = new StringBuilder(512);
            sb.Append("{\"station\":").Append(idx)
              .Append(",\"shape\":").Append(Str(SafeType(st)))
              .Append(",\"queue\":").Append(SafeQueue(st))
              .Append(",\"cap\":").Append(SafeCap(st))
              .Append(",\"interchange\":").Append(inter ? "true" : "false")
              .Append(",\"age_s\":").Append(Num(age))
              .Append(",\"lines\":").Append(last.Lines)
              .Append(",\"trains\":").Append(last.Trains)
              .Append(",\"pred_rank\":").Append(hasPred ? pr.Rank : 0)
              .Append(",\"pred_n\":").Append(_predN)
              .Append(",\"pred_age_s\":").Append(Num(_predAt >= 0 ? now - _predAt : double.NaN));
            if (hasPred)
            {
                sb.Append(",\"pred_p_over\":").Append(Num(pr.POver))
                  .Append(",\"pred_excess\":").Append(Num(pr.Excess))
                  .Append(",\"pred_queue\":").Append(Num(pr.Queue))
                  .Append(",\"pred_growth\":").Append(Num(pr.Growth))
                  .Append(",\"pred_stuck\":").Append(Num(pr.Stuck));
            }
            sb.Append(",\"hist\":[");
            var hs = new StringBuilder(64);
            if (h != null)
            {
                for (int i = 0; i < h.Count; i++)
                {
                    var s = h[i];
                    if (i > 0) { sb.Append(','); hs.Append("  "); }
                    sb.Append("{\"t\":").Append(Num(s.T - now))
                      .Append(",\"q\":").Append(s.Queue)
                      .Append(",\"timer\":").Append(Num(s.Timer))
                      .Append(",\"trains\":").Append(s.Trains)
                      .Append(",\"rank\":").Append(s.Rank).Append('}');
                    hs.Append(s.Queue).Append('/').Append(s.Trains).Append('t');
                    if (s.Timer > 0f) hs.Append('@').Append((int)Math.Round(s.Timer * 100)).Append('%');
                }
            }
            sb.Append("]}");

            Log.Info(string.Format("SELFTEST game over na estacao #{0} ({1}, {2}/{3}{4}, aberta ha {5:N0} s), {6} linha(s) com {7} trem(ns); o modelo a punha em {8} em risco{9}. Fila/trens nas ultimas rodadas: {10}",
                idx, SafeType(st), SafeQueue(st), SafeCap(st), inter ? ", interchange" : "", age,
                last.Lines, last.Trains,
                hasPred ? pr.Rank + "o de " + _predN : "(sem previsao: nao estava no ultimo snapshot)",
                hasPred ? string.Format(" (acima da capacidade {0:P0} do tempo, fila prevista {1:N1}, cresce {2:N2}/s)", pr.POver, pr.Queue, pr.Growth) : "",
                hs.ToString()));
            return sb.ToString();
        }

        // ------------------------------------------------------------------

        /// <summary>A rede atual do snapshot como genoma (rodada que nao mexeu na rede).</summary>
        private static Genome CurrentGenome(Snapshot s)
        {
            var g = new Genome();
            for (int r = 0; r < s.CurrentRoutes.Count; r++)
            {
                g.Routes.Add(new List<int>(s.CurrentRoutes[r]));
                g.Loops.Add(s.CurrentLoop[r]);
                g.Locos.Add(s.CurrentLocos[r]);
                g.Cars.Add(s.CurrentCars[r]);
                g.Rev.Add(s.CurrentRev[r]);
            }
            return g;
        }

        /// <summary>Trens das linhas que passam em cada estacao.</summary>
        private static Dictionary<Station, int> TrainsServing(City city)
        {
            var d = new Dictionary<Station, int>();
            foreach (var line in GameHook.GetLiveLines(city))
            {
                int tc;
                try { tc = line.TrainCount; } catch (Exception) { continue; }
                var seen = new HashSet<Station>();
                try
                {
                    for (int i = 0; i < line.Count; i++)
                    {
                        var lk = line[i];
                        if (lk == null || lk.Start == null || lk.End == null) continue;
                        if (lk.Start.Station != null) seen.Add(lk.Start.Station);
                        if (lk.End.Station != null) seen.Add(lk.End.Station);
                    }
                }
                catch (Exception) { continue; }
                foreach (var st in seen)
                {
                    int v;
                    d.TryGetValue(st, out v);
                    d[st] = v + tc;
                }
            }
            return d;
        }

        private int IndexOf(Station st)
        {
            for (int i = 0; i < _refs.Length; i++) if (_refs[i] == st) return i;
            return -1;
        }

        private static float GameTime(Game g)
        {
            try { return g.City.Clock.Time; } catch (Exception) { return 0f; }
        }

        private static int SafeQueue(Station s) { try { return s.PeepCount; } catch (Exception) { return -1; } }
        private static int SafeCap(Station s) { try { return s.PeepCapacity; } catch (Exception) { return -1; } }
        private static float SafeTimer(Station s) { try { return s.ExpiryTimerCompletion; } catch (Exception) { return 0f; } }
        private static string SafeType(Station s) { try { return s.Type.ToString(); } catch (Exception) { return "?"; } }
    }
}
