namespace MiniMetroGA.Integration
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;

    /// <summary>
    /// Mantem o mapa igual ao snapshot: adia indefinidamente a abertura das
    /// estacoes que o jogo ja agendou, sem parar relogio nem passageiros.
    /// Liberar retoma a agenda com o tempo que faltava (nao abre todas de uma vez).
    /// </summary>
    public static class StationFreeze
    {
        private sealed class Saved
        {
            public Station Station;
            public float Time, MutationTime, FrozenAt;
            public int Hour;
        }

        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly List<Saved> _saved = new List<Saved>();
        // forcadas com o bloqueio ligado: o bloqueio nao pode adia-las de novo
        private static readonly List<Station> _forced = new List<Station>();
        private static City _city;
        private static FieldInfo _time, _hour, _mutationTime;

        public static bool IsFrozen(City city) { return city != null && city == _city; }

        private static void LoadFields()
        {
            if (_time != null && _hour != null && _mutationTime != null) return;
            _time = typeof(Station).GetField("activeTime", Private);
            _hour = typeof(Station).GetField("activeHour", Private);
            _mutationTime = typeof(Station).GetField("scheduledTypeChangeTime", Private);
            if (_time == null || _hour == null || _mutationTime == null)
                throw new Exception("Nao foi possivel mexer na agenda de estacoes nesta versao do jogo.");
        }

        public static void Freeze(Game game)
        {
            if (game == null || game.City == null || IsFrozen(game.City)) return;
            Release();
            LoadFields();
            _city = game.City;
            SuspendFuture();
            _openCount = GameHook.GetAllStations(_city).Count;
            Log.Info("Novas estacoes bloqueadas: " + GameHook.GetAllStations(_city).Count + " abertas, "
                     + _saved.Count + " adiadas.");
        }

        /// <summary>Chamado todo frame: o bloqueio vale so para a partida em que foi ligado.</summary>
        public static void Tick(Game game)
        {
            if (_city == null) return;
            if (game == null || game.City != _city) { _saved.Clear(); _forced.Clear(); _city = null; return; }
            SuspendFuture();

            // diagnostico: com o bloqueio ligado so as estacoes forcadas podem abrir
            int open = 0;
            foreach (var st in GameHook.GetAllStations(_city)) if (!_forced.Contains(st)) open++;
            if (open > _openCount)
                Log.Warn("Estacao abriu com o bloqueio ligado: " + _openCount + " -> " + open + " (dia " + _city.Clock.Day + ").");
            _openCount = open;
        }

        private static int _openCount;

        private static void SuspendFuture()
        {
            foreach (var st in GameHook.GetFutureStations(_city))
            {
                if (_forced.Contains(st)) continue;
                bool known = false;
                for (int i = 0; i < _saved.Count && !known; i++) known = _saved[i].Station == st;
                if (known) continue;
                _saved.Add(new Saved
                {
                    Station = st, Time = st.ActiveTime, Hour = st.ActiveHour,
                    MutationTime = st.ScheduledTypeChangeTime, FrozenAt = _city.Clock.Time
                });
                _time.SetValue(st, float.MaxValue);
            }
        }

        public static void Release()
        {
            if (_city == null) return;
            foreach (var s in _saved)
            {
                float delay = Math.Max(0f, _city.Clock.Time - s.FrozenAt);
                _time.SetValue(s.Station, Math.Max(s.Time, s.FrozenAt) + delay);
                // o jogo mede horas em 5/6 de segundo de simulacao
                _hour.SetValue(s.Station, s.Hour + (int)Math.Ceiling(delay * 6f / 5f));
                if (s.MutationTime >= 0f) _mutationTime.SetValue(s.Station, s.MutationTime + delay);
            }
            _saved.Clear();
            _forced.Clear();
            _city = null;
            Log.Info("Novas estacoes liberadas; agenda retomada sem acumular atraso.");
        }

        /// <summary>
        /// Abre agora as proximas <paramref name="count"/> estacoes da agenda do
        /// jogo (as mesmas posicoes e formas que surgiriam depois), com ou sem o
        /// bloqueio ligado. Devolve quantas foram antecipadas; 0 se a cidade lotou.
        /// </summary>
        public static int ForceNext(Game game, int count)
        {
            if (game == null || game.City == null) return 0;
            LoadFields();
            var city = game.City;
            float now = city.Clock.Time;
            bool frozen = IsFrozen(city);
            int done = 0;
            for (; done < count; done++)
            {
                Station st; float time; int hour; float mutation;
                if (frozen)
                {
                    int best = -1;
                    for (int i = 0; i < _saved.Count; i++)
                        if (!_saved[i].Station.IsActive && (best < 0 || _saved[i].Time < _saved[best].Time)) best = i;
                    if (best < 0) break;
                    var s = _saved[best];
                    _saved.RemoveAt(best);
                    _forced.Add(s.Station);
                    st = s.Station; time = s.Time; hour = s.Hour; mutation = s.MutationTime;
                }
                else
                {
                    st = null;
                    foreach (var f in GameHook.GetFutureStations(city))
                        if (f.ActiveTime > now && (st == null || f.ActiveTime < st.ActiveTime)) st = f;
                    if (st == null) break;
                    time = st.ActiveTime; hour = st.ActiveHour; mutation = st.ScheduledTypeChangeTime;
                }

                // a hora acompanha o tempo (5/6 s por hora): recua o mesmo tanto
                float advance = Math.Max(0f, time - now);
                _time.SetValue(st, now);
                _hour.SetValue(st, hour - (int)Math.Floor(advance * 6f / 5f));
                if (mutation >= 0f) _mutationTime.SetValue(st, Math.Max(now, mutation - advance));
            }
            if (done > 0)
                Log.Info("Estacoes antecipadas: " + done + (frozen ? " (bloqueio continua ligado)" : "") + ", dia " + city.Clock.Day + ".");
            return done;
        }
    }
}
