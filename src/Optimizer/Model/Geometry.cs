namespace MiniMetroGA.Optimizer.Model
{
    using System;

    /// <summary>Ponto no plano do mapa (mesmas unidades do jogo).</summary>
    public struct Point
    {
        public double X, Y;
        public Point(double x, double y) { X = x; Y = y; }
    }

    /// <summary>Trecho de costa (agua). A costa do jogo e uma lista de segmentos.</summary>
    public struct Segment
    {
        public Point A, B;
        public Segment(Point a, Point b) { A = a; B = b; }
    }

    /// <summary>
    /// Geometria do trilho. O jogo liga duas estacoes com um trecho reto e um
    /// diagonal (octilinear), e um trecho so gasta tunel/ponte se nenhuma das
    /// duas formas possiveis (diagonal primeiro ou reta primeiro) desviar da agua.
    /// </summary>
    public static class Geometry
    {
        private static readonly double Sqrt2 = Math.Sqrt(2.0);

        /// <summary>Comprimento do trilho octilinear: |dx| + |dy| - (2 - sqrt2) * min(|dx|, |dy|).</summary>
        public static double TrackLength(Point p, Point q)
        {
            double dx = Math.Abs(q.X - p.X), dy = Math.Abs(q.Y - p.Y);
            return dx + dy - (2.0 - Sqrt2) * Math.Min(dx, dy);
        }

        /// <summary>O trecho p-q precisa de travessia se as duas formas octilineares cruzam a costa.</summary>
        public static bool NeedsCrossing(Point p, Point q, Segment[] water)
        {
            if (water == null || water.Length == 0) return false;
            double dx = q.X - p.X, dy = q.Y - p.Y;
            double m = Math.Min(Math.Abs(dx), Math.Abs(dy));
            var diag = new Point(m * Math.Sign(dx), m * Math.Sign(dy));
            var c1 = new Point(p.X + diag.X, p.Y + diag.Y); // diagonal primeiro
            var c2 = new Point(q.X - diag.X, q.Y - diag.Y); // reta primeiro
            bool first = CrossesWater(p, c1, water) || CrossesWater(c1, q, water);
            if (!first) return false;
            return CrossesWater(p, c2, water) || CrossesWater(c2, q, water);
        }

        private static bool CrossesWater(Point a, Point b, Segment[] water)
        {
            for (int i = 0; i < water.Length; i++)
                if (SegmentsCross(a, b, water[i].A, water[i].B)) return true;
            return false;
        }

        /// <summary>Interseccao propria (toque nas pontas nao conta).</summary>
        private static bool SegmentsCross(Point a, Point b, Point c, Point d)
        {
            double d1 = Cross(c, d, a), d2 = Cross(c, d, b);
            double d3 = Cross(a, b, c), d4 = Cross(a, b, d);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0))
                && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }

        private static double Cross(Point o, Point a, Point b)
        {
            return (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        }
    }
}
