using System;
using System.Reflection;
using System.Collections.Generic;
using System.Text;
using MiniMetroGA.Ga;
using UnityEngine;

namespace MiniMetroGA.Core
{
    /// <summary>
    /// Aplica cada solucao como um novo experimento: remove a rede anterior,
    /// zera passageiros e lotacao e reconstrui com o jogo pausado.
    /// Roda sempre na main thread. Nao preserva passageiros da rede antiga.
    /// </summary>
    public static class Applier
    {
        public struct Result
        {
            public int LinesBuilt, LinesRemoved, LinesFailed;
            public int LocomotivesPlaced, LocomotivesWanted, TrainsPending;
            public int CarriagesPlaced, CarriagesWanted;
            public int PassengersBefore, PassengersAfter;
            public int CrossingsModel, CrossingsGame;
            public int LinesWithoutTrain;
            public string Message;
            public bool Ok;
        }

        public static Result Apply(Game game, Snapshot snap, Genome genome)
        {
            var res = new Result();
            if (game == null || snap == null || genome == null)
            {
                res.Message = "Nada para aplicar.";
                return res;
            }

            var city = game.City;
            if (city == null) { res.Message = "Cidade indisponivel."; return res; }

            if (city != snap.CityRef || !FreshStart.Matches(city, snap, genome))
            {
                res.Message = "O mapa mudou ou a solucao e invalida. Capture e otimize novamente.";
                return res;
            }

            bool wasPaused = game.IsPaused;
            game.IsPaused = true;
            bool tipSuppressed = SetAmbiguousTipRequired(false);

            try
            {
                CancelPendingEdit(game);
                res.PassengersBefore = CountPassengers(city);
                int n = genome.RouteCount;

                var idx = new Dictionary<Station, int>(snap.N);
                for (int i = 0; i < snap.N; i++) if (snap.StationRefs[i] != null) idx[snap.StationRefs[i]] = i;

                // Validar as APIs de reset antes de remover qualquer linha.
                FreshStart.Validate();
                res.LinesRemoved = city.LineCount;
                FreshStart.RemoveNetwork(city);

                FreshStart.ResetStations(city);
                var lineOf = new Line[n];

                // ---- linhas novas ----
                for (int r = 0; r < n; r++)
                {
                    if (lineOf[r] != null) continue;
                    var route = genome.Routes[r];
                    if (route.Count < 2) continue;
                    Line built;
                    try { built = BuildLine(game, snap, route, genome.Loops[r]); }
                    catch (Exception e)
                    {
                        // Uma linha que o jogo recusou no meio do gesto nao pode
                        // derrubar as outras: cancela o gesto pendente e segue.
                        Log.Warn("Linha " + (r + 1) + " falhou dentro do LineBuilder: " + e);
                        CancelPendingEdit(game);
                        built = null;
                    }
                    if (built == null) { res.LinesFailed++; continue; }
                    lineOf[r] = built;
                    res.LinesBuilt++;
                    var got = Snapshot.ExtractRoute(built, idx);
                    int ins3; bool same3;
                    bool gLoop3 = genome.Loops[r] && route.Count >= 3;
                    if (got == null || !Relation(got, SafeLoop(built) && got.Length >= 3, route, gLoop3, out ins3, out same3) || ins3 != 0)
                    {
                        Log.Warn(string.Format("Applier: linha {0} desenhada diferente ({1} travessia(s) livre(s)). queria {2}, ficou {3}",
                            r + 1, FreeCrossings(game), Join(route), got != null ? Join(got) : "-"));
                        res.LinesFailed++;
                    }
                }

                // ---- frota do estoque, sem esperar a rede antiga ----
                AdjustFleet(game, snap, genome, lineOf, ref res);
                // ---- conferencia: travessias do modelo x do jogo ----
                res.CrossingsModel = genome.Breakdown.CrossingsUsed;
                try
                {
                    var db = game.AssetDatabase;
                    res.CrossingsGame = db.GetTotalAssets(AssetType.Crossing) - db.GetAvailableAssets(AssetType.Crossing);
                }
                catch (Exception) { res.CrossingsGame = -1; }
                if (res.CrossingsGame >= 0 && res.CrossingsGame != res.CrossingsModel)
                    Log.Warn(string.Format("Applier: travessias no jogo {0}, no modelo {1} (a deteccao de agua divergiu)",
                        res.CrossingsGame, res.CrossingsModel));

                res.PassengersAfter = CountPassengers(city);
                FreshStart.Verify(city);
                res.Ok = res.LinesFailed == 0 && res.LinesWithoutTrain == 0 && res.TrainsPending == 0
                         && res.CarriagesPlaced == res.CarriagesWanted;
                res.Message = Describe(res, snap) + (res.Ok ? "" : " | Aplicacao incompleta; jogo pausado.");
            }
            catch (Exception e)
            {
                res.Message = "Erro ao aplicar: " + e.Message;
                Log.Error("Applier: " + e);
            }
            finally
            {
                if (tipSuppressed) SetAmbiguousTipRequired(true);
                game.IsPaused = res.Ok ? wasPaused : true;
            }

            return res;
        }

