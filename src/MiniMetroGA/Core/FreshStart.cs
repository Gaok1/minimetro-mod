using System;
using System.Collections.Generic;
using System.Reflection;
using MiniMetroGA.Ga;

namespace MiniMetroGA.Core
{
    /// <summary>Reinicia o estado operacional, preservando mapa, relogio e recursos.</summary>
    internal static class FreshStart
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly string[] Names = {
            "service", "stifledSpawns", "hasHadBreachTriggered", "wasOverCapacity",
            "peepSpawns", "currentDay", "nextWarningTime"
        };
        private static readonly FieldInfo[] Fields = new FieldInfo[Names.Length];
        private static FieldInfo _waiting, _scheduledPeep;
        private static PropertyInfo _spawnScale;

        public static void Validate()
        {
            for (int i = 0; i < Names.Length; i++)
            {
                Fields[i] = typeof(Station).GetField(Names[i], Private);
                if (Fields[i] == null) throw new Exception("Reset indisponivel: Station." + Names[i]);
            }
            _waiting = typeof(Line).GetField("isWaitingForLocomotive", Private);
            _scheduledPeep = typeof(PeepSpawn).GetField("peep", Private);
            _spawnScale = typeof(Station).GetProperty("PeepSpawnScale", Private);
            if (_waiting == null || _scheduledPeep == null || _spawnScale == null)
                throw new Exception("Reset indisponivel nesta versao do jogo.");
        }

        public static bool Matches(City city, Snapshot snap, Genome genome)
        {
            if (city.Game == null || city.Game.IsOver) return false;
            var stations = GameHook.GetAllStations(city);
            if (stations.Count != snap.N || genome.RouteCount == 0) return false;
            for (int i = 0; i < snap.N; i++)
            {
                var st = snap.StationRefs[i];
                if (st == null || !stations.Contains(st) || st.Type != snap.ShapeType[snap.ShapeOf[i]]
                    || st.Position != snap.Pos[i]) return false;
            }
            for (int r = 0; r < genome.RouteCount; r++)
            {
                if (genome.Routes[r].Count < 2 || genome.Locos[r] < 1) return false;
                foreach (int i in genome.Routes[r]) if (i < 0 || i >= snap.N) return false;
            }
            return true;
        }

        public static void RemoveNetwork(City city)
        {
            // RemoveTrain pode entregar a locomotiva a uma linha antiga que espera
            // estoque. Desligar esse encaminhamento antes de liberar toda a rede.
            for (int i = 0; i < city.LineCount; i++)
                _waiting.SetValue(city.GetLine(i), false);
            while (city.LineCount > 0)
            {
                int before = city.LineCount;
                city.GetLine(before - 1).Remove();
                if (city.LineCount >= before) throw new Exception("Nao foi possivel liberar a rede antiga.");
            }
        }

        public static void ResetStations(City city)
        {
            foreach (var st in GameHook.GetAllStations(city))
            {
                while (st.PeepCount > 0)
                {
                    var peep = st.GetPeep(st.PeepCount - 1);
                    st.RemovePeep(peep);
                    peep.Release();
                }
                st.StopExpiryTimer();
                Fields[0].SetValue(st, 1f);
                Fields[1].SetValue(st, 0);
                Fields[2].SetValue(st, false);
                Fields[3].SetValue(st, false);
                Fields[6].SetValue(st, -1f);

                // Breaches acrescentam spawns e suprimem outros. Recriar somente
                // o restante do dia elimina essa heranca sem gerar passageiros
                // retroativos ou esperar ate o dia seguinte para voltar a gerar.
                var spawns = (List<PeepSpawn>)Fields[4].GetValue(st);
                foreach (var spawn in spawns)
                {
                    var peep = _scheduledPeep.GetValue(spawn) as Peep;
                    if (peep != null) peep.Release();
                }
                spawns.Clear();
                float scale = (float)_spawnScale.GetValue(st, null);
                var fresh = StationDatabase.Instance.GetStationSchedule(st.Type).CreateSpawns(city, scale);
                foreach (var spawn in fresh)
                    if (spawn.Time > city.Clock.Time) spawns.Add(spawn);
                Fields[5].SetValue(st, city.Clock.Day);
            }
            city.DirtyConnectivity();
            Verify(city);
        }

        public static void Verify(City city)
        {
            foreach (var st in GameHook.GetAllStations(city))
                if (st.PeepCount != 0 || st.ExpiryTimerCompletion != 0f)
                    throw new Exception("Reset incompleto: estacao ainda tem fila ou lotacao.");
            for (int i = 0; i < city.LineCount; i++)
                if (city.GetLine(i).PeepCount != 0)
                    throw new Exception("Reset incompleto: trem ainda tem passageiros.");
        }
    }
}
