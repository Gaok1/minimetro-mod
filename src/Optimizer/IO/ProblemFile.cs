namespace MiniMetroGA.Optimizer.IO
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using MiniMetroGA.Optimizer.Model;

    /// <summary>
    /// Formato texto do snapshot, para repetir no Bench exatamente o problema
    /// capturado no jogo. Numeros sempre com ponto decimal, sem depender da
    /// cultura do sistema (e sem APIs que o mscorlib do jogo nao tem).
    ///
    ///   mmga-problem 1
    ///   name london
    ///   lines 4 locomotives 4 limit 7
    ///   crossings 3
    ///   fleet carriages 2 speed 130.000 seats 6      (opcional; padrao 0 / 130 / 6)
    ///   shapes 3 CIRCLE TRIANGLE SQUARE
    ///   stations N        seguido de N linhas: x y forma
    ///   demands M         seguido de M linhas: origem forma passageiros_por_dia
    ///   water W           seguido de W linhas: x1 y1 x2 y2
    /// </summary>
    public static class ProblemFile
    {
        private const int PosDecimals = 3, WeightDecimals = 6;

        public static string Write(Problem p)
        {
            var sb = new StringBuilder();
            sb.Append("mmga-problem 1\n");
            sb.Append("name ").Append(Clean(p.Name)).Append('\n');
            sb.Append("lines ").Append(p.Lines).Append(" locomotives ").Append(p.Locomotives)
              .Append(" limit ").Append(p.LineLimit == int.MaxValue ? 99 : p.LineLimit).Append('\n');
            sb.Append("crossings ").Append(p.CrossingBudget).Append('\n');
            // linha opcional (so com valores fora do padrao, para os snapshots antigos
            // continuarem iguais byte a byte ao serem regravados)
            if (p.Carriages != 0 || p.TrainSpeed != 130.0 || p.RailcarSeats != 6)
                sb.Append("fleet carriages ").Append(p.Carriages)
                  .Append(" speed ").Append(Num(p.TrainSpeed, 3))
                  .Append(" seats ").Append(p.RailcarSeats).Append('\n');
            sb.Append("shapes ").Append(p.ShapeNames.Length);
            for (int s = 0; s < p.ShapeNames.Length; s++) sb.Append(' ').Append(Clean(p.ShapeNames[s]));
            sb.Append('\n');

            sb.Append("stations ").Append(p.N).Append('\n');
            for (int i = 0; i < p.N; i++)
                sb.Append(Num(p.Stations[i].X, PosDecimals)).Append(' ')
                  .Append(Num(p.Stations[i].Y, PosDecimals)).Append(' ')
                  .Append(p.Shape[i]).Append('\n');

            sb.Append("demands ").Append(p.Demands.Length).Append('\n');
            for (int i = 0; i < p.Demands.Length; i++)
                sb.Append(p.Demands[i].Origin).Append(' ')
                  .Append(p.Demands[i].Shape).Append(' ')
                  .Append(Num(p.Demands[i].Weight, WeightDecimals)).Append('\n');

            sb.Append("water ").Append(p.Water.Length).Append('\n');
            for (int i = 0; i < p.Water.Length; i++)
                sb.Append(Num(p.Water[i].A.X, PosDecimals)).Append(' ').Append(Num(p.Water[i].A.Y, PosDecimals)).Append(' ')
                  .Append(Num(p.Water[i].B.X, PosDecimals)).Append(' ').Append(Num(p.Water[i].B.Y, PosDecimals)).Append('\n');
            return sb.ToString();
        }

        public static Problem Read(string text)
        {
            var tok = Tokens(text);
            int at = 0;
            Func<string> next = () =>
            {
                if (at >= tok.Count) throw new FormatException("arquivo de problema truncado");
                return tok[at++];
            };
            Action<string> expect = key =>
            {
                string got = next();
                if (got != key) throw new FormatException("esperava '" + key + "', achei '" + got + "'");
            };

            expect("mmga-problem");
            if (next() != "1") throw new FormatException("versao de problema desconhecida");
            var p = new Problem();
            expect("name"); p.Name = next();
            expect("lines"); p.Lines = (int)ParseNum(next());
            expect("locomotives"); p.Locomotives = (int)ParseNum(next());
            expect("limit"); p.LineLimit = (int)ParseNum(next());
            expect("crossings"); p.CrossingBudget = (int)ParseNum(next());

            if (at < tok.Count && tok[at] == "fleet")
            {
                at++;
                expect("carriages"); p.Carriages = (int)ParseNum(next());
                expect("speed"); p.TrainSpeed = ParseNum(next());
                expect("seats"); p.RailcarSeats = (int)ParseNum(next());
            }

            expect("shapes");
            p.ShapeNames = new string[(int)ParseNum(next())];
            for (int s = 0; s < p.ShapeNames.Length; s++) p.ShapeNames[s] = next();

            expect("stations");
            int n = (int)ParseNum(next());
            p.Stations = new Point[n];
            p.Shape = new int[n];
            for (int i = 0; i < n; i++)
            {
                p.Stations[i] = new Point(ParseNum(next()), ParseNum(next()));
                p.Shape[i] = (int)ParseNum(next());
            }

            expect("demands");
            p.Demands = new Demand[(int)ParseNum(next())];
            for (int i = 0; i < p.Demands.Length; i++)
                p.Demands[i] = new Demand((int)ParseNum(next()), (int)ParseNum(next()), ParseNum(next()));

            expect("water");
            p.Water = new Segment[(int)ParseNum(next())];
            for (int i = 0; i < p.Water.Length; i++)
                p.Water[i] = new Segment(new Point(ParseNum(next()), ParseNum(next())),
                                         new Point(ParseNum(next()), ParseNum(next())));
            return p;
        }

        /// <summary>
        /// Arredonda o problema como ficaria no arquivo. O jogo otimiza esta copia,
        /// entao o Bench com o arquivo gravado repete a mesma execucao.
        /// </summary>
        public static Problem RoundTrip(Problem p) { return Read(Write(p)); }

        /// <summary>Numero com ponto decimal e casas fixas, independente de cultura.</summary>
        public static string Num(double v, int decimals)
        {
            long scale = 1;
            for (int i = 0; i < decimals; i++) scale *= 10;
            bool neg = v < 0;
            long q = (long)Math.Floor(Math.Abs(v) * scale + 0.5);
            var sb = new StringBuilder();
            if (neg && q != 0) sb.Append('-');
            sb.Append(q / scale);
            if (decimals > 0)
            {
                string frac = (q % scale).ToString();
                sb.Append('.');
                for (int i = frac.Length; i < decimals; i++) sb.Append('0');
                sb.Append(frac);
            }
            return sb.ToString();
        }

        public static double ParseNum(string s)
        {
            int i = 0;
            bool neg = false;
            if (i < s.Length && (s[i] == '-' || s[i] == '+')) { neg = s[i] == '-'; i++; }
            double v = 0;
            bool digits = false;
            for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++) { v = v * 10 + (s[i] - '0'); digits = true; }
            if (i < s.Length && s[i] == '.')
            {
                double f = 0.1;
                for (i++; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++) { v += (s[i] - '0') * f; f *= 0.1; digits = true; }
            }
            if (!digits || i != s.Length) throw new FormatException("numero invalido: '" + s + "'");
            return neg ? -v : v;
        }

        private static List<string> Tokens(string text)
        {
            var list = new List<string>();
            var cur = new StringBuilder();
            for (int i = 0; i <= text.Length; i++)
            {
                char c = i < text.Length ? text[i] : ' ';
                if (c == ' ' || c == '\n' || c == '\r' || c == '\t')
                {
                    if (cur.Length > 0) { list.Add(cur.ToString()); cur.Length = 0; }
                }
                else cur.Append(c);
            }
            return list;
        }

        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "?";
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                sb.Append(c <= ' ' || c > '~' ? '_' : c);
            }
            return sb.ToString();
        }
    }
}
