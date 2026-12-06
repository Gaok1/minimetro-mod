namespace MiniMetroGA.Integration
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;

    /// <summary>
    /// Acesso ao estado do jogo sem patching: a instancia de <see cref="Game"/>
    /// sai por reflexao (Main.controller -> GameController.game) a cada frame,
    /// e as estacoes vem do array privado City.stations.
    /// </summary>
    public static class GameHook
    {
        public static Game Current { get; private set; }

        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        private static FieldInfo _mainController, _controllerGame, _cityStations;
        private static bool _warned;

        /// <summary>Chamado todo frame pelo ModBehaviour.</summary>
        public static void Refresh()
        {
            try
            {
                var main = Main.Instance;
                if (main == null) { Current = null; return; }
                if (_mainController == null) _mainController = typeof(Main).GetField("controller", Private);
                if (_controllerGame == null) _controllerGame = typeof(GameController).GetField("game", Private);
                if (_mainController == null || _controllerGame == null) { WarnOnce("Main.controller/GameController.game"); return; }
                var controller = _mainController.GetValue(main) as GameController;
                Current = controller != null ? _controllerGame.GetValue(controller) as Game : null;
            }
            catch (Exception e)
            {
                Log.Error("GameHook.Refresh: " + e.Message);
                Current = null;
            }
        }

        /// <summary>Estacoes abertas, na ordem do array do jogo.</summary>
        public static List<Station> GetAllStations(City city)
        {
            var result = new List<Station>(64);
            foreach (var s in RawStations(city))
                if (s.IsActive && !s.IsGhost && !s.IsDisabled) result.Add(s);
            return result;
        }

        /// <summary>Estacoes que o jogo ja sorteou mas que ainda vao abrir.</summary>
        public static List<Station> GetFutureStations(City city)
        {
            var result = new List<Station>(32);
            foreach (var s in RawStations(city))
                if (!s.IsActive && !s.IsGhost && !s.IsDisabled) result.Add(s);
            return result;
        }

        private static List<Station> RawStations(City city)
        {
            var result = new List<Station>(96);
            if (city == null) return result;
            if (_cityStations == null) _cityStations = typeof(City).GetField("stations", Private);
            if (_cityStations == null) { WarnOnce("City.stations"); return result; }
            var arr = _cityStations.GetValue(city) as Station[];
            if (arr == null) return result;
            for (int i = 0; i < arr.Length; i++) if (arr[i] != null) result.Add(arr[i]);
            return result;
        }

        /// <summary>Linhas vivas (nao mothballed, com indice valido).</summary>
        public static List<Line> GetLiveLines(City city)
        {
            var result = new List<Line>(8);
            if (city == null) return result;
            for (int i = 0; i < city.LineCount; i++)
            {
                Line l;
                try { l = city.GetLine(i); } catch (Exception) { continue; }
                if (l != null && !l.IsMothballed && l.Index >= 0) result.Add(l);
            }
            return result;
        }

        public static int TotalLocomotives(Game game)
        {
            var db = game.AssetDatabase;
            return db.GetTotalAssets(AssetType.Locomotive) + db.GetTotalAssets(AssetType.Shinkansen)
                 + db.GetTotalAssets(AssetType.Tram);
        }

        /// <summary>Inventario cru, para a UI (disponivel agora / total concedido).</summary>
        public struct Inventory
        {
            public int LinesAvail, LinesTotal, LocosAvail, LocosTotal, CrossingsAvail, CrossingsTotal;
            public int Stations, FutureStations, Lines;
        }

        public static Inventory ReadInventory(Game game)
        {
            var inv = new Inventory();
            if (game == null) return inv;
            try
            {
                var db = game.AssetDatabase;
                inv.LinesAvail = db.GetAvailableAssets(AssetType.Line);
                inv.LinesTotal = db.GetTotalAssets(AssetType.Line);
                inv.LocosAvail = db.GetAvailableAssets(AssetType.Locomotive) + db.GetAvailableAssets(AssetType.Shinkansen)
                               + db.GetAvailableAssets(AssetType.Tram);
                inv.LocosTotal = TotalLocomotives(game);
                inv.CrossingsAvail = db.GetAvailableAssets(AssetType.Crossing) + db.GetAvailableAssets(AssetType.Bridge);
                inv.CrossingsTotal = db.GetTotalAssets(AssetType.Crossing) + db.GetTotalAssets(AssetType.Bridge);
                inv.Stations = GetAllStations(game.City).Count;
                inv.FutureStations = GetFutureStations(game.City).Count;
                inv.Lines = GetLiveLines(game.City).Count;
            }
            catch (Exception) { }
            return inv;
        }

        private static void WarnOnce(string what)
        {
            if (_warned) return;
            _warned = true;
            Log.Error("Campo " + what + " nao encontrado - o jogo atualizou?");
        }
    }
}
