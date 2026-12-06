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
            public int PassengersRemoved, CrossingsGame, CrossingsModel;
        }

        public static Result Apply(GameScenario sc, Network net, int crossingsModel)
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
            if (r.LinesMismatched > 0) sb.Append(" | ").Append(r.LinesMismatched).Append(" linha(s) diferente(s) do pedido");
            if (r.LinesWithoutTrain > 0) sb.Append(" | ").Append(r.LinesWithoutTrain).Append(" linha(s) SEM TREM");
            if (!r.Ok) sb.Append(" | jogo pausado");
            return sb.ToString();
        }

        private static int TrainCount(Line line)
        {
            try { return line.ActiveTrainCount; } catch (Exception) { return 0; }
        }

        private static AssetType PreferredLocomotive(Game game)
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
