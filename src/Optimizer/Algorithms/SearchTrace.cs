namespace MiniMetroGA.Optimizer.Algorithms
{
    using System;
    using System.Collections.Generic;
    using MiniMetroGA.Optimizer.Model;

    /// <summary>
    /// O que a populacao do AG esta fazendo, geracao a geracao, para a UI
    /// mostrar a busca (e nao so o melhor individuo):
    ///
    ///   - <see cref="EdgeShare"/>: fracao da populacao atual que usa cada trecho
    ///     entre duas estacoes (o mapa de calor);
    ///   - <see cref="Quantiles"/>: a distribuicao do fitness das redes validas
    ///     em cada geracao, resumida em ate <see cref="MaxQuantiles"/> pontos
    ///     (a nuvem por geracao: guardar todos seria populacao x geracoes floats);
    ///   - <see cref="Diversity"/>: fracao media de trechos que dois individuos
    ///     sorteados nao tem em comum (0 = populacao clonada, 1 = disjunta);
    ///   - <see cref="CrossoverSuccess"/> e <see cref="MutationSuccess"/>: fracao
    ///     dos filhos avaliados que ficaram melhores que o pai (o melhor dos dois,
    ///     no crossover). NaN na geracao sem filhos daquele tipo.
    ///
    /// Tudo e O(populacao x trechos) por geracao, nada perto do custo da
    /// avaliacao. Desligado por padrao (<see cref="GeneticAlgorithm.EnableTrace"/>):
    /// o Bench nao paga nada e o resultado do AG nao muda com ele ligado.
    /// </summary>
    public sealed class SearchTrace
    {
        public const int MaxQuantiles = 64;

        public readonly int N;

        // contagem por trecho i<j em i*N+j; o carimbo evita contar duas vezes o
        // mesmo trecho numa rede (duas linhas podem passar pelo mesmo par)
        private readonly int[] _count;
        private readonly int[] _stamp;
        private int _stampId;
        private int _population;
        private double[] _sorted = new double[0];

        /// <summary>
        /// Mapa de calor de uma geracao, esparso: so os trechos que alguem usa
        /// (indice i*N+j com i&lt;j e a fracao da populacao). E o que permite
        /// reproduzir a busca depois: um AG de 300 geracoes acaba em 0,1 s.
        /// </summary>
        public sealed class EdgeFrame
        {
            public int Generation;
            public int[] Index;
            public float[] Share;
        }

        /// <summary>Teto de quadros guardados; passou, descarta um sim um nao e dobra o passo.</summary>
        public const int MaxFrames = 1024;

        public readonly List<EdgeFrame> Frames = new List<EdgeFrame>();

        /// <summary>De quantas em quantas geracoes um quadro e guardado.</summary>
        public int FrameStride { get; private set; }

        // melhor rede valida a partir de cada geracao (o AG troca o objeto ao
        // melhorar, nunca o altera, entao guardar a referencia basta)
        private readonly List<int> _bestGen = new List<int>();
        private readonly List<Network> _bestNet = new List<Network>();

        public readonly List<float[]> Quantiles = new List<float[]>();
        public readonly List<float> Diversity = new List<float>();
        public readonly List<float> CrossoverSuccess = new List<float>();
        public readonly List<float> MutationSuccess = new List<float>();

        /// <summary>Redes validas na ultima geracao observada.</summary>
        public int ValidCount { get; private set; }

        /// <summary>Trechos distintos que aparecem em alguma rede da populacao atual.</summary>
        public int DistinctEdges { get; private set; }

        /// <summary>Muda a cada geracao observada (a UI redesenha so quando muda).</summary>
        public int Version { get; private set; }

        public SearchTrace(int stationCount)
        {
            N = Math.Max(1, stationCount);
            _count = new int[N * N];
            _stamp = new int[N * N];
            FrameStride = 1;
        }

        /// <summary>A melhor rede valida conhecida ao fim da geracao <paramref name="generation"/> (null se nenhuma).</summary>
        public Network BestAt(int generation)
        {
            Network found = null;
            for (int i = 0; i < _bestGen.Count && _bestGen[i] <= generation; i++) found = _bestNet[i];
            return found;
        }

        /// <summary>O quadro guardado mais proximo de <paramref name="generation"/> sem passar dela.</summary>
        public EdgeFrame FrameAt(int generation)
        {
            EdgeFrame found = Frames.Count > 0 ? Frames[0] : null;
            for (int i = 0; i < Frames.Count && Frames[i].Generation <= generation; i++) found = Frames[i];
            return found;
        }

        private EdgeFrame MakeFrame(int generation)
        {
            int k = 0;
            for (int i = 0; i < _count.Length; i++) if (_count[i] > 0) k++;
            var f = new EdgeFrame { Generation = generation, Index = new int[k], Share = new float[k] };
            float inv = _population > 0 ? 1f / _population : 0f;
            k = 0;
            for (int i = 0; i < _count.Length; i++)
            {
                if (_count[i] == 0) continue;
                f.Index[k] = i;
                f.Share[k] = _count[i] * inv;
                k++;
            }
            return f;
        }

        private void StoreFrame(int generation)
        {
            if (generation % FrameStride != 0) return;
            Frames.Add(MakeFrame(generation));
            if (Frames.Count <= MaxFrames) return;
            int stride = FrameStride * 2;
            Frames.RemoveAll(f => f.Generation % stride != 0);
            FrameStride = stride;
        }

        /// <summary>A geracao atual como quadro (inclui a que caiu fora do passo).</summary>
        public EdgeFrame LiveFrame()
        {
            int gen = Quantiles.Count - 1;
            if (Frames.Count > 0 && Frames[Frames.Count - 1].Generation == gen) return Frames[Frames.Count - 1];
            if (_liveFrame == null || _liveFrame.Generation != gen) _liveFrame = MakeFrame(gen);
            return _liveFrame;
        }

        private EdgeFrame _liveFrame;

        /// <summary>Fracao da populacao atual que usa o trecho a-b (ordem indiferente).</summary>
        public float EdgeShare(int a, int b)
        {
            if (_population == 0 || a == b) return 0f;
            int lo = Math.Min(a, b), hi = Math.Max(a, b);
            return _count[lo * N + hi] / (float)_population;
        }

        internal void Observe(List<Network> population, double infeasibleBase, Network best,
                              int cxBetter, int cxTotal, int mutBetter, int mutTotal)
        {
            int gen = Quantiles.Count;
            if (best != null && (_bestNet.Count == 0 || !ReferenceEquals(_bestNet[_bestNet.Count - 1], best)))
            {
                _bestGen.Add(gen);
                _bestNet.Add(best);
            }
            CountEdges(population);
            StoreFrame(gen);
            Quantiles.Add(FitnessQuantiles(population, infeasibleBase));
            Diversity.Add(ComputeDiversity());
            CrossoverSuccess.Add(cxTotal > 0 ? cxBetter / (float)cxTotal : float.NaN);
            MutationSuccess.Add(mutTotal > 0 ? mutBetter / (float)mutTotal : float.NaN);
            Version++;
        }

        private void CountEdges(List<Network> population)
        {
            Array.Clear(_count, 0, _count.Length);
            _population = population.Count;
            for (int p = 0; p < population.Count; p++)
            {
                if (++_stampId == int.MaxValue) { Array.Clear(_stamp, 0, _stamp.Length); _stampId = 1; }
                var lines = population[p].Lines;
                for (int l = 0; l < lines.Length; l++)
                {
                    var route = lines[l];
                    for (int k = 0; k + 1 < route.Count; k++)
                    {
                        int a = route[k], b = route[k + 1];
                        if (a == b || a < 0 || b < 0 || a >= N || b >= N) continue;
                        int idx = a < b ? a * N + b : b * N + a;
                        if (_stamp[idx] == _stampId) continue;
                        _stamp[idx] = _stampId;
                        _count[idx]++;
                    }
                }
            }
        }

        /// <summary>
        /// Media de |A xor B| entre pares distintos, dividida por 2 x media de |A|:
        /// sai das contagens por trecho, sem comparar par a par (que seria P^2).
        /// </summary>
        private float ComputeDiversity()
        {
            int P = _population;
            if (P < 2) return 0f;
            double num = 0, total = 0;
            int distinct = 0;
            for (int i = 0; i < _count.Length; i++)
            {
                int c = _count[i];
                if (c == 0) continue;
                distinct++;
                num += (double)c * (P - c);
                total += c;
            }
            DistinctEdges = distinct;
            if (total <= 0) return 0f;
            return (float)(num / ((P - 1) * total));
        }

        private float[] FitnessQuantiles(List<Network> population, double infeasibleBase)
        {
            if (_sorted.Length < population.Count) _sorted = new double[population.Count];
            int n = 0;
            for (int i = 0; i < population.Count; i++)
            {
                double f = population[i].Fitness;
                if (f < infeasibleBase && !double.IsNaN(f)) _sorted[n++] = f;
            }
            ValidCount = n;
            if (n == 0) return new float[0];
            Array.Sort(_sorted, 0, n);
            int k = Math.Min(n, MaxQuantiles);
            var q = new float[k];
            if (k == 1) { q[0] = (float)_sorted[0]; return q; }
            for (int j = 0; j < k; j++)
                q[j] = (float)_sorted[(int)Math.Round(j * (n - 1) / (double)(k - 1))];
            return q;
        }
    }
}
