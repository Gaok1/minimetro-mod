namespace MiniMetroGA.Integration
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;

    /// <summary>
    /// Reinicio que acompanha cada aplicacao: libera a rede antiga e zera a
    /// demanda acumulada de todas as estacoes (filas, lotacao, efeitos de
    /// superlotacao). A partir dai as estacoes voltam a gerar passageiros pela
    /// agenda normal do jogo, ou seja, na taxa que o snapshot previu.
    /// Mapa, relogio, semana, placar e recursos sao preservados.
    /// </summary>
    internal static class DemandReset
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly string[] Names = {
            "service", "stifledSpawns", "hasHadBreachTriggered", "wasOverCapacity",
            "peepSpawns", "currentDay", "nextWarningTime"
        };
        private static readonly FieldInfo[] Fields = new FieldInfo[Names.Length];
        private static FieldInfo _waiting, _scheduledPeep;
        private static PropertyInfo _spawnScale;

        /// <summary>Confere as APIs antes de mexer em qualquer coisa.</summary>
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

        /// <summary>Remove todas as linhas, devolvendo trens e travessias ao estoque.</summary>
        public static void RemoveNetwork(City city)
        {
            // RemoveTrain pode entregar a locomotiva a uma linha antiga que espera
            // estoque: desliga esse encaminhamento antes.
            for (int i = 0; i < city.LineCount; i++) _waiting.SetValue(city.GetLine(i), false);
            while (city.LineCount > 0)
            {
                int before = city.LineCount;
                city.GetLine(before - 1).Remove();
                if (city.LineCount >= before) throw new Exception("Nao foi possivel liberar a rede antiga.");
            }
        }

        /// <summary>Zera passageiros e o estado de lotacao e refaz a agenda de spawn do resto do dia.</summary>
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
                Fields[0].SetValue(st, 1f);     // service
                Fields[1].SetValue(st, 0);      // stifledSpawns
                Fields[2].SetValue(st, false);  // hasHadBreachTriggered
                Fields[3].SetValue(st, false);  // wasOverCapacity
                Fields[6].SetValue(st, -1f);    // nextWarningTime

                // Superlotacao acrescenta e suprime spawns agendados. Refazer so o
                // resto do dia, na escala atual, elimina essa heranca sem gerar
                // passageiros retroativos nem esperar o dia seguinte.
                var spawns = (List<PeepSpawn>)Fields[4].GetValue(st);
                foreach (var spawn in spawns)
                {
                    var peep = _scheduledPeep.GetValue(spawn) as Peep;
                    if (peep != null) peep.Release();
                }
                spawns.Clear();
                float scale = (float)_spawnScale.GetValue(st, null);
                foreach (var spawn in StationDatabase.Instance.GetStationSchedule(st.Type).CreateSpawns(city, scale))
                    if (spawn.Time > city.Clock.Time) spawns.Add(spawn);
                Fields[5].SetValue(st, city.Clock.Day);
            }
            city.DirtyConnectivity();
        }

        /// <summary>Falha se sobrou fila, lotacao ou passageiro a bordo.</summary>
        public static void Verify(City city)
        {
            foreach (var st in GameHook.GetAllStations(city))
                if (st.PeepCount != 0 || st.ExpiryTimerCompletion != 0f)
                    throw new Exception("Reset incompleto: estacao ainda tem fila ou lotacao.");
            for (int i = 0; i < city.LineCount; i++)
                if (city.GetLine(i).PeepCount != 0)
                    throw new Exception("Reset incompleto: trem ainda tem passageiros.");
        }

        public static int CountPassengers(City city)
        {
            int total = 0;
            try
            {
                foreach (var s in GameHook.GetAllStations(city)) total += s.PeepCount;
                for (int i = 0; i < city.LineCount; i++) total += city.GetLine(i).PeepCount;
            }
            catch (Exception) { }
            return total;
        }
    }
}
