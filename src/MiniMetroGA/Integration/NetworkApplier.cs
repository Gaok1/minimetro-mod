namespace MiniMetroGA.Integration
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Text;
    using MiniMetroGA.Optimizer.Model;
    using UnityEngine;

    /// <summary>
    /// Leva uma <see cref="Network"/> para o jogo: confere que o mapa ainda e o
    /// do snapshot, reinicia a demanda (<see cref="DemandReset"/>), desenha cada
    /// linha pelo mesmo caminho do dedo do jogador (LineBuilder, com todas as
    /// validacoes do jogo) e confere se o que ficou no mapa e o que foi pedido.
    /// </summary>
    public static class NetworkApplier
    {
        public struct Result
        {
            public bool Ok;
            public string Message;
            public int LinesBuilt, LinesRemoved, LinesMismatched, LinesWithoutTrain;
            public int ExtraTrains, ExtraCarriages, SpareTrains, SpareCarriages;
            public int PassengersRemoved, CrossingsGame, CrossingsModel;
            /// <summary>Trens e vagoes que ficaram em cada linha do genoma (0 nas vazias ou recusadas).</summary>
            public int[] TrainsByLine, CarriagesByLine;
            public Line[] LineByGenome;
        }

        public static Result Apply(GameScenario sc, Network net, int crossingsModel)
        {
            return Apply(sc, net, crossingsModel, null, null);
        }

        /// <summary>
        /// Com <paramref name="trains"/>/<paramref name="carriages"/> (por linha do genoma),
        /// poe exatamente essa frota em vez de distribuir os extras pela regra fixa.
        /// </summary>
        public static Result Apply(GameScenario sc, Network net, int crossingsModel, int[] trains, int[] carriages)
        {
            var res = new Result { CrossingsModel = crossingsModel };
            var game = sc.Game;
            string why = MapChanged(sc, net);
            if (why != null) { res.Message = why + " Otimize de novo."; return res; }

            game.IsPaused = true;
            bool tipSuppressed = SetAmbiguousTipRequired(false);
            try
            {
                CancelPendingEdit(game);
                DemandReset.Validate();
                res.PassengersRemoved = DemandReset.CountPassengers(sc.City);
                res.LinesRemoved = sc.City.LineCount;
                DemandReset.RemoveNetwork(sc.City);
                DemandReset.ResetStations(sc.City);

                var idx = new Dictionary<Station, int>(sc.Stations.Length);
                for (int i = 0; i < sc.Stations.Length; i++) idx[sc.Stations[i]] = i;
                var builtLines = new List<Line>();
                var builtRoutes = new List<List<int>>();
                var builtIndex = new List<int>();

                for (int l = 0; l < net.Lines.Length; l++)
                {
                    var route = net.Lines[l];
                    if (route.Count < 2) continue;
                    Line line = null;
                    try { line = BuildLine(game, sc, route); }
                    catch (Exception e) { Log.Warn("Linha " + (l + 1) + " estourou no LineBuilder: " + e); CancelPendingEdit(game); }
                    if (line == null) { res.LinesMismatched++; continue; }
                    res.LinesBuilt++;

                    var got = ExtractRoute(line, idx);
                    if (!SameRoute(got, route))
                    {
                        res.LinesMismatched++;
                        Log.Warn("Linha " + (l + 1) + " ficou diferente: queria " + Join(route) + ", ficou " + (got != null ? Join(got) : "-"));
                    }
                    // Criar a linha ja consome um trem do estoque; se nao veio, pede um.
                    if (TrainCount(line) == 0)
                        try { line.ApplyAsset(PreferredLocomotive(game), null, LineDirection.FORWARDS, null, true, false, false); }
                        catch (Exception e) { Log.Warn("Trem da linha " + (l + 1) + ": " + e.Message); }
                    if (TrainCount(line) == 0) res.LinesWithoutTrain++;
                    else { builtLines.Add(line); builtRoutes.Add(route); builtIndex.Add(l); }
                }

                if (trains != null || carriages != null) ApplyFleet(game, builtLines, builtIndex, trains, carriages, ref res);
                else UseSpareRollingStock(game, sc, builtLines, builtRoutes, ref res);

                res.TrainsByLine = new int[net.Lines.Length];
                res.CarriagesByLine = new int[net.Lines.Length];
                res.LineByGenome = new Line[net.Lines.Length];
                for (int i = 0; i < builtLines.Count; i++)
                {
                    res.LineByGenome[builtIndex[i]] = builtLines[i];
                    res.TrainsByLine[builtIndex[i]] = TrainCount(builtLines[i]);
                    res.CarriagesByLine[builtIndex[i]] = CarriageCount(builtLines[i]);
                }

                var db = game.AssetDatabase;
                res.CrossingsGame = db.GetTotalAssets(AssetType.Crossing) - db.GetAvailableAssets(AssetType.Crossing)
                                  + db.GetTotalAssets(AssetType.Bridge) - db.GetAvailableAssets(AssetType.Bridge);
                DemandReset.Verify(sc.City);
                res.Ok = res.LinesMismatched == 0 && res.LinesWithoutTrain == 0;
                res.Message = Describe(res);
            }
            catch (Exception e)
            {
                res.Message = "Erro ao aplicar: " + e.Message;
                Log.Error("NetworkApplier: " + e);
            }
            finally
            {
                if (tipSuppressed) SetAmbiguousTipRequired(true);
                // sucesso: o jogo volta a rodar para observarmos a rede; falha: fica pausado
                game.IsPaused = !res.Ok;
            }
            return res;
        }

        /// <summary>Null se o mapa e o mesmo da captura; senao, o motivo.</summary>
        private static string MapChanged(GameScenario sc, Network net)
        {
            var game = GameHook.Current;
            if (game == null || game != sc.Game || game.City != sc.City) return "A solucao e de outra partida.";
            if (game.IsOver) return "A partida acabou.";
            var now = GameHook.GetAllStations(sc.City);
            if (now.Count != sc.Stations.Length) return "O numero de estacoes mudou desde a captura.";
            for (int i = 0; i < sc.Stations.Length; i++)
            {
                var st = sc.Stations[i];
                if (!now.Contains(st) || st.Position != sc.Positions[i]
                    || st.Type.ToString() != sc.Problem.ShapeNames[sc.Problem.Shape[i]])
                    return "Uma estacao mudou de lugar ou de forma desde a captura.";
            }
            if (net.LinesUsed == 0) return "A rede esta vazia.";
            return null;
        }

        /// <summary>Simula o gesto de arrastar por cima das estacoes. Null se o jogo recusou.</summary>
        private static Line BuildLine(Game game, GameScenario sc, List<int> route)
        {
            var lb = game.LineBuilder;
            if (lb == null) return null;
            if (lb.IsBuilding) lb.HandleTouchCanceled();

            var first = sc.Stations[route[0]];
            lb.HandleStationTouchBegan(first, ToGlobal(game, first.Position));
            if (!lb.IsBuilding) return null;
            var line = lb.Line;

            for (int k = 1; k < route.Count && lb.IsBuilding; k++)
            {
                var st = sc.Stations[route[k]];
                lb.HandleTouchMove(ToGlobal(game, st.Position));
                RefreshTracks(line);
                lb.HandleStationTouchOver(st);
            }
            RefreshTracks(line);
            if (lb.IsBuilding) lb.HandleTouchEnded();
            return line != null && !line.IsMothballed && line.Index >= 0 ? line : null;
        }

        /// <summary>
        /// Gera os trilhos pendentes: montando a linha inteira num frame, os links
        /// ainda nao tem trilho (Link.Update e LateUpdate sao preguicosos) e o
        /// jogo estoura ao fechar o gesto ou ao por o trem.
        /// </summary>
        private static void RefreshTracks(Line line)
        {
            if (line == null) return;
            try
            {
                for (int i = 0; i < line.Count; i++) if (line[i] != null) line[i].Update();
                for (int i = 0; i < line.Count; i++) if (line[i] != null) line[i].LateUpdate();
            }
            catch (Exception e) { Log.Warn("RefreshTracks: " + e.Message); }
        }

        /// <summary>Sequencia de estacoes seguindo as conexoes dos links a partir do primeiro.</summary>
        private static int[] ExtractRoute(Line line, Dictionary<Station, int> idx)
        {
            try
            {
                var first = line.FirstActiveLink;
                var seq = new List<int>();
                var lk = first;
                for (int guard = 0; lk != null && guard < 512; guard++)
                {
                    var a = lk.Start != null ? lk.Start.Station : null;
                    var b = lk.End != null ? lk.End.Station : null;
                    if (a == null || b == null) break;
                    int ia, ib;
                    if (idx.TryGetValue(a, out ia) && (seq.Count == 0 || seq[seq.Count - 1] != ia)) seq.Add(ia);
                    if (idx.TryGetValue(b, out ib) && (seq.Count == 0 || seq[seq.Count - 1] != ib)) seq.Add(ib);
                    if (lk.NextLink == null || lk.NextLink == first) break;
                    lk = lk.NextLink;
                }
                return seq.Count >= 2 ? seq.ToArray() : null;
            }
            catch (Exception) { return null; }
        }

        private static bool SameRoute(int[] got, List<int> want)
        {
            if (got == null || got.Length != want.Count) return false;
            bool fwd = true, back = true;
            for (int k = 0; k < got.Length; k++)
            {
                fwd &= got[k] == want[k];
                back &= got[k] == want[want.Count - 1 - k];
            }
            return fwd || back;
        }

        private static string Describe(Result r)
        {
            var sb = new StringBuilder();
            sb.Append("Rede aplicada: ").Append(r.LinesBuilt).Append(" linha(s), ").Append(r.LinesRemoved).Append(" antiga(s) removida(s)");
            sb.Append(" | ").Append(r.PassengersRemoved).Append(" passageiro(s) zerado(s)");
            sb.Append(" | travessias ").Append(r.CrossingsGame).Append(" (modelo ").Append(r.CrossingsModel).Append(')');
            if (r.ExtraTrains > 0 || r.ExtraCarriages > 0)
                sb.Append(" | +").Append(r.ExtraTrains).Append(" trem(ns) e +").Append(r.ExtraCarriages).Append(" vagao(oes) extras");
            if (r.SpareTrains > 0 || r.SpareCarriages > 0)
                sb.Append(" | sobraram ").Append(r.SpareTrains).Append(" trem(ns), ").Append(r.SpareCarriages).Append(" vagao(oes)");
            if (r.LinesMismatched > 0) sb.Append(" | ").Append(r.LinesMismatched).Append(" linha(s) diferente(s) do pedido");
            if (r.LinesWithoutTrain > 0) sb.Append(" | ").Append(r.LinesWithoutTrain).Append(" linha(s) SEM TREM");
            if (!r.Ok) sb.Append(" | jogo pausado");
            return sb.ToString();
        }

        private static int TrainCount(Line line)
        {
            try { return line.ActiveTrainCount; } catch (Exception) { return 0; }
        }

        private static int CarriageCount(Line line)
        {
            try { return line.CarriageCount; } catch (Exception) { return 0; }
        }

        private static int Available(Metro.AssetDatabase db, AssetType t)
        {
            try { return db.GetAvailableAssets(t); } catch (Exception) { return 0; }
        }

        /// <summary>Frota pedida pelo modelo: completa cada linha ate os trens e vagoes da sua posicao no genoma.</summary>
        private static void ApplyFleet(Game game, List<Line> lines, List<int> index, int[] trains, int[] carriages, ref Result res)
        {
            var db = game.AssetDatabase;
            var loco = PreferredLocomotive(game);
            for (int i = 0; i < lines.Count; i++)
            {
                int want = trains != null && index[i] < trains.Length ? trains[index[i]] : 1;
                for (int guard = 0; TrainCount(lines[i]) < want && guard < 16 && Available(db, loco) > 0; guard++)
                {
                    int before = TrainCount(lines[i]);
                    try { lines[i].ApplyAsset(loco, null, LineDirection.FORWARDS, null, false, false, false); }
                    catch (Exception e) { Log.Warn("Trem pedido na linha: " + e.Message); }
                    if (TrainCount(lines[i]) <= before) break;
                    res.ExtraTrains++;
                }
            }
            for (int i = 0; i < lines.Count; i++)
            {
                int want = carriages != null && index[i] < carriages.Length ? carriages[index[i]] : 0;
                for (int guard = 0; CarriageCount(lines[i]) < want && guard < 64 && Available(db, AssetType.Carriage) > 0; guard++)
                {
                    int before = CarriageCount(lines[i]);
                    try { lines[i].ApplyAsset(AssetType.Carriage, null, LineDirection.FORWARDS, null, false, false, false); }
                    catch (Exception e) { Log.Warn("Vagao pedido na linha: " + e.Message); }
                    if (CarriageCount(lines[i]) <= before) break;
                    res.ExtraCarriages++;
                }
            }
            res.SpareTrains = Available(db, loco);
            res.SpareCarriages = Available(db, AssetType.Carriage);
        }

        /// <summary>
        /// O modelo do AG e estatico (um trem por linha, sem capacidade), mas o
        /// estoque tem as locomotivas de toda semana e os vagoes que o upgrade
        /// escolheu. Deixar no deposito e desperdicio: cada locomotiva extra vai
        /// para a linha com mais trilho por trem (frequencia mais baixa) e cada
        /// vagao para a linha com mais estacoes por veiculo (proxy de lotacao),
        /// pelo mesmo ApplyAsset do arrastar do jogador.
        /// </summary>
        private static void UseSpareRollingStock(Game game, GameScenario sc, List<Line> lines, List<List<int>> routes, ref Result res)
        {
            var db = game.AssetDatabase;
            int n = lines.Count;
            if (n == 0) return;

            var len = new double[n];
            var p = sc.Problem;
            for (int i = 0; i < n; i++)
                for (int k = 0; k + 1 < routes[i].Count; k++)
                {
                    var a = p.Stations[routes[i][k]];
                    var b = p.Stations[routes[i][k + 1]];
                    double dx = a.X - b.X, dy = a.Y - b.Y;
                    len[i] += Math.Sqrt(dx * dx + dy * dy);
                }

            var loco = PreferredLocomotive(game);
            var full = new bool[n];
            for (int guard = 0; guard < 128 && Available(db, loco) > 0; guard++)
            {
                int best = -1;
                double bestW = -1;
                for (int i = 0; i < n; i++)
                {
                    if (full[i]) continue;
                    int t = Math.Max(1, TrainCount(lines[i]));
                    int max;
                    try { max = lines[i].MaxLocomotivesPerLine(); } catch (Exception) { max = int.MaxValue; }
                    if (t >= max) { full[i] = true; continue; }
                    double w = len[i] / t;
                    if (w > bestW) { bestW = w; best = i; }
                }
                if (best < 0) break;
                int before = TrainCount(lines[best]);
                try { lines[best].ApplyAsset(loco, null, LineDirection.FORWARDS, null, false, false, false); }
                catch (Exception e) { Log.Warn("Trem extra na linha: " + e.Message); }
                if (TrainCount(lines[best]) > before) res.ExtraTrains++;
                else full[best] = true; // o jogo recusou: nao insiste nessa linha
            }

            Array.Clear(full, 0, n);
            for (int guard = 0; guard < 128 && Available(db, AssetType.Carriage) > 0; guard++)
            {
                int best = -1;
                double bestW = -1;
                for (int i = 0; i < n; i++)
                {
                    if (full[i]) continue;
                    double w = routes[i].Count / (double)(Math.Max(1, TrainCount(lines[i])) + CarriageCount(lines[i]));
                    if (w > bestW) { bestW = w; best = i; }
                }
                if (best < 0) break;
                int before = CarriageCount(lines[best]);
                try { lines[best].ApplyAsset(AssetType.Carriage, null, LineDirection.FORWARDS, null, false, false, false); }
                catch (Exception e) { Log.Warn("Vagao na linha: " + e.Message); }
                if (CarriageCount(lines[best]) > before) res.ExtraCarriages++;
                else full[best] = true;
            }

            res.SpareTrains = Available(db, loco);
            res.SpareCarriages = Available(db, AssetType.Carriage);
        }

        internal static AssetType PreferredLocomotive(Game game)
        {
            try
            {
                var t = game.AssetDatabase.AvailableLocomotiveAsset;
                if (t == AssetType.Locomotive || t == AssetType.Shinkansen || t == AssetType.Tram) return t;
            }
            catch (Exception) { }
            return AssetType.Locomotive;
        }

        private static void CancelPendingEdit(Game game)
        {
            try { if (game.LineBuilder != null && game.LineBuilder.IsBuilding) game.LineBuilder.HandleTouchCanceled(); }
            catch (Exception) { }
        }

        /// <summary>Station.Position esta no espaco local da CityLayer; o LineBuilder quer global.</summary>
        private static Vector2 ToGlobal(Game game, Vector2 local)
        {
            try { return game.City.CityLayer.LocalToGlobal(local); } catch (Exception) { return local; }
        }

        private static string Join(IEnumerable<int> v)
        {
            var sb = new StringBuilder();
            foreach (int x in v) { if (sb.Length > 0) sb.Append('-'); sb.Append(x); }
            return sb.ToString();
        }

        private static FieldInfo _profileData;
        private static MethodInfo _isTipRequired, _setTipRequired;

        /// <summary>
        /// A dica "estacao ambigua" percorre os trilhos ao fechar a linha e estoura
        /// com links recem-criados. Desliga so durante a aplicacao, em memoria
        /// (sem salvar o perfil). Devolve true se desligou.
        /// </summary>
        private static bool SetAmbiguousTipRequired(bool required)
        {
            try
            {
                if (_profileData == null)
                {
                    _profileData = typeof(Profile).GetField("profileData", BindingFlags.NonPublic | BindingFlags.Instance);
                    if (_profileData == null) return false;
                    var t = _profileData.FieldType;
                    _isTipRequired = t.GetMethod("IsTipRequired", new[] { typeof(Type) });
                    _setTipRequired = t.GetMethod("SetTipRequired", new[] { typeof(Type), typeof(bool) });
                }
                if (_isTipRequired == null || _setTipRequired == null) return false;
                var pd = _profileData.GetValue(Profile.Instance);
                if (pd == null) return false;
                var tip = AmbiguousStationTip.Type;
                if ((bool)_isTipRequired.Invoke(pd, new object[] { tip }) == required) return false;
                _setTipRequired.Invoke(pd, new object[] { tip, required });
                return true;
            }
            catch (Exception e)
            {
                Log.Warn("Dica de estacao ambigua: " + e.Message);
                return false;
            }
        }
    }
}
