namespace MiniMetroGA.Optimizer.Model
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Demanda de um par origem -> forma de destino: passageiros por dia que a
    /// estacao de origem gera para aquela forma, segundo a taxa prevista pelo
    /// jogo no instante do snapshot. O passageiro aceita qualquer estacao da forma.
    /// </summary>
    public struct Demand
    {
        public int Origin;
        public int Shape;
        public double Weight;

        public Demand(int origin, int shape, double weight)
        {
            Origin = origin; Shape = shape; Weight = weight;
        }
    }

    /// <summary>
    /// Instancia do problema: um snapshot fixo do mapa. Contem so o que a
    /// otimizacao usa; nao ha filas, passageiros em transito nem historico.
    /// </summary>
    public sealed class Problem
    {
        public string Name = "snapshot";

        /// <summary>Posicao de cada estacao aberta.</summary>
        public Point[] Stations = new Point[0];

        /// <summary>Forma de cada estacao (indice em <see cref="ShapeNames"/>).</summary>
        public int[] Shape = new int[0];

        public string[] ShapeNames = new string[0];

        /// <summary>Pares origem -> forma com peso positivo.</summary>
        public Demand[] Demands = new Demand[0];

        /// <summary>Linhas que o jogador tem.</summary>
        public int Lines;

        /// <summary>Locomotivas que o jogador tem (cada linha precisa de uma).</summary>
        public int Locomotives;

        /// <summary>Teto de linhas da cidade (um upgrade de linha nao passa disso).</summary>
        public int LineLimit = int.MaxValue;

        /// <summary>Linhas utilizaveis: min(linhas, locomotivas, teto), um trem por linha.</summary>
        public int MaxLines { get { return Math.Min(LineLimit, Math.Min(Lines, Locomotives)); } }

        /// <summary>Tuneis + pontes disponiveis.</summary>
        public int CrossingBudget;

        // ---- frota (so o modelo com frota usa; ver FitnessWeights.Fleet) ----

        /// <summary>Vagoes no estoque (cada um da 1 railcar a mais a um trem).</summary>
        public int Carriages;

        /// <summary>Velocidade maxima do trem, em unidades do mapa por segundo de jogo (Locomotive padrao: 130).</summary>
        public double TrainSpeed = 130.0;

        /// <summary>Lugares por railcar (locomotiva ou vagao): 6, ou 4 no trem pequeno de Cairo/Mumbai.</summary>
        public int RailcarSeats = 6;

        /// <summary>Teto de trens por linha: <c>4 + (7 - linhas da cidade)</c> (Game.MaxLocomotivesPerRoute).</summary>
        public int MaxTrainsPerLine
        {
            get
            {
                if (_maxTrainsPerLine > 0) return _maxTrainsPerLine;
                int cityLines = LineLimit > 0 && LineLimit < 99 ? LineLimit : 7;
                return Math.Max(1, 4 + (7 - cityLines));
            }
            set { _maxTrainsPerLine = value; }
        }
        private int _maxTrainsPerLine;

        /// <summary>Costa da agua; vazio se a cidade nao tem rio.</summary>
        public Segment[] Water = new Segment[0];

        public int N { get { return Stations.Length; } }

        // ---- derivados, calculados uma vez em Prepare() ----
        private double[] _dist;
        private bool[] _crossing;
        private int[][] _neighbors;
        private int[][] _stationsOfShape;

        /// <summary>Diagonal do retangulo que contem as estacoes: unidade de escala do fitness.</summary>
        public double Scale { get; private set; }

        public double Distance(int a, int b) { return _dist[a * N + b]; }
        public bool NeedsCrossing(int a, int b) { return _crossing[a * N + b]; }

        /// <summary>As outras estacoes, da mais proxima para a mais distante.</summary>
        public int[] Neighbors(int station) { return _neighbors[station]; }

        public int[] StationsOfShape(int shape) { return _stationsOfShape[shape]; }

        public bool Prepared { get { return _dist != null; } }

        /// <summary>Calcula distancias, travessias e vizinhancas. Idempotente.</summary>
        public void Prepare()
        {
            if (Prepared) return;
            int n = N;
            _dist = new double[n * n];
            _crossing = new bool[n * n];
            for (int a = 0; a < n; a++)
                for (int b = a + 1; b < n; b++)
                {
                    double d = Geometry.TrackLength(Stations[a], Stations[b]);
                    bool c = Geometry.NeedsCrossing(Stations[a], Stations[b], Water);
                    _dist[a * n + b] = _dist[b * n + a] = d;
                    _crossing[a * n + b] = _crossing[b * n + a] = c;
                }

            _neighbors = new int[n][];
            for (int a = 0; a < n; a++)
            {
                var list = new int[n - 1];
                int k = 0;
                for (int b = 0; b < n; b++) if (b != a) list[k++] = b;
                SortByDistance(list, a);
                _neighbors[a] = list;
            }

            _stationsOfShape = new int[ShapeNames.Length][];
            for (int s = 0; s < ShapeNames.Length; s++)
            {
                var of = new List<int>();
                for (int i = 0; i < n; i++) if (Shape[i] == s) of.Add(i);
                _stationsOfShape[s] = of.ToArray();
            }

            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i < n; i++)
            {
                minX = Math.Min(minX, Stations[i].X); maxX = Math.Max(maxX, Stations[i].X);
                minY = Math.Min(minY, Stations[i].Y); maxY = Math.Max(maxY, Stations[i].Y);
            }
            Scale = n > 0 ? Math.Max(1.0, Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY))) : 1.0;
        }

        /// <summary>Insercao estavel com desempate pelo indice: mesma ordem em qualquer runtime.</summary>
        private void SortByDistance(int[] list, int from)
        {
            for (int i = 1; i < list.Length; i++)
            {
                int v = list[i];
                double dv = Distance(from, v);
                int j = i - 1;
                while (j >= 0 && Distance(from, list[j]) > dv) { list[j + 1] = list[j]; j--; }
                list[j + 1] = v;
            }
        }

        /// <summary>
        /// Copia rasa: compartilha estacoes, demanda e os derivados (que so
        /// dependem do mapa). Serve para variar recursos sem recalcular nada.
        /// </summary>
        public Problem WithResources(int lines, int locomotives, int crossings)
        {
            var c = (Problem)MemberwiseClone();
            c.Lines = lines;
            c.Locomotives = locomotives;
            c.CrossingBudget = crossings;
            return c;
        }

        /// <summary>Soma das demandas, em passageiros/dia.</summary>
        public double TotalDemand()
        {
            double t = 0;
            for (int i = 0; i < Demands.Length; i++) t += Demands[i].Weight;
            return t;
        }

        /// <summary>Null se a instancia e utilizavel; senao, o motivo.</summary>
        public string Validate()
        {
            if (N < 2) return "precisa de pelo menos 2 estacoes";
            if (Shape.Length != N) return "forma ausente para alguma estacao";
            if (MaxLines < 1) return "nenhuma linha operavel (linhas ou locomotivas em zero)";
            if (CrossingBudget < 0) return "orcamento de travessias negativo";
            int valid = 0;
            for (int i = 0; i < Demands.Length; i++)
            {
                var d = Demands[i];
                if (d.Origin < 0 || d.Origin >= N || d.Shape < 0 || d.Shape >= ShapeNames.Length)
                    return "par de demanda fora do intervalo";
                if (d.Weight > 0 && d.Shape != Shape[d.Origin]) valid++;
            }
            return valid == 0 ? "nenhum par origem -> forma valido" : null;
        }
    }
}
