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
        private readonly double _baseTransfer;
        private double _transferCost;

        // modelo com frota (desligado = so distancia): andar custa d * _rideScale +
        // _stopCost; embarcar na linha l (na origem ou na baldeacao) soma _boardCost[l].
        // Com escala 1, parada 0 e embarque 0 a aritmetica e identica a do modelo estatico.
        private double _rideScale = 1.0, _stopCost;
        private double[] _boardCost = new double[8];
        private bool _usePred;
        private int[] _pred = new int[64];
        private int[] _bestState;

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
            _baseTransfer = _transferCost = transferCost;
            _statesAt = new List<int>[p.N];
            for (int i = 0; i < p.N; i++) _statesAt[i] = new List<int>();
            _bestState = new int[p.N];
        }

        /// <summary>
        /// Liga o custo em tempo: andar = distancia x <paramref name="rideScale"/> +
        /// <paramref name="stopCost"/> por parada; embarcar na linha l soma
        /// <c>boardCost[l]</c> (meio intervalo entre trens); baldear soma
        /// <paramref name="transferCost"/>. Chamar depois de <see cref="Load"/>.
        /// </summary>
        public void SetTimeCosts(double rideScale, double stopCost, double transferCost, double[] boardCost)
        {
            _rideScale = rideScale;
            _stopCost = stopCost;
            _transferCost = transferCost;
            int n = _net != null ? _net.Lines.Length : boardCost.Length;
            if (_boardCost.Length < n) _boardCost = new double[n];
            for (int l = 0; l < n; l++) _boardCost[l] = l < boardCost.Length ? boardCost[l] : 0.0;
        }

        /// <summary>Guarda o predecessor de cada estado (para reconstruir caminhos).</summary>
        public bool TrackPaths { get { return _usePred; } set { _usePred = value; } }

        /// <summary>Estado (linha, posicao) pelo qual o menor custo chegou a uma estacao; -1 se nenhum.</summary>
        public int BestStateAt(int station) { return _bestState[station]; }

        /// <summary>Estado anterior no caminho; -1 no embarque inicial.</summary>
        public int PredOf(int state) { return _pred[state]; }

        public int LineOf(int state) { return _lineOf[state]; }
        public int PosOf(int state) { return _posOf[state]; }
        public int StationOf(int state) { return _stationOf[state]; }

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
                _pred = new int[cap];
            }
            // custos de tempo valem por rede: Load volta ao modelo de distancia
            _rideScale = 1.0;
            _stopCost = 0.0;
            _transferCost = _baseTransfer;
            if (_boardCost.Length < net.Lines.Length) _boardCost = new double[net.Lines.Length];
            Array.Clear(_boardCost, 0, _boardCost.Length);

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
            for (int i = 0; i < stationCost.Length; i++) { stationCost[i] = double.PositiveInfinity; _bestState[i] = -1; }
            for (int i = 0; i < _states; i++) _cost[i] = double.PositiveInfinity;
            _heap.Clear();

            var starts = _statesAt[origin];
            for (int i = 0; i < starts.Count; i++)
            {
                int s0 = starts[i];
                double c0 = 0 + _boardCost[_lineOf[s0]];
                if (c0 >= _cost[s0]) continue;
                _cost[s0] = c0;
                if (_usePred) _pred[s0] = -1;
                _heap.Push(c0, s0);
            }

            while (_heap.Count > 0)
            {
                double c; int u;
                _heap.Pop(out c, out u);
                if (c > _cost[u]) continue; // entrada velha
                int st = _stationOf[u];
                if (c < stationCost[st]) { stationCost[st] = c; _bestState[st] = u; }

                // seguir na mesma linha, para os dois lados
                var line = _net.Lines[_lineOf[u]];
                int k = _posOf[u];
                if (k > 0) Relax(u, u - 1, c + _p.Distance(st, line[k - 1]) * _rideScale + _stopCost);
                if (k + 1 < line.Count) Relax(u, u + 1, c + _p.Distance(st, line[k + 1]) * _rideScale + _stopCost);

                // baldear para outra linha na mesma estacao
                var here = _statesAt[st];
                for (int i = 0; i < here.Count; i++)
                    if (here[i] != u) Relax(u, here[i], c + _transferCost + _boardCost[_lineOf[here[i]]]);
            }
        }

        private void Relax(int from, int v, double c)
        {
            if (c >= _cost[v]) return;
            _cost[v] = c;
            if (_usePred) _pred[v] = from;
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
