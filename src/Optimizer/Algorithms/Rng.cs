namespace MiniMetroGA.Optimizer.Algorithms
{
    /// <summary>
    /// Gerador SplitMix64. Proprio, e nao System.Random, para que a mesma semente
    /// produza a mesma sequencia dentro do jogo (Mono) e no Bench (.NET 8).
    /// </summary>
    public sealed class Rng
    {
        private ulong _state;

        public Rng(int seed)
        {
            // Embaralha a semente: com estado = semente * passo, sementes vizinhas
            // dariam a mesma sequencia deslocada de uma posicao.
            _state = Mix((ulong)(uint)seed ^ 0x632BE59BD9B4E019UL);
        }

        public ulong Next()
        {
            _state += 0x9E3779B97F4A7C15UL;
            return Mix(_state);
        }

        private static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>Inteiro em [0, n).</summary>
        public int Int(int n) { return n <= 1 ? 0 : (int)(Next() % (ulong)n); }

        /// <summary>Real em [0, 1).</summary>
        public double Double() { return (Next() >> 11) * (1.0 / 9007199254740992.0); }

        public bool Chance(double p) { return Double() < p; }
    }
}
