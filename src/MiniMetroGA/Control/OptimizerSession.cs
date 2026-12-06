namespace MiniMetroGA.Control
{
    using System;
    using MiniMetroGA.Integration;
    using MiniMetroGA.Optimizer.Algorithms;
    using MiniMetroGA.Optimizer.Model;
    using UnityEngine;

    public enum SessionState { Idle, Running, Done, Failed }

    /// <summary>
    /// Orquestra uma execucao: capturar o snapshot (com o mapa congelado),
    /// rodar o guloso e o AG, registrar o experimento e aplicar a solucao.
    /// O AG roda na main thread em fatias de poucos milissegundos por frame.
    /// </summary>
    public sealed class OptimizerSession
    {
        /// <summary>Parametros da proxima execucao (a UI mexe aqui).</summary>
        // padrao do painel: a configuracao ajustada do artigo (Tabela VII); o Bench mantem a base
        public readonly GaParameters Parameters = new GaParameters
        {
            PopulationSize = 500, Generations = 2000, Elitism = 5, TournamentSize = 2, MutationRate = 0.8,
        };
        public readonly FitnessWeights Weights = new FitnessWeights();

        /// <summary>Tempo de AG por frame, em segundos.</summary>
        public float SliceSeconds = 0.025f;

        public SessionState State { get; private set; }
        public GameScenario Scenario { get; private set; }
        public GeneticAlgorithm Ga { get; private set; }
        public Network Greedy { get; private set; }
        public Evaluation GreedyEval { get; private set; }
        public Evaluation BestEval { get; private set; }
        public float ComputeSeconds { get; private set; }
        public string ProblemPath { get; private set; }
        public string Error { get; private set; }

        public bool IsRunning { get { return State == SessionState.Running; } }
        public bool HasSolution { get { return Ga != null && Ga.Best != null && !IsRunning; } }

        // ---- estudo do upgrade da semana ----
        public UpgradeStudy Study { get; private set; }
        public Problem StudyProblem { get; private set; }
        public int StudySeeds = 3;
        public bool StudyRunning { get { return Study != null && !Study.Done; } }

        /// <summary>Pausa, congela o mapa e captura. Null + mensagem se o cenario nao serve.</summary>
        private static GameScenario Capture(Game game, out string error)
        {
            game.IsPaused = true;
            StationFreeze.Freeze(game);
            var sc = SnapshotReader.Capture(game);
            error = sc.Problem.Validate();
            if (error == null) return sc;
            error = "Cenario rejeitado: " + error + ".";
            return null;
        }

        /// <summary>
        /// Roda o AG uma vez por opcao de upgrade (vagao/baldeacao, linha,
        /// tunel/ponte), sobre um snapshot novo, e recomenda a de melhor fitness.
        /// </summary>
        public string StartUpgradeStudy(Game game)
        {
            if (IsRunning || StudyRunning) return "Ja ha uma execucao em andamento.";
            try
            {
                string error;
                var sc = Capture(game, out error);
                if (sc == null) return error;
                StudyProblem = sc.Problem;
                Study = new UpgradeStudy(sc.Problem, Parameters, Weights, UpgradeStudy.All, StudySeeds);
                return string.Format("Comparando upgrades: {0} opcoes x {1} sementes.", Study.Options.Length, StudySeeds);
            }
            catch (Exception e)
            {
                Fail(e);
                return "Falha ao capturar o snapshot (ver log).";
            }
        }

        /// <summary>Captura o snapshot atual e comeca o AG. Devolve a mensagem para a UI.</summary>
        public string Start(Game game)
        {
            if (IsRunning || StudyRunning) return "Ja ha uma execucao em andamento.";
            try
            {
                string error;
                var sc = Capture(game, out error);
                if (sc == null) return error;

                Scenario = sc;
                ProblemPath = ExperimentLog.SaveProblem(sc.Problem, sc.CapturedAt);
                Greedy = GreedyBuilder.Build(sc.Problem);
                GreedyEval = new Evaluator(sc.Problem, Weights).Evaluate(Greedy);
                Ga = new GeneticAlgorithm(sc.Problem, Parameters, Weights);
                Ga.EnableTrace(); // aba Busca; so observa, a rede final nao muda
                BestEval = null;
                ComputeSeconds = 0f;
                Error = null;
                State = SessionState.Running;

                var p = sc.Problem;
                Log.Info(string.Format("Snapshot {0}: {1} estacoes, {2} pares, {3} linhas, {4} travessias, {5:N1} pass/dia. Semente {6}, restricao {7}.",
                    p.Name, p.N, p.Demands.Length, p.MaxLines, p.CrossingBudget, p.TotalDemand(), Parameters.Seed, Parameters.Constraint));
                return string.Format("AG rodando: {0} estacoes, {1} linhas, semente {2}.", p.N, p.MaxLines, Parameters.Seed);
            }
            catch (Exception e)
            {
                Fail(e);
                return "Falha ao capturar o snapshot (ver log).";
            }
        }

        /// <summary>Chamado todo frame: roda geracoes ate gastar a fatia.</summary>
        public void Tick()
        {
            if (StudyRunning)
            {
                try
                {
                    float s0 = Time.realtimeSinceStartup;
                    do Study.Step();
                    while (!Study.Done && Time.realtimeSinceStartup - s0 < SliceSeconds);
                    if (Study.Done) LogStudy();
                }
                catch (Exception e) { Study = null; Fail(e); }
            }
            if (!IsRunning) return;
            try
            {
                float t0 = Time.realtimeSinceStartup;
                do Ga.Step();
                while (!Ga.Done && Time.realtimeSinceStartup - t0 < SliceSeconds);
                ComputeSeconds += Time.realtimeSinceStartup - t0;
                if (Ga.Done) Finish(false);
            }
            catch (Exception e) { Fail(e); }
        }

        /// <summary>Interrompe e fica com o melhor ate aqui.</summary>
        public void Stop()
        {
            if (IsRunning) Finish(true);
        }

        public NetworkApplier.Result Apply()
        {
            if (!HasSolution) return new NetworkApplier.Result { Message = "Nada para aplicar: rode o AG antes." };
            var res = NetworkApplier.Apply(Scenario, Ga.Best, BestEval != null ? BestEval.CrossingsUsed : -1);
            Log.Info(res.Message);
            return res;
        }

        private void Finish(bool interrupted)
        {
            State = SessionState.Done;
            BestEval = Ga.Best != null ? Ga.Evaluator.Evaluate(Ga.Best) : null;
            ExperimentLog.AppendRun(this, interrupted);
            if (BestEval == null) Log.Warn("AG terminou sem rede valida.");
            else Log.Info(string.Format("AG {0} em {1:N2} s ({2} geracoes): F {3:N4} (inicial {4:N4}, guloso {5:N4}), {6} pares sem caminho. {7}",
                interrupted ? "interrompido" : "concluido", ComputeSeconds, Ga.Generation, BestEval.Fitness,
                Ga.InitialFitness, GreedyEval.Fitness, BestEval.UnservedPairs, Ga.Best.Describe()));
        }

        private void LogStudy()
        {
            var sb = new System.Text.StringBuilder("Upgrade da semana:");
            for (int i = 0; i < Study.Options.Length; i++)
                sb.Append(' ').Append(UpgradeStudy.Name(Study.Options[i])).Append(" F ").Append(Study.FitnessOf(i).ToString("N4")).Append(';');
            sb.Append(" recomendado: ").Append(UpgradeStudy.Name(Study.Options[Study.Recommended()]));
            Log.Info(sb.ToString());
        }

        private void Fail(Exception e)
        {
            State = SessionState.Failed;
            Error = e.Message;
            Log.Error("OptimizerSession: " + e);
        }
    }
}
