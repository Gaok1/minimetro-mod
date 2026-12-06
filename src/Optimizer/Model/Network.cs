namespace MiniMetroGA.Optimizer.Model
{
    using System.Collections.Generic;
    using System.Text;

    /// <summary>
    /// Uma solucao: a sequencia de estacoes de cada linha. Linhas sao abertas,
    /// com um trem cada; uma linha vazia nao e usada. Uma estacao pode estar em
    /// varias linhas (baldeacao), mas nao se repete dentro da mesma linha.
    /// </summary>
    public sealed class Network
    {
        public readonly List<int>[] Lines;

        /// <summary>Preenchido pelo <see cref="Evaluator"/>; menor e melhor.</summary>
        public double Fitness = double.PositiveInfinity;

        public Network(int lineCount)
        {
            Lines = new List<int>[lineCount];
            for (int i = 0; i < lineCount; i++) Lines[i] = new List<int>();
        }

        public Network Clone()
        {
            var c = new Network(Lines.Length);
            for (int l = 0; l < Lines.Length; l++)
                for (int k = 0; k < Lines[l].Count; k++) c.Lines[l].Add(Lines[l][k]);
            c.Fitness = Fitness;
            return c;
        }

        public int LinesUsed
        {
            get
            {
                int n = 0;
                for (int l = 0; l < Lines.Length; l++) if (Lines[l].Count >= 2) n++;
                return n;
            }
        }

        public static int IndexOf(List<int> line, int station)
        {
            for (int k = 0; k < line.Count; k++) if (line[k] == station) return k;
            return -1;
        }

        /// <summary>Estacoes que estao em alguma linha.</summary>
        public bool[] ServedStations(int n)
        {
            var served = new bool[n];
            for (int l = 0; l < Lines.Length; l++)
                if (Lines[l].Count >= 2)
                    for (int k = 0; k < Lines[l].Count; k++) served[Lines[l][k]] = true;
            return served;
        }

        /// <summary>Remove repeticoes dentro de cada linha e descarta linhas com uma estacao so.</summary>
        public void Repair()
        {
            for (int l = 0; l < Lines.Length; l++)
            {
                var line = Lines[l];
                for (int k = line.Count - 1; k > 0; k--)
                    if (IndexOf(line, line[k]) < k) line.RemoveAt(k);
                if (line.Count < 2) line.Clear();
            }
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            for (int l = 0; l < Lines.Length; l++)
            {
                if (Lines[l].Count < 2) continue;
                if (sb.Length > 0) sb.Append(" | ");
                sb.Append('L').Append(l + 1).Append(':');
                for (int k = 0; k < Lines[l].Count; k++)
                {
                    if (k > 0) sb.Append('-');
                    sb.Append(Lines[l][k]);
                }
            }
            return sb.Length == 0 ? "(vazia)" : sb.ToString();
        }
    }
}
