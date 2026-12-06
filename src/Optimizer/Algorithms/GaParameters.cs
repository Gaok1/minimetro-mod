namespace MiniMetroGA.Optimizer.Algorithms
{
    /// <summary>Como o AG trata redes que usam mais tuneis/pontes do que o estoque.</summary>
    public enum ConstraintHandling
    {
        /// <summary>Pena de morte graduada: fitness 1000 + excesso; a rede fica na populacao.</summary>
        Penalty,

        /// <summary>Reparo: corta a linha nos trechos sobre a agua ate caber no estoque.</summary>
        Repair,
    }

    /// <summary>
    /// Parametros do AG. Os quatro primeiros sao expostos na UI e no Bench; os
    /// demais ficam fixos em todos os experimentos.
    /// </summary>
    public sealed class GaParameters
    {
        // ---- expostos ----
        public int PopulationSize = 80;
        public int Generations = 300;
        public double MutationRate = 0.30;
        public int Seed = 1;

        /// <summary>Tratamento da restricao de travessias (fator de comparacao dos experimentos).</summary>
        public ConstraintHandling Constraint = ConstraintHandling.Repair;

        // ---- fixos ----
        public int Elitism = 2;
        public int TournamentSize = 3;
        public double CrossoverRate = 0.80;

        /// <summary>Teto de estacoes por linha (0 = numero de estacoes do mapa).</summary>
        public int MaxStationsPerLine = 0;

        public GaParameters Clone() { return (GaParameters)MemberwiseClone(); }
    }
}
