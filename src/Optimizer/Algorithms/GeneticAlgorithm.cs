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

        public GeneticAlgorithm(Problem problem, GaParameters parameters, FitnessWeights weights = null)
        {
            Parameters = parameters.Clone();
            Parameters.PopulationSize = Math.Max(2, Parameters.PopulationSize);
            Parameters.Elitism = Math.Max(0, Math.Min(Parameters.Elitism, Parameters.PopulationSize - 1));
            Evaluator = new Evaluator(problem, weights);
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

            while (next.Count < Parameters.PopulationSize)
            {
                var a = Tournament();
                Network child;
                bool changed = false;
                if (_rng.Chance(Parameters.CrossoverRate))
                {
                    child = _ops.Crossover(a, Tournament());
                    changed = true;
                }
                else child = a.Clone();

                if (_rng.Chance(Parameters.MutationRate)) changed |= _ops.Mutate(child);
                if (changed && Parameters.Constraint == ConstraintHandling.Repair) _ops.RepairCrossings(child);
                if (changed) Evaluator.Score(child);
                next.Add(child);
            }

            _population = next;
            Generation++;
            Record();
        }

        private void Initialize()
        {
            _population = new List<Network>(Parameters.PopulationSize);
            for (int i = 0; i < Parameters.PopulationSize; i++)
            {
                var net = _ops.RandomNetwork();
                if (Parameters.Constraint == ConstraintHandling.Repair) _ops.RepairCrossings(net);
                Evaluator.Score(net);
                _population.Add(net);
            }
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
        }
    }
}
