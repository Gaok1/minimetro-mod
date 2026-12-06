namespace MiniMetroGA.Optimizer.Model
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Menor caminho de um passageiro numa rede. O grafo tem um no por
    /// (linha, posicao na linha): andar entre paradas vizinhas custa o
    /// comprimento do trilho, e trocar de linha na mesma estacao custa uma
    /// baldeacao fixa. Um Dijkstra por origem da o custo ate todas as estacoes.
    /// </summary>
    public sealed class Router
    {
        private readonly Problem _p;
        private readonly double _transferCost;

        // grafo da rede corrente
        private int _states;
        private int[] _stationOf = new int[64];
        private int[] _lineOf = new int[64];
        private int[] _posOf = new int[64];
        private int[] _offset = new int[8];
        private List<int>[] _statesAt;
        private Network _net;

        // buffers do Dijkstra
        private double[] _cost = new double[64];
        private readonly MinHeap _heap = new MinHeap();

        public Router(Problem p, double transferCost)
        {
            _p = p;
            _transferCost = transferCost;
            _statesAt = new List<int>[p.N];
            for (int i = 0; i < p.N; i++) _statesAt[i] = new List<int>();
        }

        /// <summary>Monta o grafo de estados da rede.</summary>
        public void Load(Network net)
        {
            _net = net;
            for (int i = 0; i < _statesAt.Length; i++) _statesAt[i].Clear();
            if (_offset.Length < net.Lines.Length + 1) _offset = new int[net.Lines.Length + 1];

            int s = 0;
            for (int l = 0; l < net.Lines.Length; l++)
            {
                _offset[l] = s;
                if (net.Lines[l].Count >= 2) s += net.Lines[l].Count;
            }
            _offset[net.Lines.Length] = s;
            _states = s;
            if (_stationOf.Length < s)
            {
                int cap = Math.Max(s, _stationOf.Length * 2);
                _stationOf = new int[cap]; _lineOf = new int[cap]; _posOf = new int[cap]; _cost = new double[cap];
            }

            for (int l = 0; l < net.Lines.Length; l++)
            {
                var line = net.Lines[l];
                if (line.Count < 2) continue;
                for (int k = 0; k < line.Count; k++)
                {
                    int id = _offset[l] + k;
                    _stationOf[id] = line[k];
                    _lineOf[id] = l;
                    _posOf[id] = k;
                    _statesAt[line[k]].Add(id);
                }
            }
        }

        /// <summary>
        /// Custo minimo da estacao <paramref name="origin"/> ate cada estacao,
        /// em <paramref name="stationCost"/> (infinito = inalcancavel).
        /// </summary>
        public void ShortestFrom(int origin, double[] stationCost)
        {
            for (int i = 0; i < stationCost.Length; i++) stationCost[i] = double.PositiveInfinity;
            for (int i = 0; i < _states; i++) _cost[i] = double.PositiveInfinity;
            _heap.Clear();

            var starts = _statesAt[origin];
            for (int i = 0; i < starts.Count; i++) { _cost[starts[i]] = 0; _heap.Push(0, starts[i]); }

            while (_heap.Count > 0)
            {
                double c; int u;
                _heap.Pop(out c, out u);
                if (c > _cost[u]) continue; // entrada velha
                int st = _stationOf[u];
                if (c < stationCost[st]) stationCost[st] = c;

                // seguir na mesma linha, para os dois lados
                var line = _net.Lines[_lineOf[u]];
                int k = _posOf[u];
                if (k > 0) Relax(u - 1, c + _p.Distance(st, line[k - 1]));
                if (k + 1 < line.Count) Relax(u + 1, c + _p.Distance(st, line[k + 1]));

                // baldear para outra linha na mesma estacao
                var here = _statesAt[st];
                for (int i = 0; i < here.Count; i++)
                    if (here[i] != u) Relax(here[i], c + _transferCost);
            }
        }

        private void Relax(int v, double c)
        {
            if (c >= _cost[v]) return;
            _cost[v] = c;
            _heap.Push(c, v);
        }

        /// <summary>Heap binario minimo de (custo, estado).</summary>
        private sealed class MinHeap
        {
            private double[] _key = new double[64];
            private int[] _val = new int[64];
            public int Count;

            public void Clear() { Count = 0; }

            public void Push(double key, int val)
            {
                if (Count == _key.Length)
                {
                    var nk = new double[Count * 2]; var nv = new int[Count * 2];
                    for (int i = 0; i < Count; i++) { nk[i] = _key[i]; nv[i] = _val[i]; }
                    _key = nk; _val = nv;
                }
                int j = Count++;
                while (j > 0)
                {
                    int parent = (j - 1) / 2;
                    if (_key[parent] <= key) break;
                    _key[j] = _key[parent]; _val[j] = _val[parent];
                    j = parent;
                }
                _key[j] = key; _val[j] = val;
            }

            public void Pop(out double key, out int val)
            {
                key = _key[0]; val = _val[0];
                Count--;
                if (Count == 0) return;
                double k = _key[Count]; int v = _val[Count];
                int j = 0;
                while (true)
                {
                    int c = 2 * j + 1;
                    if (c >= Count) break;
                    if (c + 1 < Count && _key[c + 1] < _key[c]) c++;
                    if (_key[c] >= k) break;
                    _key[j] = _key[c]; _val[j] = _val[c];
                    j = c;
                }
                _key[j] = k; _val[j] = v;
            }
        }
    }
}
