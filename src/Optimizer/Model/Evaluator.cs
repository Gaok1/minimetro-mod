namespace MiniMetroGA.Optimizer.Model
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Pesos do fitness, em unidades de <see cref="Problem.Scale"/> (a diagonal
    /// do mapa). Assim os mesmos pesos valem para qualquer cidade.
    /// </summary>
    public sealed class FitnessWeights
    {
        /// <summary>Custo de uma baldeacao, em diagonais do mapa.</summary>
        public double TransferCost = 0.10;

        /// <summary>Custo por diagonal de trilho construido.</summary>
        public double LengthWeight = 0.02;

        /// <summary>Penalidade se 100% da demanda ficar sem caminho.</summary>
        public double UnservedPenalty = 5.0;

        /// <summary>Base do fitness de uma rede invalida (sempre pior que qualquer valida).</summary>
        public double InfeasibleBase = 1000.0;
    }

    /// <summary>Resultado da avaliacao de uma rede, termo a termo.</summary>
    public sealed class Evaluation
    {
        public double Fitness;
        public bool Feasible;

        public double MeanCost;           // custo medio ponderado dos pares atendidos (unidades do mapa)
        public double TotalLength;        // trilho somado
        public int CrossingsUsed;
        public int LinesUsed;
        public int ServedPairs, UnservedPairs;
        public double UnservedShare;      // fracao da demanda sem caminho
        public int StationsOutside;       // estacoes fora de todas as linhas

        // os tres termos do fitness
        public double CostTerm, LengthTerm, PenaltyTerm;
    }

    /// <summary>
    /// Funcao de fitness (menor = melhor):
    ///
    ///   F = custo_medio / D  +  w_L * comprimento / D  +  P * demanda_sem_caminho / demanda_total
    ///
    /// onde D e a diagonal do mapa. O custo de um par origem -> forma e o menor
    /// caminho ate a estacao mais proxima (na rede) daquela forma; a media e
    /// ponderada pela taxa de spawn do par. Redes que usam mais linhas ou mais
    /// travessias do que o estoque sao invalidas.
    /// </summary>
    public sealed class Evaluator
    {
        public readonly Problem Problem;
        public readonly FitnessWeights Weights;
        public long Evaluations { get; private set; }

        private readonly Router _router;
        private readonly double[] _stationCost;
        private readonly int[] _originList;          // origens distintas com demanda
        private readonly List<Demand>[] _byOrigin;
        private readonly double _totalDemand;

        public Evaluator(Problem problem, FitnessWeights weights)
        {
            problem.Prepare();
            Problem = problem;
            Weights = weights ?? new FitnessWeights();
            _router = new Router(problem, Weights.TransferCost * problem.Scale);
            _stationCost = new double[problem.N];

            _byOrigin = new List<Demand>[problem.N];
            var origins = new List<int>();
            for (int i = 0; i < problem.Demands.Length; i++)
            {
                var d = problem.Demands[i];
                if (d.Weight <= 0 || d.Shape == problem.Shape[d.Origin]) continue;
                if (_byOrigin[d.Origin] == null) { _byOrigin[d.Origin] = new List<Demand>(); origins.Add(d.Origin); }
                _byOrigin[d.Origin].Add(d);
                _totalDemand += d.Weight;
            }
            _originList = origins.ToArray();
        }

        /// <summary>Avalia a rede e grava o fitness nela.</summary>
        public double Score(Network net)
        {
            net.Fitness = Evaluate(net).Fitness;
            return net.Fitness;
        }

        public Evaluation Evaluate(Network net)
        {
            Evaluations++;
            var p = Problem;
            var e = new Evaluation();

            // ---- restricoes e comprimento ----
            bool valid = net.Lines.Length <= p.MaxLines;
            for (int l = 0; l < net.Lines.Length; l++)
            {
                var line = net.Lines[l];
                if (line.Count == 0) continue;
                if (line.Count < 2) { valid = false; continue; }
                e.LinesUsed++;
                for (int k = 0; k < line.Count; k++)
                {
                    int s = line[k];
                    if (s < 0 || s >= p.N || Network.IndexOf(line, s) != k) { valid = false; break; }
                    if (k == 0) continue;
                    e.TotalLength += p.Distance(line[k - 1], s);
                    if (p.NeedsCrossing(line[k - 1], s)) e.CrossingsUsed++;
                }
            }
            int excess = Math.Max(0, e.CrossingsUsed - p.CrossingBudget);
            e.Feasible = valid && excess == 0;

            var served = net.ServedStations(p.N);
            for (int i = 0; i < p.N; i++) if (!served[i]) e.StationsOutside++;

            // ---- caminhos dos passageiros ----
            double sumWC = 0, sumW = 0, unservedW = 0;
            if (valid) _router.Load(net);
            for (int oi = 0; oi < _originList.Length; oi++)
            {
                int o = _originList[oi];
                var pairs = _byOrigin[o];
                bool reachable = valid && served[o];
                if (reachable) _router.ShortestFrom(o, _stationCost);
                for (int j = 0; j < pairs.Count; j++)
                {
                    var d = pairs[j];
                    double best = double.PositiveInfinity;
                    if (reachable)
                    {
                        var targets = p.StationsOfShape(d.Shape);
                        for (int t = 0; t < targets.Length; t++)
                            if (targets[t] != o && _stationCost[targets[t]] < best) best = _stationCost[targets[t]];
                    }
                    if (double.IsPositiveInfinity(best)) { e.UnservedPairs++; unservedW += d.Weight; }
                    else { e.ServedPairs++; sumWC += d.Weight * best; sumW += d.Weight; }
                }
            }

            e.MeanCost = sumW > 0 ? sumWC / sumW : 0;
            e.UnservedShare = _totalDemand > 0 ? unservedW / _totalDemand : 1;
            e.CostTerm = e.MeanCost / p.Scale;
            e.LengthTerm = Weights.LengthWeight * e.TotalLength / p.Scale;
            e.PenaltyTerm = Weights.UnservedPenalty * e.UnservedShare;
            e.Fitness = e.CostTerm + e.LengthTerm + e.PenaltyTerm;
            if (!e.Feasible) e.Fitness += Weights.InfeasibleBase + excess;
            return e;
        }
    }
}
