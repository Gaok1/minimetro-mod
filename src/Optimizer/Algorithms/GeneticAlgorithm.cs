namespace MiniMetroGA.Optimizer.Algorithms
{
    using System;
    using System.Collections.Generic;
    using MiniMetroGA.Optimizer.Model;

    /// <summary>
    /// Algoritmo genetico geracional:
    ///
    ///   1. populacao inicial aleatoria (geracao 0);
    ///   2. a cada geracao: elitismo, selecao por torneio, crossover de linhas
    ///      e mutacao de rotas; com <see cref="ConstraintHandling.Repair"/>, todo
    ///      filho que estoura as travessias e reparado antes de ser avaliado;
    ///   3. para depois de um numero fixo de geracoes (sem parada por tempo,
    ///      para que a execucao se repita com a mesma semente).
    ///
    /// <see cref="Step"/> roda uma geracao, para o jogo poder fatiar a execucao
    /// entre frames; <see cref="Run"/> roda tudo de uma vez (Bench).
    /// </summary>
    public sealed class GeneticAlgorithm
    {
        public readonly GaParameters Parameters;
        public readonly Evaluator Evaluator;

        // um avaliador por thread ([0] = Evaluator); a avaliacao de cada geracao e repartida entre eles
        private readonly Evaluator[] _evals;
        private readonly List<Network> _toScore = new List<Network>();

        /// <summary>Avaliacoes feitas, somando todas as threads.</summary>
        public long Evaluations
        {
            get { long s = 0; foreach (var e in _evals) s += e.Evaluations; return s; }
        }

        /// <summary>Threads usadas na avaliacao.</summary>
        public int Threads { get { return _evals.Length; } }

        private readonly Rng _rng;
        private readonly Operators _ops;
        private List<Network> _population;

        /// <summary>Geracoes concluidas (0 = so a populacao inicial).</summary>
        public int Generation { get; private set; }
        public bool Done { get { return _population != null && Generation >= Parameters.Generations; } }

        /// <summary>Melhor rede valida encontrada ate agora (null se nenhuma).</summary>
        public Network Best { get; private set; }

        /// <summary>Melhor fitness da populacao inicial.</summary>
        public double InitialFitness { get; private set; }

        /// <summary>Melhor fitness e media da populacao (redes validas) por geracao.</summary>
        public readonly List<double> BestHistory = new List<double>();
        public readonly List<double> MeanHistory = new List<double>();

        /// <summary>Observacao da populacao para a UI; null ate <see cref="EnableTrace"/>.</summary>
        public SearchTrace Trace { get; private set; }

        // por filho avaliado na geracao: fitness de referencia do(s) pai(s) e se veio de crossover
        private readonly List<double> _parentFit = new List<double>();
        private readonly List<bool> _fromCx = new List<bool>();

        /// <summary>
        /// Liga o <see cref="SearchTrace"/> (chamar antes do primeiro Step). So
        /// observa: nao consome numeros aleatorios, entao a semente da a mesma rede.
        /// </summary>
        public SearchTrace EnableTrace()
        {
            if (Trace == null) Trace = new SearchTrace(Evaluator.Problem.N);
            return Trace;
        }

        public GeneticAlgorithm(Problem problem, GaParameters parameters, FitnessWeights weights = null)
        {
            Parameters = parameters.Clone();
            Parameters.PopulationSize = Math.Max(2, Parameters.PopulationSize);
            Parameters.Elitism = Math.Max(0, Math.Min(Parameters.Elitism, Parameters.PopulationSize - 1));
            Evaluator = new Evaluator(problem, weights);
            _evals = new Evaluator[ParallelEval.Resolve(Parameters.Threads)];
            _evals[0] = Evaluator;
            for (int i = 1; i < _evals.Length; i++) _evals[i] = new Evaluator(problem, weights);
            _rng = new Rng(Parameters.Seed);
            _ops = new Operators(problem, _rng, Parameters.MaxStationsPerLine);
        }

        public Network Run()
        {
            while (!Done) Step();
            return Best;
        }

        /// <summary>Executa uma geracao (a primeira chamada cria a populacao inicial).</summary>
        public void Step()
        {
            if (_population == null) { Initialize(); return; }
            if (Done) return;

            var next = new List<Network>(Parameters.PopulationSize);
            foreach (var elite in Elites()) next.Add(elite.Clone());
            _toScore.Clear();
            _parentFit.Clear();
            _fromCx.Clear();

            while (next.Count < Parameters.PopulationSize)
            {
                var a = Tournament();
                double parentFit = a.Fitness;
                Network child;
                bool changed = false, cx = false;
                if (_rng.Chance(Parameters.CrossoverRate))
                {
                    var b = Tournament();
                    if (b.Fitness < parentFit) parentFit = b.Fitness;
                    child = _ops.Crossover(a, b);
                    changed = cx = true;
                }
                else child = a.Clone();

                if (_rng.Chance(Parameters.MutationRate)) changed |= _ops.Mutate(child);
                if (changed && Parameters.Constraint == ConstraintHandling.Repair) _ops.RepairCrossings(child);
                if (changed)
                {
                    _toScore.Add(child); // avaliados juntos, em paralelo, abaixo
                    _parentFit.Add(parentFit);
                    _fromCx.Add(cx);
                }
                next.Add(child);
            }
            ParallelEval.ScoreAll(_toScore, _evals);

            _population = next;
            Generation++;
            Record();
        }

        /// <summary>Filhos melhores que o pai, por operador (crossover com ou sem mutacao; so mutacao).</summary>
        private void CountSuccess(out int cxBetter, out int cxTotal, out int mutBetter, out int mutTotal)
        {
            cxBetter = cxTotal = mutBetter = mutTotal = 0;
            for (int i = 0; i < _toScore.Count; i++)
            {
                bool better = _toScore[i].Fitness < _parentFit[i];
                if (_fromCx[i]) { cxTotal++; if (better) cxBetter++; }
                else { mutTotal++; if (better) mutBetter++; }
            }
        }

        private void Initialize()
        {
            _population = new List<Network>(Parameters.PopulationSize);
            for (int i = 0; i < Parameters.PopulationSize; i++)
            {
                var net = _ops.RandomNetwork();
                if (Parameters.Constraint == ConstraintHandling.Repair) _ops.RepairCrossings(net);
                _population.Add(net);
            }
            ParallelEval.ScoreAll(_population, _evals);
            Generation = 0;
            Record();
            InitialFitness = BestHistory[0];
        }

        /// <summary>Torneio: o melhor de k individuos sorteados.</summary>
        private Network Tournament()
        {
            Network best = null;
            for (int i = 0; i < Parameters.TournamentSize; i++)
            {
                var c = _population[_rng.Int(_population.Count)];
                if (best == null || c.Fitness < best.Fitness) best = c;
            }
            return best;
        }

        /// <summary>Os E melhores da populacao (empate: o de menor indice).</summary>
        private List<Network> Elites()
        {
            var taken = new bool[_population.Count];
            var elites = new List<Network>(Parameters.Elitism);
            for (int e = 0; e < Parameters.Elitism; e++)
            {
                int best = -1;
                for (int i = 0; i < _population.Count; i++)
                    if (!taken[i] && (best < 0 || _population[i].Fitness < _population[best].Fitness)) best = i;
                taken[best] = true;
                elites.Add(_population[best]);
            }
            return elites;
        }

        private void Record()
        {
            double sum = 0;
            int valid = 0;
            Network genBest = null;
            for (int i = 0; i < _population.Count; i++)
            {
                var n = _population[i];
                if (genBest == null || n.Fitness < genBest.Fitness) genBest = n;
                if (n.Fitness < Evaluator.Weights.InfeasibleBase) { sum += n.Fitness; valid++; }
            }
            if (genBest.Fitness < Evaluator.Weights.InfeasibleBase && (Best == null || genBest.Fitness < Best.Fitness))
                Best = genBest.Clone();
            BestHistory.Add(Best != null ? Best.Fitness : genBest.Fitness);
            MeanHistory.Add(valid > 0 ? sum / valid : genBest.Fitness);

            if (Trace != null)
            {
                int cxB = 0, cxT = 0, mB = 0, mT = 0;
                if (Generation > 0) CountSuccess(out cxB, out cxT, out mB, out mT);
                Trace.Observe(_population, Evaluator.Weights.InfeasibleBase, Best, cxB, cxT, mB, mT);
            }
        }
    }
}