        // Compara rotas admitindo inversao e rotacao de loops.
        internal static bool Relation(int[] c, bool cLoop, List<int> g, bool gLoop, out int ins, out bool same)
        {
            ins = 0; same = true;
            if (c.Length < 2 || g.Count < c.Length || cLoop != gLoop) return false;
            ins = g.Count - c.Length;
            int m = g.Count;
            if (!cLoop)
            {
                if (IsSubseq(c, g, 0, 1, false)) { same = true; return true; }
                if (IsSubseq(c, g, m - 1, -1, false)) { same = false; return true; }
                return false;
            }
            int start = Find(g, c[0]);
            if (start < 0) return false;
            if (IsSubseq(c, g, start, 1, true)) { same = true; return true; }
            if (IsSubseq(c, g, start, -1, true)) { same = false; return true; }
            return false;
        }

        private static bool IsSubseq(int[] c, List<int> g, int start, int step, bool cyclic)
        {
            int m = g.Count, i = 0;
            for (int k = 0; k < m; k++)
            {
                int j = start + step * k;
                if (cyclic) j = ((j % m) + m) % m;
                else if (j < 0 || j >= m) break;
                if (i < c.Length && c[i] == g[j]) i++;
            }
            return i == c.Length;
        }

        private static int FreeCrossings(Game game)
        {
            try { return game.AssetDatabase.GetAvailableAssets(AssetType.Crossing); }
            catch (Exception) { return -1; }
        }

        /// <summary>Aloca a frota diretamente do estoque liberado.</summary>
        private static void AdjustFleet(Game game, Snapshot snap, Genome genome, Line[] lineOf, ref Result res)
        {
            var type = PreferredLocomotive(game);
            for (int r = 0; r < genome.RouteCount; r++)
            {
                var line = lineOf[r];
                if (line == null) continue;
                int want = genome.Locos[r];
                int before = TrainCountOf(line);
                res.LocomotivesWanted += Math.Max(0, want - before);
                if (genome.Loops[r])
                    PlaceLoopTrains(game, snap, line, genome.Routes[r], want, genome.RevOf(r));
                else
                    while (TrainCountOf(line) < want)
                        if (!TryApplyAsset(line, type)) break;
                int have = TrainCountOf(line);
                res.LocomotivesPlaced += Math.Max(0, have - before);
                res.TrainsPending += Math.Max(0, want - have);
                if (have == 0) res.LinesWithoutTrain++;

                int missingCars = Math.Max(0, genome.Cars[r] - CarsOf(line));
                res.CarriagesWanted += missingCars;
                for (int i = 0; i < missingCars; i++)
                {
                    if (!TryApplyAsset(line, AssetType.Carriage)) break;
                    res.CarriagesPlaced++;
                }
            }
        }

        private static int CountPassengers(City city)
        {
            int total = 0;
            try
            {
                foreach (var s in GameHook.GetAllStations(city)) total += s.PeepCount;
                for (int i = 0; i < city.LineCount; i++)
                {
                    var l = city.GetLine(i);
                    if (l != null) total += l.PeepCount;
                }
            }
            catch (Exception) { }
            return total;
        }

