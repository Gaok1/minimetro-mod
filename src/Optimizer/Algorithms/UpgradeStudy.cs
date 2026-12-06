namespace MiniMetroGA.Optimizer.Algorithms
{
    using System.Collections.Generic;
    using MiniMetroGA.Optimizer.Model;

    /// <summary>
    /// Escolha do upgrade da semana. O jogo da sempre +1 locomotiva e o jogador
    /// escolhe mais um item. Vagao e baldeacao nao mudam o modelo estatico (que
    /// nao tem capacidade), entao valem como a linha de base: so a locomotiva.
    /// </summary>
    public enum Upgrade { CarriageOrInterchange, Line, Crossing }

    /// <summary>
    /// Qual upgrade rende mais? Para cada opcao, soma os recursos ao estoque e roda
    /// o mesmo AG (mesmos parametros, mesmo snapshot, mesmas sementes) com
    /// <see cref="SeedsPerOption"/> sementes; vale o melhor fitness obtido.
    /// Vagao/baldeacao e a linha de base.
    /// </summary>
    public sealed class UpgradeStudy
    {
        public readonly Upgrade[] Options;
        public readonly int SeedsPerOption;
        private readonly GeneticAlgorithm[] _runs; // [opcao * sementes + s]
        private int _current;

        public UpgradeStudy(Problem p, GaParameters prm, FitnessWeights weights, Upgrade[] options, int seedsPerOption)
        {
            var valid = new List<Upgrade>();
            foreach (var u in options)
                if (u != Upgrade.Line || p.Lines < p.LineLimit) valid.Add(u); // linha alem do teto nao existe
            Options = valid.ToArray();
            SeedsPerOption = seedsPerOption < 1 ? 1 : seedsPerOption;
            _runs = new GeneticAlgorithm[Options.Length * SeedsPerOption];
            for (int i = 0; i < Options.Length; i++)
                for (int s = 0; s < SeedsPerOption; s++)
                {
                    var ps = prm.Clone();
                    ps.Seed = prm.Seed + s;
                    _runs[i * SeedsPerOption + s] = new GeneticAlgorithm(With(p, Options[i]), ps, weights);
                }
        }

        public static Problem With(Problem p, Upgrade u)
        {
            switch (u)
            {
                // toda opcao inclui a locomotiva da semana
                case Upgrade.Line: return p.WithResources(p.Lines + 1, p.Locomotives + 1, p.CrossingBudget);
                case Upgrade.Crossing: return p.WithResources(p.Lines, p.Locomotives + 1, p.CrossingBudget + 1);
                default: return p.WithResources(p.Lines, p.Locomotives + 1, p.CrossingBudget);
            }
        }

        public bool Done { get { return _current >= _runs.Length; } }

        /// <summary>Fracao concluida, para a barra de progresso.</summary>
        public float Progress
        {
            get
            {
                if (Done) return 1f;
                var r = _runs[_current];
                float inRun = r.Parameters.Generations > 0 ? r.Generation / (float)r.Parameters.Generations : 1f;
                return (_current + inRun) / _runs.Length;
            }
        }

        /// <summary>Opcao que esta rodando agora.</summary>
        public int CurrentOption { get { return Done ? Options.Length - 1 : _current / SeedsPerOption; } }

        /// <summary>Uma geracao do AG corrente.</summary>
        public void Step()
        {
            if (Done) return;
            _runs[_current].Step();
            if (_runs[_current].Done) _current++;
        }

        public void Run() { while (!Done) Step(); }

        /// <summary>Melhor fitness entre as sementes ja concluidas da opcao i.</summary>
        public double FitnessOf(int i)
        {
            double best = double.PositiveInfinity;
            for (int s = 0; s < SeedsPerOption; s++)
            {
                var r = _runs[i * SeedsPerOption + s];
                if (r.Done && r.Best != null && r.Best.Fitness < best) best = r.Best.Fitness;
            }
            return best;
        }

        /// <summary>Melhor rede encontrada para a opcao i.</summary>
        public Network BestOf(int i)
        {
            Network best = null;
            for (int s = 0; s < SeedsPerOption; s++)
            {
                var r = _runs[i * SeedsPerOption + s];
                if (r.Best != null && (best == null || r.Best.Fitness < best.Fitness)) best = r.Best;
            }
            return best;
        }

        /// <summary>
        /// Opcao de menor fitness. Empate fica com a primeira da lista
        /// (vagao/baldeacao): linha ou tunel so ganham se melhorarem a rede.
        /// </summary>
        public int Recommended()
        {
            int best = 0;
            for (int i = 1; i < Options.Length; i++)
                if (FitnessOf(i) < FitnessOf(best) - 1e-9) best = i;
            return best;
        }

        public static readonly Upgrade[] All = { Upgrade.CarriageOrInterchange, Upgrade.Line, Upgrade.Crossing };

        public static string Name(Upgrade u)
        {
            switch (u)
            {
                case Upgrade.Line: return "linha";
                case Upgrade.Crossing: return "tunel/ponte";
                default: return "vagao/baldeacao";
            }
        }
    }
}
