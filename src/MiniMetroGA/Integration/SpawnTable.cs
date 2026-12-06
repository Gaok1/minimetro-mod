namespace MiniMetroGA.Integration
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;

    /// <summary>
    /// Tabela de geracao de passageiros do proprio jogo (StationDatabase): cada
    /// forma de estacao tem uma agenda dizendo quantos passageiros por dia manda
    /// para cada outra forma, e em que dias da semana. Lida por reflexao.
    /// </summary>
    public static class SpawnTable
    {
        private static Dictionary<StationType, List<PeepSpawnType>> _table;
        private static bool _loaded;

        /// <summary>false se a reflexao falhou (o snapshot cai para peso igual por par).</summary>
        public static bool Available
        {
            get { Load(); return _table != null && _table.Count > 0; }
        }

        /// <summary>
        /// Passageiros por dia de <paramref name="origin"/> para <paramref name="dest"/>,
        /// na media da semana: uma entrada que so vale em 2 dos 7 dias conta 2/7.
        /// </summary>
        public static float WeeklyPerDay(StationType origin, StationType dest)
        {
            Load();
            List<PeepSpawnType> entries;
            if (_table == null || !_table.TryGetValue(origin, out entries)) return 0f;
            float sum = 0f;
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].Type == dest) sum += entries[i].NumSpawns * DaysPerWeek(entries[i].Day) / 7f;
            return sum;
        }

        /// <summary>DayType e uma mascara com um bit por dia da semana.</summary>
        private static int DaysPerWeek(DayType day)
        {
            int mask = (int)day & 0x7F, n = 0;
            for (; mask != 0; mask >>= 1) n += mask & 1;
            return n;
        }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var schedulesField = typeof(StationDatabase).GetField("schedules", flags);
                var typesField = typeof(StationSchedule).GetField("peepSpawnTypes", flags);
                var schedules = schedulesField != null && StationDatabase.Instance != null
                    ? schedulesField.GetValue(StationDatabase.Instance) as System.Collections.IDictionary : null;
                if (schedules == null || typesField == null) throw new Exception("campos da agenda nao encontrados");

                _table = new Dictionary<StationType, List<PeepSpawnType>>();
                foreach (System.Collections.DictionaryEntry kv in schedules)
                {
                    var list = typesField.GetValue(kv.Value) as List<PeepSpawnType>;
                    if (list != null) _table[(StationType)kv.Key] = list;
                }
                Log.Info("Tabela de spawn lida do jogo: " + _table.Count + " formas de origem.");
            }
            catch (Exception e)
            {
                _table = null;
                Log.Warn("Tabela de spawn indisponivel (" + e.Message + "); pares terao peso igual.");
            }
        }
    }
}