        /// <summary>
        /// Mensagem que diz o que aconteceu E por que faltou. "0 vagoes" sozinho
        /// parece defeito do mod; "0 vagoes (nenhum no inventario)" e informacao.
        /// </summary>
        private static string Describe(Result res, Snapshot snap)
        {
            var sb = new StringBuilder();
            sb.Append("Reinicio sem filas | ");
            sb.AppendFormat("{0} desenhada(s), {1} apagada(s)", res.LinesBuilt, res.LinesRemoved);
            if (res.LinesFailed > 0) sb.AppendFormat(", {0} recusada(s) pelo jogo", res.LinesFailed);
            sb.AppendFormat(" | trens +{0}/{1}", res.LocomotivesPlaced, res.LocomotivesWanted);
            if (res.TrainsPending > 0) sb.AppendFormat(" ({0} faltando)", res.TrainsPending);
            sb.AppendFormat(" | vagoes +{0}/{1}", res.CarriagesPlaced, res.CarriagesWanted);
            sb.AppendFormat(" | travessias {0} (modelo {1})", res.CrossingsGame, res.CrossingsModel);
            if (res.PassengersAfter != res.PassengersBefore)
                sb.AppendFormat(" | passageiros {0} -> {1}", res.PassengersBefore, res.PassengersAfter);

            if (res.LinesWithoutTrain > 0)
                sb.AppendFormat(" | ATENCAO: {0} linha(s) SEM TREM", res.LinesWithoutTrain);
            else if (res.CarriagesWanted == 0 && snap.CarsTotal == 0)
                sb.Append(" (a cidade ainda nao deu nenhum vagao)");
            return sb.ToString();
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

        private static int TrainCountOf(Line line)
        {
            try { return line.ActiveTrainCount; } catch (Exception) { return 0; }
        }

        private static int CarsOf(Line line)
        {
            try { return line.CarriageCount; } catch (Exception) { return 0; }
        }

        private static bool SafeLoop(Line line)
        {
            try { return line.IsLooping; } catch (Exception) { return false; }
        }

        private static bool TryApplyAsset(Line line, AssetType type)
        {
            return SafeApply(line, type, null, LineDirection.FORWARDS, null);
        }

        private static int _applyErrors;

        /// <summary>
        /// Line.ApplyAsset sem deixar estrago. Line.AddTrain poe o trem na lista
        /// da linha ANTES de Train.Start criar a locomotiva; se o Start estoura
        /// no meio, sobra um trem oco, e Line.ActiveTrainCount (que o jogo chama
        /// em Game.IsPaused, no placar de conquistas...) passa a estourar em todo
        /// frame (Londres, 2026-09-25, logo depois de encaixar uma estacao no meio
        /// de um trecho). Aqui a falha vai para o log e o trem oco sai da linha.
        /// </summary>
        private static bool SafeApply(Line line, AssetType type, TrackPosition? pos, LineDirection dir, Railcar existing)
        {
            try { return line.ApplyAsset(type, pos, dir, existing, true, false, false); }
            catch (Exception e)
            {
                if (_applyErrors++ < 5)
                    Log.Warn("Applier: ApplyAsset(" + type + (existing != null ? ", movido" : "") + ") na linha "
                             + SafeIndex(line) + " estourou: " + e);
                ScrubOrphans(line);
                return false;
            }
        }

        private static FieldInfo _lineTrains;

        /// <summary>Tira da linha os trens sem locomotiva (ver SafeApply).</summary>
        private static void ScrubOrphans(Line line)
        {
            try
            {
                if (_lineTrains == null)
                    _lineTrains = typeof(Line).GetField("trains", BindingFlags.NonPublic | BindingFlags.Instance);
                var list = _lineTrains != null ? _lineTrains.GetValue(line) as List<Train> : null;
                if (list == null) return;
                int removed = 0;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    var t = list[i];
                    if (t == null || t.Locomotive != null) continue;
                    // Line.RemoveTrain le a locomotiva: tira direto da lista
                    try { if (!t.Link.IsNull) t.Link.Link.RemoveTrain(t); } catch (Exception) { }
                    list.RemoveAt(i);
                    removed++;
                }
                if (removed > 0)
                    Log.Warn("Applier: " + removed + " trem(ns) sem locomotiva tirado(s) da linha " + SafeIndex(line) + ".");
            }
            catch (Exception e) { Log.Warn("Applier: limpeza de trem sem locomotiva: " + e.Message); }
        }

