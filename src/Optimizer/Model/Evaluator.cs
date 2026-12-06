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

        // ---- modelo com frota (experimental; desligado = modelo estatico do artigo) ----

        /// <summary>
        /// Liga tempo, frequencia e capacidade: o custo do caminho vira tempo de
        /// viagem (andar + paradas + espera de meio intervalo entre trens + baldeacao),
        /// a demanda que passa da capacidade do trecho conta como sem caminho, e as
        /// locomotivas e vagoes extras sao distribuidos entre as linhas.
        /// </summary>
        public bool Fleet;

        /// <summary>Distribui os extras (falso: um trem por linha, sem vagao, mas com tempo e capacidade).</summary>
        public bool FleetAllocation = true;

        /// <summary>Custo de cada parada: frear e acelerar (1,77 s) mais ~2 pulsos de embarque (0,42 s).</summary>
        public double StopSeconds = 2.6;

        /// <summary>Penalidade de baldeacao do A* do jogo (PATH_ROUTE_CHANGE_COST), alem da espera.</summary>
        public double TransferSeconds = 5.0;

        /// <summary>Segundos de jogo por dia (Clock.DayLength): converte passageiros/dia em /s.</summary>
        public double DayLength = 20.0;

        /// <summary>
        /// Quanto custa, em segundos, um passageiro sem caminho ou que nao cabe no
        /// trem: ele fica na plataforma pelo menos ate o proximo upgrade (uma semana,
        /// 140 s). Substitui <see cref="UnservedPenalty"/> no modelo com frota, cujo
        /// custo de viagem inclui espera e paradas e e ~5x maior que o geometrico;
        /// com a penalidade 5 o AG partia a rede para ganhar tempo. 0 = usa UnservedPenalty.
        /// </summary>
        public double LostSeconds = 140.0;

        public FitnessWeights Clone() { return (FitnessWeights)MemberwiseClone(); }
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

        // ---- so no modelo com frota ----
        public bool FleetModel;
        public double MeanTime;           // s por passageiro atendido (andar + paradas + espera + baldeacao)
        public double MeanWait;           // s de espera (meio intervalo) por passageiro atendido
        public double StrandedShare;      // fracao da demanda acima da capacidade dos trechos
        public double MaxUtilization;     // pior trecho: fluxo / capacidade
        public int[] Trains, Carriages;   // por linha do genoma (0 nas vazias)
        public double[] CycleSeconds;     // por linha: volta prevista (ida e volta)
        public double[] Utilization;      // por linha: pior trecho / capacidade
        public int SpareTrains, SpareCarriages;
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

            if (Weights.Fleet && valid) return EvaluateFleet(net, e, served, excess);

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

        // ==================================================================
        // Modelo com frota
        // ==================================================================
        //
        // Tudo em segundos de jogo e passageiros por segundo (Dossie §1, §6):
        //   andar a->b      = trilho / velocidade + parada
        //   volta da linha  C = 2 (comprimento / v + (paradas - 1) . parada)   (ida e volta)
        //   intervalo       h = C / trens;  espera ao embarcar = h / 2
        //   capacidade      lugares . (trens + vagoes) / C  passageiros/s em cada sentido
        // A carga e contada trecho a trecho e por sentido, seguindo o caminho de
        // cada par; o que passa da capacidade do pior trecho da linha conta como
        // demanda sem caminho (mesma moeda: no jogo, quem nao cabe fica na plataforma).
        //
        // Frota: passe 1 com um trem por linha mede quem embarca em cada linha e a
        // carga; os extras vao, um por vez, para onde mais reduzem F (trem: espera
        // e capacidade; vagao: so capacidade); o passe 2 refaz as rotas com a frota final.

        private double[] _cycle = new double[8], _board = new double[8], _boardRate = new double[8], _maxFlow = new double[8];
        private int[] _trains = new int[8], _cars = new int[8], _segOffset = new int[9];
        private double[] _segFlow = new double[64];

        // frota imposta (EvaluateWithFleet): null = o avaliador distribui
        private int[] _fixedTrains, _fixedCars;

        /// <summary>
        /// Previsao do modelo com frota para uma frota dada (trens e vagoes por linha
        /// do genoma), sem redistribuir: serve para comparar com o que o jogo mede.
        /// </summary>
        public Evaluation EvaluateWithFleet(Network net, int[] trains, int[] cars)
        {
            if (!Weights.Fleet) throw new InvalidOperationException("EvaluateWithFleet pede FitnessWeights.Fleet");
            _fixedTrains = trains;
            _fixedCars = cars;
            try { return Evaluate(net); }
            finally { _fixedTrains = null; _fixedCars = null; }
        }

        private Evaluation EvaluateFleet(Network net, Evaluation e, bool[] served, int excess)
        {
            var p = Problem;
            int L = net.Lines.Length;
            EnsureFleetBuffers(L, net);
            double v = Math.Max(1e-6, p.TrainSpeed);

            int used = 0, totalTrains = 0, totalCars = 0;
            for (int l = 0; l < L; l++)
            {
                var line = net.Lines[l];
                _trains[l] = 0; _cars[l] = 0; _cycle[l] = 0;
                if (line.Count < 2) continue;
                used++;
                double len = 0;
                for (int k = 1; k < line.Count; k++) len += p.Distance(line[k - 1], line[k]);
                _cycle[l] = 2.0 * (len / v + (line.Count - 1) * Weights.StopSeconds);
                _trains[l] = _fixedTrains != null && l < _fixedTrains.Length ? Math.Max(1, _fixedTrains[l]) : 1;
                _cars[l] = _fixedCars != null && l < _fixedCars.Length ? Math.Max(0, _fixedCars[l]) : 0;
                totalTrains += _trains[l];
                totalCars += _cars[l];
            }

            _router.Load(net);
            _router.TrackPaths = true;
            var pass = RoutePass(net, served);

            int spareT = Math.Max(0, p.Locomotives - totalTrains);
            int spareC = Math.Max(0, p.Carriages - totalCars);
            if (_fixedTrains == null && Weights.FleetAllocation && (spareT > 0 || spareC > 0))
            {
                Allocate(L, ref spareT, ref spareC, pass);
                pass = RoutePass(net, served);
            }
            _router.TrackPaths = false;

            double tref = p.Scale / v; // tempo para cruzar a diagonal: deixa F na escala do modelo estatico
            e.FleetModel = true;
            e.MeanTime = pass.ServedRate > 0 ? pass.SumRateTime / pass.ServedRate : 0;
            e.MeanWait = pass.ServedRate > 0 ? pass.SumRateWait / pass.ServedRate : 0;
            e.MeanCost = e.MeanTime;
            e.ServedPairs = pass.ServedPairs;
            e.UnservedPairs = pass.UnservedPairs;
            e.UnservedShare = pass.TotalRate > 0 ? pass.UnservedRate / pass.TotalRate : 1;

            double stranded = 0, maxU = 0;
            e.Trains = new int[L];
            e.Carriages = new int[L];
            e.Utilization = new double[L];
            e.CycleSeconds = new double[L];
            for (int l = 0; l < L; l++)
            {
                e.CycleSeconds[l] = _cycle[l];
                e.Trains[l] = _trains[l];
                e.Carriages[l] = _cars[l];
                if (_trains[l] == 0) continue;
                double cap = Capacity(l, _trains[l], _cars[l]);
                stranded += Math.Max(0, _maxFlow[l] - cap);
                double u = cap > 0 ? _maxFlow[l] / cap : 0;
                e.Utilization[l] = u;
                if (u > maxU) maxU = u;
            }
            e.MaxUtilization = maxU;
            e.StrandedShare = pass.TotalRate > 0 ? Math.Min(1.0, stranded / pass.TotalRate) : 0;
            e.SpareTrains = spareT;
            e.SpareCarriages = spareC;

            e.CostTerm = e.MeanTime / tref;
            e.LengthTerm = Weights.LengthWeight * e.TotalLength / p.Scale;
            e.PenaltyTerm = LostPenalty(tref) * (e.UnservedShare + e.StrandedShare);
            e.Fitness = e.CostTerm + e.LengthTerm + e.PenaltyTerm;
            if (!e.Feasible) e.Fitness += Weights.InfeasibleBase + excess;
            return e;
        }

        /// <summary>Peso da fracao perdida no F (adimensional, na escala de tref).</summary>
        private double LostPenalty(double tref)
        {
            return Weights.LostSeconds > 0 ? Weights.LostSeconds / tref : Weights.UnservedPenalty;
        }

        private double Capacity(int l, int trains, int cars)
        {
            return _cycle[l] > 0 ? Problem.RailcarSeats * (trains + cars) / _cycle[l] : 0;
        }

        private struct PassResult
        {
            public double SumRateTime, SumRateWait, ServedRate, UnservedRate, TotalRate;
            public int ServedPairs, UnservedPairs;
        }

        /// <summary>Um roteamento completo com a frota atual: tempos, embarques e carga por trecho.</summary>
        private PassResult RoutePass(Network net, bool[] served)
        {
            var p = Problem;
            int L = net.Lines.Length;
            for (int l = 0; l < L; l++)
            {
                _board[l] = _trains[l] > 0 ? _cycle[l] / (2.0 * _trains[l]) : 0;
                _boardRate[l] = 0;
                _maxFlow[l] = 0;
            }
            Array.Clear(_segFlow, 0, _segOffset[L] * 2);
            _router.SetTimeCosts(1.0 / Math.Max(1e-6, p.TrainSpeed), Weights.StopSeconds, Weights.TransferSeconds, _board);

            var r = new PassResult();
            double perSecond = 1.0 / Math.Max(1e-6, Weights.DayLength);
            for (int oi = 0; oi < _originList.Length; oi++)
            {
                int o = _originList[oi];
                var pairs = _byOrigin[o];
                bool reachable = served[o];
                if (reachable) _router.ShortestFrom(o, _stationCost);
                for (int j = 0; j < pairs.Count; j++)
                {
                    var d = pairs[j];
                    double rate = d.Weight * perSecond;
                    r.TotalRate += rate;
                    double best = double.PositiveInfinity;
                    int bestT = -1;
                    if (reachable)
                    {
                        var targets = p.StationsOfShape(d.Shape);
                        for (int t = 0; t < targets.Length; t++)
                            if (targets[t] != o && _stationCost[targets[t]] < best) { best = _stationCost[targets[t]]; bestT = targets[t]; }
                    }
                    if (bestT < 0) { r.UnservedPairs++; r.UnservedRate += rate; continue; }
                    r.ServedPairs++;
                    r.ServedRate += rate;
                    r.SumRateTime += rate * best;
                    r.SumRateWait += rate * CreditPath(_router.BestStateAt(bestT), rate);
                }
            }

            for (int l = 0; l < L; l++)
            {
                int a = _segOffset[l] * 2, b = _segOffset[l + 1] * 2;
                for (int s = a; s < b; s++) if (_segFlow[s] > _maxFlow[l]) _maxFlow[l] = _segFlow[s];
            }
            return r;
        }

        /// <summary>Percorre o caminho de tras para frente somando a carga; devolve a espera total dele.</summary>
        private double CreditPath(int state, double rate)
        {
            double wait = 0;
            for (int guard = 0; state >= 0 && guard < 100000; guard++)
            {
                int prev = _router.PredOf(state);
                int l = _router.LineOf(state);
                if (prev < 0 || _router.LineOf(prev) != l)
                {
                    // embarque nesta linha (na origem ou numa baldeacao)
                    _boardRate[l] += rate;
                    wait += _board[l];
                }
                else
                {
                    int k0 = _router.PosOf(prev), k1 = _router.PosOf(state);
                    int seg = Math.Min(k0, k1), dir = k1 > k0 ? 0 : 1;
                    _segFlow[(_segOffset[l] + seg) * 2 + dir] += rate;
                }
                state = prev;
            }
            return wait;
        }

        /// <summary>Guloso: cada extra vai para onde mais reduz F, com as cargas do passe 1.</summary>
        private void Allocate(int L, ref int spareT, ref int spareC, PassResult pass)
        {
            var p = Problem;
            double tref = p.Scale / Math.Max(1e-6, p.TrainSpeed);
            double timeScale = pass.ServedRate > 0 ? 1.0 / (pass.ServedRate * tref) : 0;
            double capScale = pass.TotalRate > 0 ? LostPenalty(tref) / pass.TotalRate : 0;
            int maxT = p.MaxTrainsPerLine;

            for (int guard = 0; guard < 512 && (spareT > 0 || spareC > 0); guard++)
            {
                double bestGain = 1e-12;
                int bestLine = -1;
                bool bestIsTrain = false;
                for (int l = 0; l < L; l++)
                {
                    if (_trains[l] == 0) continue;
                    int k = _trains[l], c = _cars[l];
                    double exc = Math.Max(0, _maxFlow[l] - Capacity(l, k, c));
                    if (spareT > 0 && k < maxT)
                    {
                        double waitGain = _boardRate[l] * (_cycle[l] / (2.0 * k) - _cycle[l] / (2.0 * (k + 1))) * timeScale;
                        double capGain = (exc - Math.Max(0, _maxFlow[l] - Capacity(l, k + 1, c))) * capScale;
                        double g = waitGain + capGain;
                        if (g > bestGain) { bestGain = g; bestLine = l; bestIsTrain = true; }
                    }
                    if (spareC > 0)
                    {
                        double g = (exc - Math.Max(0, _maxFlow[l] - Capacity(l, k, c + 1))) * capScale;
                        if (g > bestGain) { bestGain = g; bestLine = l; bestIsTrain = false; }
                    }
                }
                if (bestLine < 0) break;
                if (bestIsTrain) { _trains[bestLine]++; spareT--; }
                else { _cars[bestLine]++; spareC--; }
            }
        }

        private void EnsureFleetBuffers(int L, Network net)
        {
            if (_cycle.Length < L)
            {
                _cycle = new double[L]; _board = new double[L]; _boardRate = new double[L]; _maxFlow = new double[L];
                _trains = new int[L]; _cars = new int[L];
            }
            if (_segOffset.Length < L + 1) _segOffset = new int[L + 1];
            int s = 0;
            for (int l = 0; l < L; l++)
            {
                _segOffset[l] = s;
                if (net.Lines[l].Count >= 2) s += net.Lines[l].Count - 1;
            }
            _segOffset[L] = s;
            if (_segFlow.Length < s * 2) _segFlow = new double[Math.Max(s * 2, _segFlow.Length * 2)];
        }
    }
}
