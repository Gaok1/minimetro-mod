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
        private static City _city;
        private static FieldInfo _time, _hour, _mutationTime;

        public static bool IsFrozen(City city) { return city != null && city == _city; }

        public static void Freeze(Game game)
        {
            if (game == null || game.City == null || IsFrozen(game.City)) return;
            Release();
            _time = typeof(Station).GetField("activeTime", Private);
            _hour = typeof(Station).GetField("activeHour", Private);
            _mutationTime = typeof(Station).GetField("scheduledTypeChangeTime", Private);
            if (_time == null || _hour == null || _mutationTime == null)
                throw new Exception("Nao foi possivel bloquear novas estacoes nesta versao do jogo.");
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
            if (game == null || game.City != _city) { _saved.Clear(); _city = null; return; }
            SuspendFuture();

            // diagnostico: com o bloqueio ligado o numero de estacoes abertas nao pode subir
            int open = GameHook.GetAllStations(_city).Count;
            if (open > _openCount)
                Log.Warn("Estacao abriu com o bloqueio ligado: " + _openCount + " -> " + open + " (dia " + _city.Clock.Day + ").");
            _openCount = open;
        }

        private static int _openCount;

        private static void SuspendFuture()
        {
            foreach (var st in GameHook.GetFutureStations(_city))
            {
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
            _city = null;
            Log.Info("Novas estacoes liberadas; agenda retomada sem acumular atraso.");
        }
    }
}