        private static int SafeIndex(Line line)
        {
            try { return line.Index; } catch (Exception) { return -1; }
        }

        /// <summary>
        /// Loop: o jogo alterna o sentido de cada trem novo (Line.AddTrain). Aqui
        /// cada trem vai no sentido que o genoma pediu: `want - rev` na ordem da
        /// rota e `rev` contra. Trem sobrando num sentido que falta no outro e
        /// virado; os que faltam entram com posicao e sentido explicitos,
        /// espalhados pelo loop, usando os recursos liberados pelo reset.
        /// </summary>
        private static void PlaceLoopTrains(Game game, Snapshot snap, Line line, List<int> route, int want, int rev)
        {
            try
            {
                var links = new List<Link>();
                for (int i = 0; i < line.Count; i++)
                {
                    var lk = line[i];
                    if (lk != null && lk.State == LinkState.ACTIVE && lk.Start != null && lk.End != null
                        && lk.Start.Station != null && lk.End.Station != null)
                        links.Add(lk);
                }
                if (links.Count == 0) return;

                // FORWARDS do jogo anda na ordem da rota do genoma?
                bool fwdIsGenome = true;
                int m = route.Count;
                for (int k = 0; k < m; k++)
                {
                    if (snap.StationRefs[route[k]] != links[0].Start.Station) continue;
                    fwdIsGenome = snap.StationRefs[route[(k + 1) % m]] == links[0].End.Station;
                    break;
                }

                int[] target = { Math.Max(0, want - rev), Math.Max(0, rev) };
                int[] have = new int[2];
                var trains = new List<Train>();
                for (int k = 0; k < line.TrainCount; k++)
                {
                    var t = line.GetTrain(k);
                    if (t == null || t.Link.IsNull || t.Locomotive == null || t.Locomotive.State == RailcarState.MOTHBALLED) continue;
                    trains.Add(t);
                    have[GenomeDir(t.Link.Direction, fwdIsGenome)]++;
                }
                // trem sobrando num sentido que falta no outro: vira
                foreach (var t in trains)
                {
                    int d = GenomeDir(t.Link.Direction, fwdIsGenome);
                    if (have[d] > target[d] && have[1 - d] < target[1 - d])
                    {
                        t.HandleLinkReversed();
                        have[d]--;
                        have[1 - d]++;
                        line.City.DirtyConnectivity();
                    }
                }

                var type = PreferredLocomotive(game);
                int total = have[0] + have[1];
                for (int d = 0; d < 2; d++)
                {
                    while (have[d] < target[d])
                    {
                        // espalha: o i-esimo trem entra no link i*L/T
                        var lk = links[(total * links.Count / Math.Max(1, want)) % links.Count];
                        bool gameFwd = (d == 0) == fwdIsGenome;
                        var pos = gameFwd
                            ? new TrackPosition(lk.FirstTrack, 0f)
                            : new TrackPosition(lk.LastTrack, lk.LastTrack.Length);
                        var dir = gameFwd ? LineDirection.FORWARDS : LineDirection.BACKWARDS;
                        bool ok = SafeApply(line, type, pos, dir, null);
                        if (!ok) return;
                        have[d]++;
                        total++;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Warn("Applier: sentido dos trens do loop: " + e.Message);
            }
        }

        private static int GenomeDir(LineDirection dir, bool fwdIsGenome)
        {
            bool fwd = dir == LineDirection.FORWARDS;
            return fwd == fwdIsGenome ? 0 : 1;
        }

        private static void CancelPendingEdit(Game game)
        {
            try
            {
                var lb = game.LineBuilder;
                if (lb != null && lb.IsBuilding) lb.HandleTouchCanceled();
            }
            catch (Exception) { }
        }

        /// <summary>
        /// Constroi uma linha simulando o gesto de arrastar por cima das estacoes.
        /// Devolve a Line criada, ou null se o jogo recusou a jogada.
        /// </summary>
        private static Line BuildLine(Game game, Snapshot snap, List<int> route, bool loop)
        {
            var lb = game.LineBuilder;
            if (lb == null) return null;
            if (lb.IsBuilding) lb.HandleTouchCanceled();

            var first = snap.StationRefs[route[0]];
            if (first == null) return null;

            lb.HandleStationTouchBegan(first, ToGlobal(game, first.Position));
            if (!lb.IsBuilding)
            {
                if (Log.Verbose)
                    Log.Warn("LineBuilder recusou iniciar em " + route[0] + " (sem linha livre?)");
                return null;
            }

            var line = lb.Line;

            for (int k = 1; k < route.Count; k++)
            {
                var st = snap.StationRefs[route[k]];
                if (st == null) continue;
                lb.HandleTouchMove(ToGlobal(game, st.Position));
                RefreshTracks(line);
                lb.HandleStationTouchOver(st);
                if (!lb.IsBuilding) break; // o jogo fechou a linha sozinho
            }

            // Fechar o loop (e soltar o gesto) roda o TipSystem, que percorre os
            // trilhos de cada link. Montando a linha inteira num frame, os links
            // ainda nao geraram trilho (isso e lazy, no Link.Update) e o jogo
            // estourava NullReference em Station.GetAmbiguousSections.
            RefreshTracks(line);
            if (loop && lb.IsBuilding && route.Count >= 3)
            {
                lb.HandleTouchMove(ToGlobal(game, first.Position));
                lb.HandleStationTouchOver(first);
                RefreshTracks(line);
            }

            if (lb.IsBuilding) lb.HandleTouchEnded();

            return line != null && !line.IsMothballed && line.Index >= 0 ? line : null;
        }

        private static int Find(List<int> g, int x)
        {
            for (int i = 0; i < g.Count; i++) if (g[i] == x) return i;
            return -1;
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
        /// A dica "estacao ambigua" (AmbiguousStationTip) roda em Line.Start e
        /// percorre os trilhos de todos os links da linha. Construindo a linha num
        /// frame so, o link recem-criado ainda nao tem trilho e o jogo estoura
        /// NullReference em Station.GetAmbiguousSections - e a linha fica pela
        /// metade. Enquanto o perfil ainda "precisa" dessa dica (perfil novo), a
        /// desligamos so durante o Apply, direto no ProfileData em memoria (sem
        /// Profile.Save), e religamos no fim. Devolve true se desligou.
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
                bool now = (bool)_isTipRequired.Invoke(pd, new object[] { tip });
                if (now == required) return false;
                _setTipRequired.Invoke(pd, new object[] { tip, required });
                return true;
            }
            catch (Exception e)
            {
                Log.Warn("Applier: nao consegui mexer na dica de estacao ambigua: " + e.Message);
                return false;
            }
        }

        /// <summary>Gera os trilhos pendentes de todos os links da linha.</summary>
        private static void RefreshTracks(Line line)
        {
            if (line == null) return;
            try
            {
                for (int i = 0; i < line.Count; i++)
                {
                    var link = line[i];
                    if (link != null) link.Update();
                }
                // Link.Update so regenera a lista de trilhos; quem liga
                // NextTrack/PreviousTrack e soma o comprimento e o GenerateGeo do
                // LateUpdate (depois da solda, que olha os vizinhos). Sem isso, um
                // trem posto no mesmo frame estoura em TrackPosition.LinkDistance,
                // que anda de FirstTrack por NextTrack (Londres, 2026-09-25).
                for (int i = 0; i < line.Count; i++)
                {
                    var link = line[i];
                    if (link != null) link.LateUpdate();
                }
            }
            catch (Exception e) { Log.Warn("RefreshTracks: " + e.Message); }
        }

        /// <summary>
        /// Station.Position esta no espaco local da CityLayer, mas o LineBuilder
        /// espera coordenadas globais (ele mesmo converte de volta).
        /// </summary>
        private static Vector2 ToGlobal(Game game, Vector2 localPos)
        {
            try { return game.City.CityLayer.LocalToGlobal(localPos); }
            catch (Exception) { return localPos; }
        }
    }
}
