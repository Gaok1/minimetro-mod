namespace MiniMetroGA.Optimizer.Algorithms
{
    using System;
    using MiniMetroGA.Optimizer.Model;

    /// <summary>
    /// Referencia de comparacao: construcao gulosa por vizinho mais proximo,
    /// deterministica, com o mesmo snapshot, os mesmos recursos e o mesmo fitness do AG.
    ///
    ///   - a primeira linha comeca na estacao que mais gera passageiros;
    ///   - as seguintes comecam na estacao ja atendida mais proxima de alguma
    ///     estacao ainda fora da rede (garante baldeacao entre as linhas);
    ///   - cada linha cresce sempre para a estacao fora da rede mais proxima da
    ///     ponta, ate ceil(N / linhas) estacoes novas, sem estourar as travessias.
    /// </summary>
    public static class GreedyBuilder
    {
        public static Network Build(Problem p)
        {
            p.Prepare();
            int n = p.N, lines = p.MaxLines;
            var net = new Network(lines);
            var used = new bool[n];
            int crossingsLeft = p.CrossingBudget;
            int newPerLine = Math.Max(1, (int)Math.Ceiling(n / (double)lines));

            var produced = new double[n];
            for (int i = 0; i < p.Demands.Length; i++) produced[p.Demands[i].Origin] += p.Demands[i].Weight;

            for (int l = 0; l < lines; l++)
            {
                int start = l == 0 ? ArgMax(produced) : ClosestServedToUnserved(p, used);
                if (start < 0) break;
                var line = net.Lines[l];
                line.Add(start);
                int added = used[start] ? 0 : 1;
                used[start] = true;

                while (added < newPerLine)
                {
                    int end = line[line.Count - 1];
                    int next = -1;
                    var near = p.Neighbors(end);
                    for (int i = 0; i < near.Length; i++)
                    {
                        int c = near[i];
                        if (used[c]) continue;
                        if (p.NeedsCrossing(end, c) && crossingsLeft <= 0) continue;
                        next = c;
                        break;
                    }
                    if (next < 0) break;
                    if (p.NeedsCrossing(end, next)) crossingsLeft--;
                    line.Add(next);
                    used[next] = true;
                    added++;
                }
                if (line.Count < 2) line.Clear();
            }
            return net;
        }

        private static int ArgMax(double[] v)
        {
            int best = 0;
            for (int i = 1; i < v.Length; i++) if (v[i] > v[best]) best = i;
            return best;
        }

        /// <summary>Estacao atendida cuja distancia a alguma nao atendida e minima; -1 se ja cobriu tudo.</summary>
        private static int ClosestServedToUnserved(Problem p, bool[] used)
        {
            int best = -1;
            double bestD = double.MaxValue;
            for (int u = 0; u < p.N; u++)
            {
                if (!used[u]) continue;
                for (int v = 0; v < p.N; v++)
                {
                    if (used[v]) continue;
                    double d = p.Distance(u, v);
                    if (d < bestD) { bestD = d; best = u; }
                }
            }
            return best;
        }
    }
}
