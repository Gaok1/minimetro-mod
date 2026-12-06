namespace MiniMetroGA.Integration
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using MiniMetroGA.Optimizer.IO;
    using MiniMetroGA.Optimizer.Model;
    using UnityEngine;

    /// <summary>Um snapshot capturado: o problema puro e as referencias vivas para aplicar.</summary>
    public sealed class GameScenario
    {
        public Problem Problem;
        public Station[] Stations;      // Stations[i] = estacao i do problema
        public Vector2[] Positions;     // posicao na captura, para recusar aplicar se o mapa mudou
        public Game Game;
        public City City;
        public int Week, Day;
        public DateTime CapturedAt;
    }

    /// <summary>
    /// Traduz o estado do jogo para um <see cref="Problem"/>: estacoes abertas,
    /// forma, recursos, costa e a demanda prevista. Nao le filas, passageiros,
    /// lotacao nem linhas existentes: a solucao e aplicada sobre um reinicio.
    /// </summary>
    public static class SnapshotReader
    {
        private static FieldInfo _hullLines;

        public static GameScenario Capture(Game game)
        {
            var city = game.City;
            var stations = GameHook.GetAllStations(city).ToArray();
            int n = stations.Length;

            var shapes = new List<StationType>();
            var p = new Problem
            {
                Name = SafeName(city),
                Stations = new Point[n],
                Shape = new int[n],
            };
            var positions = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                positions[i] = stations[i].Position;
                p.Stations[i] = new Point(positions[i].x, positions[i].y);
                int slot = shapes.IndexOf(stations[i].Type);
                if (slot < 0) { shapes.Add(stations[i].Type); slot = shapes.Count - 1; }
                p.Shape[i] = slot;
            }
            p.ShapeNames = new string[shapes.Count];
            for (int s = 0; s < shapes.Count; s++) p.ShapeNames[s] = shapes[s].ToString();

            p.Demands = BuildDemands(city, stations, shapes, p.Shape);

            // Aplicar devolve ao estoque tudo o que a rede antiga usava, entao o
            // orcamento e o total ja concedido. Cada linha precisa de um trem.
            var db = game.AssetDatabase;
            p.Lines = db.GetTotalAssets(AssetType.Line);
            p.Locomotives = GameHook.TotalLocomotives(game);
            p.LineLimit = city.MaxLineCount;
            p.CrossingBudget = db.GetTotalAssets(AssetType.Crossing) + db.GetTotalAssets(AssetType.Bridge);
            p.Water = ReadWater(city);
            ReadFleet(game, p);

            return new GameScenario
            {
                // Otimiza a copia arredondada que vai para o arquivo: o Bench repete igual.
                Problem = ProblemFile.RoundTrip(p),
                Stations = stations,
                Positions = positions,
                Game = game,
                City = city,
                Week = game.Week,
                Day = city.Clock.Day,
                CapturedAt = DateTime.Now,
            };
        }

        /// <summary>
        /// Taxa prevista de cada par origem -> forma, em passageiros/dia, no
        /// instante do snapshot. Segue Station.PeepSpawnScale e
        /// StationSchedule.CreateSpawns: agenda da forma x escala da cidade x
        /// centralidade x tensao do relogio. O servico entra como 1, que e o valor
        /// apos o reinicio ao aplicar.
        /// </summary>
        private static Demand[] BuildDemands(City city, Station[] stations, List<StationType> shapes, int[] shapeOf)
        {
            bool table = SpawnTable.Available;
            int day = city.Clock.Day;
            float tension = city.Clock.Tension(Constants.PEEP_SPAWN_TENSION_SCALE);
            float cityScale = city.PeepSpawnScale;

            var demands = new List<Demand>();
            for (int i = 0; i < stations.Length; i++)
            {
                float scale = cityScale * Mathf.Max(0.01f, stations[i].Centrality);
                if (day < 7 && scale > 1f)
                {
                    float k = Mathf.Sin(day / 7f); // a primeira semana entra suavizada
                    scale = scale * k + (1f - k);
                }
                scale *= Constants.PEEP_SPAWN_SCALE * tension;

                for (int s = 0; s < shapes.Count; s++)
                {
                    if (s == shapeOf[i]) continue;
                    double w = table ? SpawnTable.WeeklyPerDay(stations[i].Type, shapes[s]) * scale : 1.0;
                    if (w > 0) demands.Add(new Demand(i, s, w));
                }
            }
            return demands.ToArray();
        }

        /// <summary>Vagoes do estoque e velocidade/lugares do trem (so o modelo com frota usa).</summary>
        private static void ReadFleet(Game game, Problem p)
        {
            try { p.Carriages = game.AssetDatabase.GetTotalAssets(AssetType.Carriage); }
            catch (Exception e) { Log.Warn("Vagoes: " + e.Message); }
            try
            {
                var td = game.City.Definition.TrainDefinition;
                var loco = td != null ? td.GetLocomotiveDefinition(NetworkApplier.PreferredLocomotive(game), false) : null;
                if (loco != null && loco.Speed > 1f) p.TrainSpeed = loco.Speed;
                if (loco != null && loco.Capacity > 0) p.RailcarSeats = loco.Capacity;
                else if (td != null && td.Capacity > 0) p.RailcarSeats = td.Capacity;
            }
            catch (Exception e) { Log.Warn("Trem: " + e.Message); }
        }

        /// <summary>A costa que o jogo usa para decidir tunel/ponte (CityDefinition.ObstacleHull).</summary>
        private static Segment[] ReadWater(City city)
        {
            try
            {
                var hull = city.Definition.ObstacleHull;
                if (hull == null) return new Segment[0];
                if (_hullLines == null)
                    _hullLines = typeof(ObstacleHull).GetField("lines", BindingFlags.NonPublic | BindingFlags.Instance);
                var lines = _hullLines != null ? _hullLines.GetValue(hull) as LineSegment[] : null;
                if (lines == null) { Log.Warn("ObstacleHull.lines indisponivel: travessias nao serao previstas."); return new Segment[0]; }
                var water = new Segment[lines.Length];
                for (int i = 0; i < lines.Length; i++)
                    water[i] = new Segment(new Point(lines[i].Start.x, lines[i].Start.y), new Point(lines[i].End.x, lines[i].End.y));
                return water;
            }
            catch (Exception e)
            {
                Log.Warn("Costa: " + e.Message);
                return new Segment[0];
            }
        }

        private static string SafeName(City city)
        {
            try { return city.Definition != null ? city.Definition.Id.ToString() : "cidade"; }
            catch (Exception) { return "cidade"; }
        }
    }
}
