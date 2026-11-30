using System;
using System.Collections.Generic;
using System.Reflection;

namespace MiniMetroGA.Core
{
    /// <summary>Suspende a agenda de novas estacoes sem parar passageiros ou o relogio.</summary>
    public static class StationGrowth
    {
        private sealed class Scheduled
        {
            public Station Station;
            public float Time, MutationTime, FrozenAt;
            public int Hour;
        }

        private static readonly List<Scheduled> _saved = new List<Scheduled>();
        private static City _city;
        private static FieldInfo _time, _hour, _mutationTime;

        public static bool IsFrozen(City city) => city != null && city == _city;

        // O avaliador ainda precisa da agenda original para estimar a demanda,
        // pois o bloqueio de estacoes nao muda o crescimento de passageiros.
        public static float LastScheduledTime { get; private set; }

        public static void SetFrozen(Game game, bool frozen)
        {
            if (game == null || game.City == null) return;
            Tick(game);
            if (frozen == IsFrozen(game.City)) return;
            if (!frozen) { Restore(); return; }

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            _time = typeof(Station).GetField("activeTime", flags);
            _hour = typeof(Station).GetField("activeHour", flags);
            _mutationTime = typeof(Station).GetField("scheduledTypeChangeTime", flags);
            if (_time == null || _hour == null || _mutationTime == null)
                throw new Exception("Nao foi possivel bloquear novas estacoes nesta versao do jogo.");

            _city = game.City;
            LastScheduledTime = 0f;
            SuspendFuture();
            Log.Info("Novas estacoes bloqueadas: " + GameHook.GetAllStations(_city).Count + " estacoes ativas.");
        }

        public static void Tick(Game game)
        {
            if (_city == null) return;
            if (game == null || game.City != _city)
            {
                // O controle vale somente para a partida em que foi ligado.
                _saved.Clear();
                _city = null;
                return;
            }
            SuspendFuture();
        }

        private static void SuspendFuture()
        {
            foreach (var st in GameHook.GetFutureStations(_city))
            {
                bool known = false;
                foreach (var item in _saved) if (item.Station == st) { known = true; break; }
                if (known) continue;
                var saved = new Scheduled {
                    Station = st, Time = st.ActiveTime, Hour = st.ActiveHour,
                    MutationTime = st.ScheduledTypeChangeTime, FrozenAt = _city.Clock.Time
                };
                _saved.Add(saved);
                LastScheduledTime = Math.Max(LastScheduledTime, saved.Time);
                _time.SetValue(st, float.MaxValue);
            }
        }

        public static void Restore()
        {
            if (_city == null) return;
            foreach (var saved in _saved)
            {
                float delay = Math.Max(0f, _city.Clock.Time - saved.FrozenAt);
                _time.SetValue(saved.Station, Math.Max(saved.Time, saved.FrozenAt) + delay);
                // O jogo mede horas em 5/6 de segundo de simulacao.
                _hour.SetValue(saved.Station, saved.Hour + (int)Math.Ceiling(delay * 6f / 5f));
                if (saved.MutationTime >= 0f)
                    _mutationTime.SetValue(saved.Station, saved.MutationTime + delay);
            }
            _saved.Clear();
            _city = null;
            Log.Info("Novas estacoes liberadas; agenda retomada sem acumular atrasos.");
        }
    }
}
