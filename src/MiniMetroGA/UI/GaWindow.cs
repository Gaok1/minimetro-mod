namespace MiniMetroGA.UI
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using MiniMetroGA.Control;
    using MiniMetroGA.Integration;
    using MiniMetroGA.Optimizer.Algorithms;
    using MiniMetroGA.Optimizer.Model;
    using UnityEngine;

    /// <summary>
    /// Painel do mod (F8). So apresenta e repassa comandos: quem decide e
    /// executa e a <see cref="OptimizerSession"/>.
    /// </summary>
    public class GaWindow : IDisposable
    {
        private const int WindowId = 0x6A17;
        private static readonly string[] TabNames = { "Controle", "Parametros", "Busca", "Resultado", "Log" };
        private const int SearchTab = 2;

        public bool Visible;
        public Hud Hud;
        public readonly OptimizerSession Session = new OptimizerSession();

        private Rect _rect = new Rect(24, 24, 580, 700);
        private int _tab;
        private readonly float[] _scroll = new float[5];
        private readonly float[] _contentH = new float[5];
        private readonly SearchView _search = new SearchView();
        private Rect _viewport;

        private string _status = "Entre numa cidade e aperte F10.";
        private Color _statusColor;
        private bool _logScale;
        private bool _showGreedy;
        private bool _lockedByUs, _resizing;
        private Vector2 _resizeGrab;
        private string _drawError;

        private GameHook.Inventory _inv;
        private float _invAt;

        private Texture2D _chartTex, _netTex;
        private float _lastRedraw;
        private const int ChartW = 512, ChartH = 150, NetW = 512, NetH = 300;

        public GaWindow()
        {
            _statusColor = Theme.TextDim;
            _viewport = new Rect(0f, 132f, _rect.width - 24f, _rect.height - 190f);
        }

        // ==================================================================
        // Comandos (atalhos e botoes)
        // ==================================================================

        public void TogglePause()
        {
            var game = GameHook.Current;
            if (game == null) { Status("Nenhuma partida ativa.", Theme.Warn); return; }
            game.IsPaused = !game.IsPaused;
            Status(game.IsPaused ? "Jogo pausado." : "Jogo retomado.", Theme.Accent2);
        }

        public void StartSolve()
        {
            var game = GameHook.Current;
            if (game == null) { Status("Nenhuma partida ativa.", Theme.Warn); return; }
            if (Advisor.Busy) { Status("Espere a decisao do upgrade da semana antecipada (o estoque vai mudar).", Theme.Warn); return; }
            string msg = Session.Start(game);
            Status(msg, Session.IsRunning ? Theme.Accent : Theme.Danger);
        }

        public void ApplyBest()
        {
            var res = Session.Apply();
            Status(res.Message, res.Ok ? Theme.Accent : Theme.Danger);
        }

        // ==================================================================
        public void Tick()
        {
            Widgets.ReleaseIfMouseUp();
            var game = GameHook.Current;

            bool wasRunning = Session.IsRunning;
            Session.Tick();
            if (wasRunning && !Session.IsRunning) ReportFinished();
            Advisor.Tick(game, Session.Parameters, Status);

            // graficos da busca: desenhados na GPU aqui no Update, so com a aba aberta
            if (Visible && _tab == SearchTab && Session.Ga != null && Session.Scenario != null)
            {
                try { _search.Render(Session.Ga, Session.Scenario.Problem, LinePalette(), Session.IsRunning); }
                catch (Exception e) { Log.Error("SearchView.Render: " + e); }
            }

            if (game != null && Time.unscaledTime - _invAt > 0.25f)
            {
                _inv = GameHook.ReadInventory(game);
                _invAt = Time.unscaledTime;
            }

            // com o mouse sobre o painel, um clique nao pode virar traco de linha no mapa
            if (game != null)
            {
                var mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                bool over = (Visible && _rect.Contains(mouse)) || (Hud != null && Hud.Contains(mouse));
                if (over != _lockedByUs) { SafeSetLocked(game, over); _lockedByUs = over; }
            }

            if (Hud != null)
            {
                Hud.PanelOpen = Visible;
                Hud.HasGame = game != null;
                Hud.GamePaused = game != null && SafeIsPaused(game);
                Hud.State = Session.State;
                Hud.Generation = Session.Ga != null ? Session.Ga.Generation : 0;
                Hud.TotalGenerations = Session.Ga != null ? Session.Ga.Parameters.Generations : 0;
                Hud.BestFitness = Session.Ga != null && Session.Ga.Best != null ? Session.Ga.Best.Fitness : double.MaxValue;
            }
        }

        private void ReportFinished()
        {
            if (Session.State == SessionState.Failed) { Status("O AG falhou: " + Session.Error, Theme.Danger); return; }
            if (Session.BestEval == null) { Status("O AG nao achou rede valida.", Theme.Warn); return; }
            Status(string.Format("AG pronto em {0:N2} s: F {1:N4} (guloso {2:N4}). F11 aplica.",
                Session.ComputeSeconds, Session.BestEval.Fitness, Session.GreedyEval.Fitness), Theme.Accent2);
        }

        private void Status(string msg, Color color)
        {
            _status = msg;
            _statusColor = color;
            if (Hud != null) Hud.Say(msg, color);
        }

        // ==================================================================
        // Janela
        // ==================================================================

        public void Draw()
        {
            if (!Visible) return;
            Theme.Ensure();
            var old = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _rect = GUI.Window(WindowId, _rect, DrawWindow, GUIContent.none);
            GUI.backgroundColor = old;
            _rect.x = Mathf.Clamp(_rect.x, -_rect.width + 80f, Screen.width - 80f);
            _rect.y = Mathf.Clamp(_rect.y, 0f, Screen.height - 40f);
        }

        private void DrawWindow(int id)
        {
            var full = new Rect(0f, 0f, _rect.width, _rect.height);
            if (Event.current.type == EventType.Repaint)
            {
                Theme.Panel(new Rect(1f, 1f, _rect.width - 2f, _rect.height - 2f), 12f, Theme.Bg, Theme.Edge);
                Theme.LineStripes(new Rect(14f, 5f, _rect.width - 28f, 3f));
            }

            if (_drawError != null) { DrawErrorState(); return; }
            try
            {
                GUILayout.BeginArea(new Rect(12f, 8f, _rect.width - 24f, _rect.height - 16f));
                DrawBody();
                GUILayout.EndArea();
            }
            catch (Exception e)
            {
                // um estouro aqui desbalanceia os grupos de layout: congela num erro legivel
                _drawError = e.ToString();
                Log.Error("GaWindow.Draw: " + e);
            }
            DrawResizeGrip();
            GUI.DragWindow(new Rect(0f, 0f, _rect.width - 22f, 30f));
        }

        private void DrawBody()
        {
            var game = GameHook.Current;
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Otimizador genetico", Theme.Title);
            GUILayout.FlexibleSpace();
            var close = GUILayoutUtility.GetRect(24f, 24f, GUILayout.Width(24), GUILayout.Height(24));
            if (Widgets.RoundButton(close, "x", Theme.Text, Color.white, Theme.Text)) Visible = false;
            GUILayout.EndHorizontal();
            GUILayout.Label(game == null ? "sem partida ativa" : Header(game), Theme.Dim);
            GUILayout.Space(4);
            _tab = Widgets.Tabs(_tab, TabNames);
            GUILayout.Space(6);

            // o rect so e confiavel no Repaint; os outros passes reusam o ultimo
            var measured = GUILayoutUtility.GetRect(10f, 10f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint && measured.width > 1f) _viewport = measured;

            Widgets.BeginScroll(_viewport, ref _scroll[_tab], _contentH[_tab]);
            switch (_tab)
            {
                case 0: DrawControl(game); break;
                case 1: DrawParams(); break;
                case SearchTab: _search.Draw(Session.Ga, Session.IsRunning); break;
                case 3: DrawResult(); break;
                default: DrawLog(); break;
            }
            _contentH[_tab] = Widgets.EndScroll(_contentH[_tab]);

            GUILayout.Space(4);
            var bar = GUILayoutUtility.GetRect(10f, 24f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                Theme.Panel(bar, 12f, Theme.Card, Theme.Edge);
                Theme.Station(new Vector2(bar.x + 13f, bar.center.y), 11f, 2.5f, _statusColor, _statusColor);
            }
            GUI.Label(new Rect(bar.x + 24f, bar.y + 1f, bar.width - 30f, bar.height), _status, Theme.Mono);
        }

        // ------------------------------------------------------------------
        private void DrawControl(Game game)
        {
            bool running = Session.IsRunning;

            Widgets.BeginCard("Fluxo");
            GUILayout.Label("1. Otimizar captura o snapshot, bloqueia novas estacoes e roda o AG (e o guloso).", Theme.Dim);
            GUILayout.Label("2. Aplicar zera a demanda de todas as estacoes, desenha a rede e retoma o jogo.", Theme.Dim);
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUI.enabled = game != null;
            bool paused = game != null && SafeIsPaused(game);
            if (Widgets.Button(paused ? "Retomar  F9" : "Pausar  F9", paused ? Theme.Warn : Theme.Card, 30f)) TogglePause();
            GUI.enabled = game != null && !running && !Session.StudyRunning;
            if (Widgets.Button("Otimizar  F10", Theme.Accent, 30f)) StartSolve();
            GUI.enabled = running;
            if (Widgets.Button("Parar", Theme.Danger, 30f)) { Session.Stop(); Status("AG interrompido; fica o melhor ate aqui.", Theme.Warn); }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            GUI.enabled = game != null && Session.HasSolution;
            if (Widgets.Button("Aplicar a melhor solucao  F11", Theme.Accent2, 34f)) ApplyBest();
            GUI.enabled = true;

            Widgets.EndCard();

            DrawStationToggle(game, running);

            Widgets.BeginCard("Cidade agora");
            if (game == null) GUILayout.Label("entre numa cidade para ver", Theme.Dim);
            else
            {
                Widgets.Field("Estacoes abertas / agendadas", _inv.Stations + " / " + _inv.FutureStations);
                Widgets.Field("Linhas (total)", _inv.LinesTotal.ToString());
                Widgets.Field("Locomotivas (total)", _inv.LocosTotal.ToString());
                Widgets.Field("Tuneis e pontes (total)", _inv.CrossingsTotal.ToString());
                Widgets.Field("Linhas desenhadas agora", _inv.Lines.ToString());
            }
            Widgets.EndCard();

            DrawUpgradeCard(game);
            DrawSnapshotCard();
            DrawProgressCard();
        }

        /// <summary>Qual upgrade escolher: um AG por opcao, sobre o snapshot atual.</summary>
        private void DrawUpgradeCard(Game game)
        {
            var study = Session.Study;
            Widgets.BeginCard("Upgrade da semana");
            GUILayout.Label("Roda o AG para cada escolha (toda opcao inclui a locomotiva da semana) e compara o fitness.", Theme.Dim);
            GUI.enabled = game != null && !Session.IsRunning && !Session.StudyRunning;
            if (Widgets.Button("Comparar upgrades (" + Session.StudySeeds + " sementes por opcao)", Theme.Accent2, 28f))
            {
                string msg = Session.StartUpgradeStudy(game);
                Status(msg, Session.StudyRunning ? Theme.Accent : Theme.Danger);
            }
            GUI.enabled = true;

            if (study != null)
            {
                var r = GUILayoutUtility.GetRect(100f, 18f, GUILayout.ExpandWidth(true));
                Widgets.Bar(r, study.Progress, Session.StudyRunning ? Theme.Accent : Theme.Accent2,
                    Session.StudyRunning ? "rodando: " + UpgradeStudy.Name(study.Options[study.CurrentOption]) : "concluido");
                double baseF = study.FitnessOf(0);
                for (int i = 0; i < study.Options.Length; i++)
                {
                    double f = study.FitnessOf(i);
                    string val = double.IsPositiveInfinity(f) ? "-" : f.ToString("N4");
                    if (i > 0 && !double.IsPositiveInfinity(f) && !double.IsPositiveInfinity(baseF) && baseF > 0)
                        val += string.Format("  ({0:+0.0;-0.0;0.0}%)", (baseF - f) / baseF * 100.0);
                    Widgets.Field(UpgradeStudy.Name(study.Options[i]), val);
                }
                if (study.Done)
                {
                    int rec = study.Recommended();
                    Widgets.Field("Recomendado", UpgradeStudy.Name(study.Options[rec]), Theme.Accent);
                    if (study.Options[rec] == Upgrade.CarriageOrInterchange)
                        GUILayout.Label("linha e tunel nao melhoram a rede deste snapshot", Theme.Dim);
                    else if (CloseCall(study, rec))
                        GUILayout.Label("diferenca menor que 1% para a segunda opcao: empate tecnico", Theme.Dim);
                }
                GUILayout.Label("vagao e baldeacao nao mudam o modelo estatico (sem capacidade): sao a linha de base", Theme.Dim);
            }
            Widgets.EndCard();
        }

        private static bool CloseCall(UpgradeStudy s, int rec)
        {
            double best = s.FitnessOf(rec);
            for (int i = 0; i < s.Options.Length; i++)
                if (i != rec && s.FitnessOf(i) - best < 0.01 * best) return true;
            return false;
        }

        /// <summary>Pausar / deixar surgir novas estacoes, a qualquer momento da partida.</summary>
        private void DrawStationToggle(Game game, bool running)
        {
            bool frozen = game != null && StationFreeze.IsFrozen(game.City);
            Widgets.BeginCard("Novas estacoes");
            Widgets.Field("Agora", frozen ? "PAUSADAS - o mapa nao muda" : "surgindo normalmente", frozen ? Theme.Accent : Theme.Warn);
            GUILayout.BeginHorizontal();
            GUI.enabled = game != null && !frozen;
            if (Widgets.Button("Pausar estacoes", frozen ? Theme.Accent : Theme.Card, 30f))
            {
                try { StationFreeze.Freeze(game); Status("Novas estacoes pausadas.", Theme.Accent2); }
                catch (Exception e) { Log.Error("StationFreeze: " + e); Status(e.Message, Theme.Danger); }
            }
            GUI.enabled = game != null && frozen && !running;
            if (Widgets.Button("Deixar surgir", frozen ? Theme.Card : Theme.Warn, 30f))
            {
                StationFreeze.Release();
                Status("Novas estacoes voltam a surgir, com o tempo que faltava para cada uma.", Theme.Warn);
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = game != null && !running;
            if (Widgets.Button("Forcar proxima (F7)", Theme.Card, 30f)) ForceStations(1);
            if (Widgets.Button("Forcar +5", Theme.Card, 30f)) ForceStations(5);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Label("Otimizar (F10) pausa as estacoes sozinho, para o mapa ficar o do snapshot.", Theme.Dim);
            GUILayout.Label("Forcar abre agora as proximas estacoes da agenda do jogo, mesmo pausadas.", Theme.Dim);
            Widgets.EndCard();
        }

        /// <summary>Antecipa as proximas estacoes agendadas (botoes e F7).</summary>
        public void ForceStations(int count)
        {
            var game = GameHook.Current;
            if (game == null) { Status("Abra uma partida primeiro.", Theme.Warn); return; }
            if (Session.IsRunning || Session.StudyRunning) { Status("Espere o AG terminar para mudar o mapa.", Theme.Warn); return; }
            if (Advisor.Busy) { Status("Espere a decisao do upgrade da semana antecipada.", Theme.Warn); return; }
            int n, weeks, firstWeek;
            try { n = StationFreeze.ForceNext(game, count, out weeks, out firstWeek); }
            catch (Exception e) { Log.Error("ForceNext: " + e); Status(e.Message, Theme.Danger); return; }
            if (n == 0) { Status("Nao ha mais estacoes agendadas nesta cidade.", Theme.Warn); return; }
            string msg = n + (n == 1 ? " estacao antecipada" : " estacoes antecipadas");
            if (Session.Scenario != null) msg += "; o snapshot ficou velho, rode F10 de novo";
            if (SafeIsPaused(game)) msg += " (abrem quando o jogo voltar)";
            if (weeks > 0)
            {
                Advisor.Enqueue(game, weeks, firstWeek);
                msg += weeks == 1 ? "; passou uma segunda-feira, o AG vai escolher o upgrade"
                                  : "; passaram " + weeks + " segundas-feiras, o AG vai escolher os upgrades";
            }
            Status(msg + ".", Theme.Accent2);
        }

        /// <summary>Upgrades das semanas puladas ao antecipar estacoes.</summary>
        public readonly UpgradeAdvisor Advisor = new UpgradeAdvisor();

        private void DrawSnapshotCard()
        {
            var sc = Session.Scenario;
            Widgets.BeginCard("Snapshot da ultima execucao");
            if (sc == null) { GUILayout.Label("ainda nao capturado (F10)", Theme.Dim); Widgets.EndCard(); return; }
            var p = sc.Problem;
            Widgets.Field("Cidade / semana", p.Name + " / " + sc.Week);
            Widgets.Field("Estacoes / formas", p.N + " / " + p.ShapeNames.Length);
            Widgets.Field("Pares origem -> forma", p.Demands.Length.ToString());
            Widgets.Field("Demanda prevista", string.Format("{0:N1} pass/dia", p.TotalDemand()),
                SpawnTable.Available ? Theme.Accent : Theme.Warn);
            if (!SpawnTable.Available) GUILayout.Label("tabela do jogo indisponivel: todos os pares com peso 1", Theme.Dim);
            Widgets.Field("Linhas (um trem cada)", p.MaxLines.ToString());
            Widgets.Field("Tuneis e pontes", p.CrossingBudget.ToString());
            if (Session.ProblemPath != null) GUILayout.Label("salvo em experiments/" + System.IO.Path.GetFileName(Session.ProblemPath), Theme.Dim);
            Widgets.EndCard();
        }

        private void DrawProgressCard()
        {
            var ga = Session.Ga;
            Widgets.BeginCard("Progresso");
            if (ga == null) { GUILayout.Label("rode o AG (F10)", Theme.Dim); Widgets.EndCard(); return; }
            var r = GUILayoutUtility.GetRect(100f, 20f, GUILayout.ExpandWidth(true));
            float prog = ga.Parameters.Generations > 0 ? ga.Generation / (float)ga.Parameters.Generations : 1f;
            Widgets.Bar(r, prog, Session.IsRunning ? Theme.Accent : Theme.Accent2,
                string.Format("geracao {0} / {1}", ga.Generation, ga.Parameters.Generations));
            GUILayout.Space(3);
            Widgets.Field("Melhor fitness", ga.Best != null ? ga.Best.Fitness.ToString("N4") : "-", Theme.Accent);
            Widgets.Field("Fitness inicial", ga.BestHistory.Count > 0 ? ga.InitialFitness.ToString("N4") : "-");
            if (Session.GreedyEval != null) Widgets.Field("Guloso (referencia)", Session.GreedyEval.Fitness.ToString("N4"));
            Widgets.Field("Tempo de AG", string.Format("{0:N2} s  ({1:N0} avaliacoes, {2} threads)", Session.ComputeSeconds, ga.Evaluations, ga.Threads));

            RefreshTextures();
            if (_chartTex != null)
            {
                var cr = GUILayoutUtility.GetRect(10f, ChartH, GUILayout.ExpandWidth(true));
                Theme.Blit(cr, _chartTex, Color.white);
                Theme.Frame(cr, Theme.Edge);
            }
            _logScale = Widgets.Toggle(_logScale, "escala logaritmica");
            GUILayout.Label("verde = melhor rede valida    laranja = media das redes validas", Theme.Dim);
            Widgets.EndCard();
        }

        // ------------------------------------------------------------------
        private void DrawParams()
        {
            var prm = Session.Parameters;
            bool running = Session.IsRunning;
            Widgets.BeginCard("Algoritmo genetico");
            GUI.enabled = !running;
            prm.PopulationSize = Widgets.SliderRowInt("Populacao", prm.PopulationSize, 10, 1000, Theme.Accent);
            prm.Generations = Widgets.SliderRowInt("Geracoes", prm.Generations, 10, 5000, Theme.Accent);
            prm.MutationRate = Widgets.SliderRow("Taxa de mutacao", (float)prm.MutationRate, 0f, 1f, "{0:P0}", Theme.Accent);
            prm.CrossoverRate = Widgets.SliderRow("Taxa de crossover", (float)prm.CrossoverRate, 0f, 1f, "{0:P0}", Theme.Accent);
            prm.Elitism = Widgets.SliderRowInt("Elitismo (individuos)", Mathf.Min(prm.Elitism, prm.PopulationSize / 2), 0, Mathf.Max(1, prm.PopulationSize / 2), Theme.Accent);
            prm.TournamentSize = Widgets.SliderRowInt("Torneio (k)", prm.TournamentSize, 2, 16, Theme.Accent);
            prm.Seed = Widgets.SliderRowInt("Semente", prm.Seed, 1, 9999, Theme.Accent);
            if (Widgets.Button("Sortear semente", Theme.Card, 24f)) prm.Seed = 1 + (int)(DateTime.Now.Ticks % 9999);
            GUILayout.Space(4);
            bool repair = Widgets.Toggle(prm.Constraint == ConstraintHandling.Repair, "reparar redes que estouram tuneis/pontes");
            prm.Constraint = repair ? ConstraintHandling.Repair : ConstraintHandling.Penalty;
            GUILayout.Label(repair
                ? "reparo: corta a linha no trecho sobre a agua ate caber no estoque; toda a populacao fica valida"
                : "penalidade: a rede fica na populacao com fitness 1000 + excesso de travessias", Theme.Dim);
            GUI.enabled = true;
            Widgets.EndCard();

            Widgets.BeginCard("Modelo e parada");
            Widgets.Field("Parada", "numero de geracoes (sem limite de tempo)");
            Widgets.Field("Restricoes", "linhas <= min(linhas, locomotivas); travessias <= estoque");
            var w = Session.Weights;
            Widgets.Field("Baldeacao", w.TransferCost.ToString("N2") + " diagonal do mapa");
            Widgets.Field("Peso do trilho", w.LengthWeight.ToString("N3") + " por diagonal");
            Widgets.Field("Penalidade sem caminho", w.UnservedPenalty.ToString("N1") + " x fracao da demanda");
            GUILayout.Label("F = custo medio / D + peso_trilho x comprimento / D + penalidade x demanda sem caminho", Theme.Dim);
            Widgets.EndCard();
        }

        // ------------------------------------------------------------------
        private void DrawResult()
        {
            var ga = Session.Ga;
            if (ga == null || Session.GreedyEval == null)
            {
                Widgets.BeginCard("Resultado");
                GUILayout.Label("Rode o AG (F10) primeiro.", Theme.Dim);
                Widgets.EndCard();
                return;
            }
            var a = Session.BestEval; // so existe depois que o AG termina
            var g = Session.GreedyEval;

            Widgets.BeginCard("AG x guloso (mesmo snapshot, recursos e fitness)");
            Compare("Fitness (menor = melhor)", a != null ? a.Fitness.ToString("N4") : "-", g.Fitness.ToString("N4"));
            Compare("  custo medio / D", a != null ? a.CostTerm.ToString("N4") : "-", g.CostTerm.ToString("N4"));
            Compare("  trilho", a != null ? a.LengthTerm.ToString("N4") : "-", g.LengthTerm.ToString("N4"));
            Compare("  penalidade", a != null ? a.PenaltyTerm.ToString("N4") : "-", g.PenaltyTerm.ToString("N4"));
            Compare("Custo medio do caminho", a != null ? a.MeanCost.ToString("N0") : "-", g.MeanCost.ToString("N0"));
            Compare("Pares sem caminho", a != null ? a.UnservedPairs.ToString() : "-", g.UnservedPairs.ToString());
            Compare("Estacoes fora da rede", a != null ? a.StationsOutside.ToString() : "-", g.StationsOutside.ToString());
            Compare("Comprimento do trilho", a != null ? a.TotalLength.ToString("N0") : "-", g.TotalLength.ToString("N0"));
            Compare("Travessias", a != null ? a.CrossingsUsed + " / " + Session.Scenario.Problem.CrossingBudget : "-",
                g.CrossingsUsed + " / " + Session.Scenario.Problem.CrossingBudget);
            Compare("Linhas usadas", a != null ? a.LinesUsed.ToString() : "-", g.LinesUsed.ToString());
            Widgets.EndCard();

            Widgets.BeginCard(_showGreedy ? "Rede do guloso" : "Melhor rede do AG");
            _showGreedy = Widgets.Toggle(_showGreedy, "mostrar a rede do guloso");
            var net = _showGreedy ? Session.Greedy : ga.Best;
            RefreshTextures();
            if (_netTex != null)
            {
                var r = GUILayoutUtility.GetRect(10f, NetH, GUILayout.ExpandWidth(true));
                Theme.Blit(r, _netTex, Color.white, ScaleMode.ScaleToFit);
                Theme.Frame(r, Theme.Edge);
            }
            GUILayout.Label("pontos vermelhos = estacoes fora de todas as linhas", Theme.Dim);
            if (net != null)
            {
                var pal = LinePalette() ?? Plot.LinePalette;
                int built = 0;
                for (int l = 0; l < net.Lines.Length; l++)
                {
                    if (net.Lines[l].Count < 2) continue;
                    Color col = pal[built % pal.Length];
                    built++;
                    GUILayout.BeginHorizontal();
                    var dot = GUILayoutUtility.GetRect(16f, 16f, GUILayout.Width(16f));
                    if (Event.current.type == EventType.Repaint) Theme.Station(dot.center, 11f, 3f, col, Color.white);
                    GUILayout.Label(string.Format("L{0} ({1} paradas): {2}", built, net.Lines[l].Count,
                        RouteText(Session.Scenario.Problem, net.Lines[l])), Theme.Mono);
                    GUILayout.EndHorizontal();
                }
            }
            Widgets.EndCard();
        }

        private void Compare(string label, string ga, string greedy)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, Theme.Dim, GUILayout.Width(200f));
            GUILayout.Label(ga, Theme.Mono, GUILayout.Width(120f));
            GUILayout.Label(greedy, Theme.Mono);
            GUILayout.EndHorizontal();
        }

        private static string RouteText(Problem p, List<int> line)
        {
            var sb = new StringBuilder();
            for (int k = 0; k < line.Count; k++)
            {
                if (k > 0) sb.Append(" > ");
                string shape = p.ShapeNames[p.Shape[line[k]]];
                sb.Append(shape.Length > 4 ? shape.Substring(0, 4).ToLowerInvariant() : shape.ToLowerInvariant()).Append('#').Append(line[k]);
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        private void DrawLog()
        {
            Widgets.BeginCard("Atalhos");
            Widgets.Field("F8", "abre/fecha este painel");
            Widgets.Field("F9", "pausa/retoma o jogo");
            Widgets.Field("F10", "captura o snapshot e roda o AG");
            Widgets.Field("F11", "aplica a melhor solucao");
            Widgets.EndCard();

            Widgets.BeginCard("Log do mod");
            var lines = Log.Recent();
            for (int i = lines.Length - 1; i >= Mathf.Max(0, lines.Length - 60); i--) GUILayout.Label(lines[i], Theme.Mono);
            if (lines.Length == 0) GUILayout.Label("(vazio)", Theme.Dim);
            Widgets.EndCard();
        }

        // ==================================================================
        private void RefreshTextures()
        {
            if (Time.unscaledTime - _lastRedraw < 0.20f && _chartTex != null) return;
            _lastRedraw = Time.unscaledTime;
            if (_chartTex == null) _chartTex = Plot.NewTexture(ChartW, ChartH);
            if (_netTex == null) _netTex = Plot.NewTexture(NetW, NetH);
            var ga = Session.Ga;
            if (ga == null) return;
            Plot.DrawConvergence(_chartTex, ga.BestHistory, ga.MeanHistory, _logScale);
            Plot.DrawNetwork(_netTex, Session.Scenario.Problem, _showGreedy ? Session.Greedy : ga.Best, LinePalette());
        }

        /// <summary>Cores das linhas da cidade do snapshot (as que o jogo vai usar ao aplicar).</summary>
        private Color32[] LinePalette()
        {
            if (_palette == null || _paletteCity != Session.Scenario.City)
            {
                _paletteCity = Session.Scenario.City;
                _palette = Plot.CityPalette(_paletteCity);
            }
            return _palette;
        }

        private Color32[] _palette;
        private City _paletteCity;

        private void DrawErrorState()
        {
            GUILayout.BeginArea(new Rect(14f, 14f, _rect.width - 28f, _rect.height - 28f));
            GUILayout.Label("A UI estourou", Theme.Title);
            GUILayout.Label(_drawError.Length > 900 ? _drawError.Substring(0, 900) + "..." : _drawError, Theme.Dim);
            if (Widgets.Button("Tentar de novo", Theme.Accent2)) _drawError = null;
            GUILayout.EndArea();
            GUI.DragWindow(new Rect(0f, 0f, _rect.width, 30f));
        }

        private void DrawResizeGrip()
        {
            var grip = new Rect(_rect.width - 18f, _rect.height - 18f, 16f, 16f);
            var e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && grip.Contains(e.mousePosition))
            {
                _resizing = true;
                _resizeGrab = new Vector2(_rect.width - e.mousePosition.x, _rect.height - e.mousePosition.y);
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && _resizing)
            {
                _rect.width = Mathf.Clamp(e.mousePosition.x + _resizeGrab.x, 420f, Screen.width - 40f);
                _rect.height = Mathf.Clamp(e.mousePosition.y + _resizeGrab.y, 320f, Screen.height - 40f);
                e.Use();
            }
            else if (e.type == EventType.MouseUp && _resizing) { _resizing = false; e.Use(); }

            if (e.type == EventType.Repaint)
                for (int i = 0; i < 3; i++)
                    Theme.Circle(new Rect(grip.x + 3f + i * 4f, grip.yMax - 6f - i * 4f, 3.5f, 3.5f), Theme.TextDim);
        }

        private static string Header(Game game)
        {
            try
            {
                return string.Format("{0}  -  semana {1}  -  score {2}  -  {3}",
                    game.Mode, game.Week, game.Score, game.IsPaused ? "PAUSADO" : "rodando");
            }
            catch (Exception) { return "partida ativa"; }
        }

        private static bool SafeIsPaused(Game g) { try { return g.IsPaused; } catch (Exception) { return false; } }
        private static void SafeSetLocked(Game g, bool v) { try { g.IsLocked = v; } catch (Exception) { } }

        public void Dispose()
        {
            StationFreeze.Release();
            var game = GameHook.Current;
            if (_lockedByUs && game != null) SafeSetLocked(game, false);
            if (_chartTex != null) UnityEngine.Object.Destroy(_chartTex);
            if (_netTex != null) UnityEngine.Object.Destroy(_netTex);
            _search.Dispose();
        }
    }
}
