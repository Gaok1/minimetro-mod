namespace MiniMetroGA.Optimizer.Algorithms
{
    using System;
    using System.Collections.Generic;
    using MiniMetroGA.Optimizer.Model;

    /// <summary>
    /// Operadores geneticos sobre <see cref="Network"/>: inicializacao aleatoria,
    /// crossover por troca de linhas e seis mutacoes de rota. Todos devolvem
    /// redes reparadas (sem estacao repetida na linha, linhas com 0 ou >= 2 estacoes).
    /// </summary>
    public sealed class Operators
    {
        /// <summary>Quantos vizinhos mais proximos uma linha considera ao crescer.</summary>
        private const int NearCandidates = 5;

        private readonly Problem _p;
        private readonly Rng _rng;
        private readonly int _maxLen;

        public Operators(Problem p, Rng rng, int maxStationsPerLine)
        {
            _p = p;
            _rng = rng;
            _maxLen = maxStationsPerLine > 1 ? Math.Min(maxStationsPerLine, p.N) : p.N;
        }

        // ------------------------------------------------------------------
        // Inicializacao
        // ------------------------------------------------------------------

        public Network RandomNetwork()
        {
            var net = new Network(_p.MaxLines);
            for (int l = 0; l < net.Lines.Length; l++) BuildRandomLine(net, l);
            return net;
        }

        /// <summary>
        /// Linha aleatoria por passeio entre vizinhos proximos. Comeca, de
        /// preferencia, numa estacao que outra linha ja atende (gera baldeacao)
        /// e cresce preferindo estacoes ainda fora da rede.
        /// </summary>
        public void BuildRandomLine(Network net, int l)
        {
            var line = net.Lines[l];
            line.Clear();
            var served = net.ServedStations(_p.N);

            int start;
            var inNet = Collect(served, true);
            var outNet = Collect(served, false);
            if (inNet.Count > 0 && (outNet.Count == 0 || _rng.Chance(0.7))) start = inNet[_rng.Int(inNet.Count)];
            else if (outNet.Count > 0) start = outNet[_rng.Int(outNet.Count)];
            else start = _rng.Int(_p.N);
            line.Add(start);

            int perLine = (int)Math.Ceiling(1.5 * _p.N / Math.Max(1, _p.MaxLines)) + 1;
            int target = 2 + _rng.Int(Math.Max(1, Math.Min(_maxLen, perLine) - 1));
            while (line.Count < target)
            {
                int next = PickNear(line[line.Count - 1], line, served);
                if (next < 0) break;
                line.Add(next);
                served[next] = true;
            }
            if (line.Count < 2) line.Clear();
        }

        // ------------------------------------------------------------------
        // Crossover
        // ------------------------------------------------------------------

        /// <summary>Crossover uniforme de linhas: cada linha do filho vem inteira de um dos pais.</summary>
        public Network Crossover(Network a, Network b)
        {
            var child = new Network(a.Lines.Length);
            for (int l = 0; l < child.Lines.Length; l++)
            {
                var src = _rng.Chance(0.5) ? a.Lines[l] : b.Lines[l];
                for (int k = 0; k < src.Count; k++) child.Lines[l].Add(src[k]);
            }
            return child;
        }

        // ------------------------------------------------------------------
        // Mutacao
        // ------------------------------------------------------------------

        public const int MutationKinds = 6;

        /// <summary>Aplica uma mutacao sorteada. Devolve false se nao mudou nada.</summary>
        public bool Mutate(Network net)
        {
            bool changed;
            switch (_rng.Int(MutationKinds))
            {
                case 0: changed = InsertStation(net); break;
                case 1: changed = RemoveStation(net); break;
                case 2: changed = ReverseSegment(net); break;
                case 3: changed = ExtendEnd(net); break;
                case 4: changed = TrimEnd(net); break;
                default: changed = RebuildLine(net); break;
            }
            net.Repair();
            return changed;
        }

        /// <summary>Insere uma estacao (de preferencia fora da rede) na posicao mais barata de uma linha.</summary>
        private bool InsertStation(Network net)
        {
            var served = net.ServedStations(_p.N);
            var outNet = Collect(served, false);
            int s = outNet.Count > 0 && _rng.Chance(0.7) ? outNet[_rng.Int(outNet.Count)] : _rng.Int(_p.N);
            var line = net.Lines[_rng.Int(net.Lines.Length)];

            if (line.Count == 0)
            {
                int near = PickNear(s, line, served);
                if (near < 0) return false;
                line.Add(s); line.Add(near);
                return true;
            }
            if (line.Count >= _maxLen || Network.IndexOf(line, s) >= 0) return false;

            int bestPos = 0;
            double bestAdd = _p.Distance(s, line[0]);
            double atEnd = _p.Distance(line[line.Count - 1], s);
            if (atEnd < bestAdd) { bestAdd = atEnd; bestPos = line.Count; }
            for (int k = 1; k < line.Count; k++)
            {
                double add = _p.Distance(line[k - 1], s) + _p.Distance(s, line[k]) - _p.Distance(line[k - 1], line[k]);
                if (add < bestAdd) { bestAdd = add; bestPos = k; }
            }
            line.Insert(bestPos, s);
            return true;
        }

        /// <summary>Tira uma estacao do meio de uma linha; linha de duas pode ser desativada.</summary>
        private bool RemoveStation(Network net)
        {
            int l = RandomLine(net, 2);
            if (l < 0) return false;
            var line = net.Lines[l];
            if (line.Count == 2) { if (!_rng.Chance(0.3)) return false; line.Clear(); return true; }
            line.RemoveAt(_rng.Int(line.Count));
            return true;
        }

        /// <summary>2-opt: inverte um trecho interno da linha.</summary>
        private bool ReverseSegment(Network net)
        {
            int l = RandomLine(net, 3);
            if (l < 0) return false;
            var line = net.Lines[l];
            int i = _rng.Int(line.Count), j = _rng.Int(line.Count);
            if (i == j) return false;
            if (i > j) { int t = i; i = j; j = t; }
            for (; i < j; i++, j--) { int t = line[i]; line[i] = line[j]; line[j] = t; }
            return true;
        }

        /// <summary>Estende uma ponta da linha ate um vizinho proximo.</summary>
        private bool ExtendEnd(Network net)
        {
            int l = RandomLine(net, 2);
            if (l < 0) return false;
            var line = net.Lines[l];
            if (line.Count >= _maxLen) return false;
            bool atStart = _rng.Chance(0.5);
            int end = atStart ? line[0] : line[line.Count - 1];
            int next = PickNear(end, line, net.ServedStations(_p.N));
            if (next < 0) return false;
            if (atStart) line.Insert(0, next); else line.Add(next);
            return true;
        }

        /// <summary>Encurta a linha por uma das pontas.</summary>
        private bool TrimEnd(Network net)
        {
            int l = RandomLine(net, 3);
            if (l < 0) return false;
            var line = net.Lines[l];
            line.RemoveAt(_rng.Chance(0.5) ? 0 : line.Count - 1);
            return true;
        }

        /// <summary>Refaz uma linha inteira do zero.</summary>
        private bool RebuildLine(Network net)
        {
            BuildRandomLine(net, _rng.Int(net.Lines.Length));
            return true;
        }

        // ------------------------------------------------------------------
        // Reparo da restricao de travessias
        // ------------------------------------------------------------------

        public int CountCrossings(Network net)
        {
            int used = 0;
            for (int l = 0; l < net.Lines.Length; l++)
                for (int k = 1; k < net.Lines[l].Count; k++)
                    if (_p.NeedsCrossing(net.Lines[l][k - 1], net.Lines[l][k])) used++;
            return used;
        }

        /// <summary>
        /// Enquanto a rede usar mais travessias que o estoque, sorteia um trecho
        /// sobre a agua e corta a linha ali: o pedaco maior fica no lugar e o
        /// menor vai para uma linha vazia (ou e descartado se nao houver). Cada
        /// corte elimina pelo menos uma travessia e nao cria nenhuma, entao termina.
        /// Devolve true se mexeu.
        /// </summary>
        public bool RepairCrossings(Network net)
        {
            if (CountCrossings(net) <= _p.CrossingBudget) return false;
            var where = new List<int>(); // l * 1024 + k: trecho line[k-1] -> line[k]
            // recontar a cada volta: o pedaco descartado pode levar outras travessias junto
            while (CountCrossings(net) > _p.CrossingBudget)
            {
                where.Clear();
                for (int l = 0; l < net.Lines.Length; l++)
                    for (int k = 1; k < net.Lines[l].Count; k++)
                        if (_p.NeedsCrossing(net.Lines[l][k - 1], net.Lines[l][k])) where.Add(l * 1024 + k);
                int pick = where[_rng.Int(where.Count)];
                Cut(net, pick / 1024, pick % 1024);
            }
            net.Repair();
            return true;
        }

        /// <summary>Divide a linha l entre as posicoes k-1 e k.</summary>
        private static void Cut(Network net, int l, int k)
        {
            var line = net.Lines[l];
            var left = new List<int>();
            var right = new List<int>();
            for (int i = 0; i < line.Count; i++) (i < k ? left : right).Add(line[i]);
            var keep = left.Count >= right.Count ? left : right;
            var other = keep == left ? right : left;
            line.Clear();
            for (int i = 0; i < keep.Count; i++) line.Add(keep[i]);
            if (other.Count < 2) return;
            for (int e = 0; e < net.Lines.Length; e++)
                if (net.Lines[e].Count == 0)
                {
                    for (int i = 0; i < other.Count; i++) net.Lines[e].Add(other[i]);
                    return;
                }
        }

        // ------------------------------------------------------------------
        // Auxiliares
        // ------------------------------------------------------------------

        /// <summary>Indice de uma linha com pelo menos minCount estacoes, ou -1.</summary>
        private int RandomLine(Network net, int minCount)
        {
            int count = 0;
            for (int l = 0; l < net.Lines.Length; l++) if (net.Lines[l].Count >= minCount) count++;
            if (count == 0) return -1;
            int pick = _rng.Int(count);
            for (int l = 0; l < net.Lines.Length; l++)
                if (net.Lines[l].Count >= minCount && pick-- == 0) return l;
            return -1;
        }

        /// <summary>
        /// Um dos vizinhos mais proximos de <paramref name="from"/> que nao esta na
        /// linha; com 70% de chance, o primeiro deles que ainda esta fora da rede.
        /// </summary>
        private int PickNear(int from, List<int> line, bool[] served)
        {
            var near = _p.Neighbors(from);
            var cand = new List<int>(NearCandidates);
            for (int i = 0; i < near.Length && cand.Count < NearCandidates; i++)
                if (Network.IndexOf(line, near[i]) < 0) cand.Add(near[i]);
            if (cand.Count == 0) return -1;
            if (_rng.Chance(0.7))
                for (int i = 0; i < cand.Count; i++) if (!served[cand[i]]) return cand[i];
            return cand[_rng.Int(cand.Count)];
        }

        private List<int> Collect(bool[] served, bool want)
        {
            var list = new List<int>();
            for (int i = 0; i < served.Length; i++) if (served[i] == want) list.Add(i);
            return list;
        }
    }
}
