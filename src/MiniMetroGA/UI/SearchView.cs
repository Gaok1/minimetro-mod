namespace MiniMetroGA.UI
{
    using System;
    using System.Collections.Generic;
    using MiniMetroGA.Optimizer.Algorithms;
    using MiniMetroGA.Optimizer.Model;
    using UnityEngine;

    /// <summary>
    /// Aba "Busca": mostra a populacao do AG procurando, nao so o melhor.
    ///
    ///   - mapa de calor: cada trecho com espessura e tinta proporcionais a
    ///     fracao da populacao que o usa, a melhor rede colorida por cima;
    ///   - nuvem de fitness: a distribuicao da populacao em cada geracao;
    ///   - diversidade e taxa de sucesso dos filhos por operador.
    ///
    /// Desenha na GPU (<see cref="GpuCanvas"/>) no <see cref="Render"/>, chamado
    /// do Update; o <see cref="Draw"/> (OnGUI) so exibe as texturas e mede a
    /// largura disponivel, para a textura ter o tamanho exato do card.
    /// </summary>
    public sealed class SearchView : IDisposable
    {
        private const int HeatH = 340, CloudH = 170, LineH = 90;
        private const float MinRedraw = 0.1f;

        private static readonly Color Paper = new Color(0.965f, 0.957f, 0.937f, 1f);
        private static readonly Color GridCol = new Color(0.894f, 0.882f, 0.855f, 1f);
        private static readonly Color Ink = new Color(0.17f, 0.17f, 0.17f, 1f);
        private static readonly Color Dead = new Color(0.86f, 0.22f, 0.17f, 1f);
        private static readonly Color BestCol = new Color(0.20f, 0.62f, 0.33f, 1f);
        private static readonly Color CloudCol = new Color(0.93f, 0.56f, 0.07f, 1f);
        public static readonly Color DiversityCol = new Color(0.13f, 0.45f, 0.78f, 1f);
        public static readonly Color CrossoverCol = new Color(0.71f, 0.36f, 0.75f, 1f);
        public static readonly Color MutationCol = new Color(0.93f, 0.56f, 0.07f, 1f);

        private readonly GpuCanvas _heat = new GpuCanvas(512, HeatH);
        private readonly GpuCanvas _cloud = new GpuCanvas(512, CloudH);
        private readonly GpuCanvas _div = new GpuCanvas(512, LineH);
        private readonly GpuCanvas _succ = new GpuCanvas(512, LineH);

        public bool OverlayBest = true;
        public bool LogScale;

        // largura medida no ultimo Repaint (o Render, no Update, usa a do frame anterior)
        private float _width = 512f;
        private float _lastRedraw = -1f;
        private int _drawnKey;

        // o que os graficos desenharam, para os rotulos do OnGUI
        private float _cloudLo, _cloudHi, _succMax = 1f;
        private float _lastCx = float.NaN, _lastMut = float.NaN;
        private bool _drewAnything;

        private readonly List<Edge> _edges = new List<Edge>();

        // replay: o AG costuma acabar antes de dar para ver, entao cada execucao
        // nova se reproduz sozinha a partir da geracao 0 (~8 s); o slider escolhe
        private GeneticAlgorithm _seenGa;
        private bool _replay, _playing;
        private float _pos;               // indice (fracionario) em Trace.Frames
        private const float PlaySeconds = 8f;

        /// <summary>Geracao mostrada (-1 = ao vivo, a ultima).</summary>
        private int ShownGeneration(SearchTrace tr)
        {
            if (!_replay || tr.Frames.Count == 0) return -1;
            int i = Mathf.Clamp(Mathf.FloorToInt(_pos), 0, tr.Frames.Count - 1);
            return tr.Frames[i].Generation;
        }

        private struct Edge
        {
            public int A, B;
            public float Share;
        }

        // ==================================================================
        // Update: desenho na GPU
        // ==================================================================

        public void Render(GeneticAlgorithm ga, Problem prob, Color32[] palette, bool running)
        {
            if (ga == null || ga.Trace == null || prob == null) return;
            if (!GpuCanvas.Available) return;
            var tr = ga.Trace;

            if (!ReferenceEquals(ga, _seenGa)) { _seenGa = ga; _replay = _playing = true; _pos = 0f; }
            Advance(tr, running);

            int w = Mathf.Max(64, Mathf.RoundToInt(_width));
            bool resized = _heat.Resize(w, HeatH) | _cloud.Resize(w, CloudH) | _div.Resize(w, LineH) | _succ.Resize(w, LineH);

            int shown = ShownGeneration(tr);
            int key = tr.Version * 31 + (OverlayBest ? 1 : 0) + (LogScale ? 2 : 0) + ga.GetHashCode() * 7 + (shown + 2) * 131;
            if (!resized && key == _drawnKey && _drewAnything) return;
            if (!resized && Time.unscaledTime - _lastRedraw < MinRedraw) return;
            _lastRedraw = Time.unscaledTime;
            _drawnKey = key;

            var frame = shown < 0 ? tr.LiveFrame() : tr.FrameAt(shown);
            var best = shown < 0 ? ga.Best : tr.BestAt(shown);
            DrawHeat(prob, frame, best, palette);
            DrawCloud(tr, ga.BestHistory, ga.Parameters.Generations, ga.Evaluator.Weights.InfeasibleBase, shown);
            DrawDiversity(tr, ga.Parameters.Generations, shown);
            DrawSuccess(tr, ga.Parameters.Generations, shown);
            _drewAnything = true;
        }

        private void Advance(SearchTrace tr, bool running)
        {
            if (!_playing) return;
            int nf = tr.Frames.Count;
            if (nf == 0) return;
            // velocidade fixa pelo total planejado: a reproducao dura ~PlaySeconds
            float total = Mathf.Max(nf, (_seenGa.Parameters.Generations + 1f) / tr.FrameStride);
            _pos += Time.unscaledDeltaTime * Mathf.Max(6f, total / PlaySeconds);
            if (_pos < nf - 1) return;
            _pos = nf - 1;
            if (!running) { _playing = false; _replay = false; } // chegou ao fim: fica ao vivo (o ultimo)
        }

        // ------------------------------------------------------------------
        private void DrawHeat(Problem prob, SearchTrace.EdgeFrame frame, Network best, Color32[] palette)
        {
            var cv = _heat;
            if (!cv.Begin(Paper)) return;
            try
            {
                if (prob.N == 0) return;
                float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
                for (int i = 0; i < prob.N; i++)
                {
                    float px = (float)prob.Stations[i].X, py = (float)prob.Stations[i].Y;
                    if (px < minX) minX = px; if (px > maxX) maxX = px;
                    if (py < minY) minY = py; if (py > maxY) maxY = py;
                }
                float spanX = Mathf.Max(1f, maxX - minX), spanY = Mathf.Max(1f, maxY - minY);
                const float pad = 14f;
                float scale = (Mathf.Min(cv.Width, cv.Height) - 2f * pad) / Mathf.Max(spanX, spanY);
                float offX = (cv.Width - spanX * scale) * 0.5f;
                float offY = (cv.Height - spanY * scale) * 0.5f;
                var sx = new float[prob.N];
                var sy = new float[prob.N];
                for (int i = 0; i < prob.N; i++)
                {
                    sx[i] = ((float)prob.Stations[i].X - minX) * scale + offX;
                    // Y do jogo cresce para cima; a tela, para baixo
                    sy[i] = cv.Height - (((float)prob.Stations[i].Y - minY) * scale + offY);
                }

                // trechos fracos primeiro, para os fortes ficarem por cima
                _edges.Clear();
                if (frame != null)
                {
                    int n = prob.N;
                    for (int i = 0; i < frame.Index.Length; i++)
                    {
                        int a = frame.Index[i] / n, b = frame.Index[i] % n;
                        if (a >= n || b >= n || frame.Share[i] < 0.004f) continue;
                        _edges.Add(new Edge { A = a, B = b, Share = frame.Share[i] });
                    }
                }
                _edges.Sort((x, y) => x.Share.CompareTo(y.Share));
                for (int e = 0; e < _edges.Count; e++)
                {
                    var ed = _edges[e];
                    float s = ed.Share;
                    var c = Ink;
                    c.a = 0.07f + 0.78f * s;
                    cv.Line(sx[ed.A], sy[ed.A], sx[ed.B], sy[ed.B], 1.1f + 6.5f * s, c);
                }

                bool[] served = best != null ? best.ServedStations(prob.N) : null;
                if (OverlayBest && best != null)
                {
                    if (palette == null || palette.Length == 0) palette = Plot.LinePalette;
                    int built = 0;
                    for (int l = 0; l < best.Lines.Length; l++)
                    {
                        var route = best.Lines[l];
                        if (route.Count < 2) continue;
                        Color col = palette[built++ % palette.Length];
                        col.a = 0.95f;
                        for (int k = 0; k + 1 < route.Count; k++)
                            cv.Line(sx[route[k]], sy[route[k]], sx[route[k + 1]], sy[route[k + 1]], 2.6f, col, true);
                    }
                }

                for (int i = 0; i < prob.N; i++)
                {
                    float r = prob.Shape[i] >= 3 ? 6f : 5f;
                    bool ok = served == null || served[i];
                    cv.Station(sx[i], sy[i], r, 2f, ok ? Ink : Dead, Color.white);
                }
            }
            finally { cv.End(); }
        }

        // ------------------------------------------------------------------
        private static readonly Color MarkerCol = new Color(0.17f, 0.17f, 0.17f, 0.55f);

        /// <summary>Linha vertical na geracao do replay.</summary>
        private static void Marker(GpuCanvas cv, int shown, int n, int totalGens)
        {
            if (shown < 0) return;
            float xMax = Mathf.Max(1, Mathf.Max(n - 1, totalGens));
            float x = X(shown, xMax, cv.Width);
            cv.Rect(x - 0.75f, 0f, 1.5f, cv.Height, MarkerCol);
        }

        private void DrawCloud(SearchTrace tr, List<double> bestHist, int totalGens, double infeasibleBase, int shown)
        {
            var cv = _cloud;
            if (!cv.Begin(Paper)) return;
            try
            {
                cv.Grid(4, 4, GridCol);
                int n = tr.Quantiles.Count;
                if (n == 0) return;
                Marker(cv, shown, n, totalGens);

                // faixa: do menor valor ao maior percentil 95 (os piores aleatorios da
                // geracao 0 achatariam tudo); acima disso, o ponto fica colado no topo
                float lo = float.MaxValue, hi = float.MinValue;
                for (int g = 0; g < n; g++)
                {
                    var q = tr.Quantiles[g];
                    if (q.Length == 0) continue;
                    lo = Mathf.Min(lo, V(q[0]));
                    hi = Mathf.Max(hi, V(q[Mathf.Min(q.Length - 1, (int)(q.Length * 0.95f))]));
                }
                for (int g = 0; g < bestHist.Count; g++)
                    if (bestHist[g] < infeasibleBase) lo = Mathf.Min(lo, V((float)bestHist[g]));
                if (lo == float.MaxValue) return;
                if (hi - lo < 1e-6f) hi = lo + 1f;
                float padv = (hi - lo) * 0.04f;
                lo -= padv; hi += padv;
                _cloudLo = Inv(lo); _cloudHi = Inv(hi);

                float xMax = Mathf.Max(1, Mathf.Max(n - 1, totalGens));
                int stride = Mathf.Max(1, Mathf.CeilToInt(n / (cv.Width / 2f)));
                var dot = CloudCol;
                dot.a = 0.22f;
                for (int g = 0; g < n; g += stride)
                {
                    float x = X(g, xMax, cv.Width);
                    var q = tr.Quantiles[g];
                    // quadradinho de 3px: 6 vertices contra 18 do disco, e com MSAA nem se nota
                    for (int k = 0; k < q.Length; k++)
                        cv.Rect(x - 1.5f, Y(V(q[k]), lo, hi, cv.Height) - 1.5f, 3f, 3f, dot);
                }

                float px = 0f, py = 0f;
                bool has = false;
                for (int g = 0; g < bestHist.Count; g += stride)
                {
                    int gi = Mathf.Min(g, bestHist.Count - 1);
                    if (bestHist[gi] >= infeasibleBase) { has = false; continue; }
                    float x = X(gi, xMax, cv.Width), y = Y(V((float)bestHist[gi]), lo, hi, cv.Height);
                    if (has) cv.Line(px, py, x, y, 2.2f, BestCol, true);
                    px = x; py = y; has = true;
                }
                int last = bestHist.Count - 1;
                if (has && last >= 0 && bestHist[last] < infeasibleBase)
                {
                    float x = X(last, xMax, cv.Width), y = Y(V((float)bestHist[last]), lo, hi, cv.Height);
                    cv.Line(px, py, x, y, 2.2f, BestCol, true);
                    cv.Disc(x, y, 3.5f, BestCol);
                }
            }
            finally { cv.End(); }
        }

        private float V(float f) { return LogScale ? Mathf.Log10(Mathf.Max(1e-4f, f)) : f; }
        private float Inv(float v) { return LogScale ? Mathf.Pow(10f, v) : v; }

        private static float X(int g, float xMax, int width) { return 3f + g / xMax * (width - 6f); }

        private static float Y(float v, float lo, float hi, int height)
        {
            float t = Mathf.Clamp01((v - lo) / (hi - lo));
            return 4f + (1f - t) * (height - 8f);
        }

        // ------------------------------------------------------------------
        private void DrawDiversity(SearchTrace tr, int totalGens, int shown)
        {
            var cv = _div;
            if (!cv.Begin(Paper)) return;
            try
            {
                cv.Grid(4, 4, GridCol);
                Marker(cv, shown, tr.Diversity.Count, totalGens);
                Series(cv, tr.Diversity, 1, totalGens, 1f, DiversityCol, true);
            }
            finally { cv.End(); }
        }

        private void DrawSuccess(SearchTrace tr, int totalGens, int shown)
        {
            var cv = _succ;
            if (!cv.Begin(Paper)) return;
            try
            {
                cv.Grid(4, 4, GridCol);
                int n = tr.CrossoverSuccess.Count;
                Marker(cv, shown, n, totalGens);
                // taxas por geracao sao ruidosas: media movel com janela proporcional
                int win = Mathf.Clamp(n / 40, 1, 25);
                var cx = Smooth(tr.CrossoverSuccess, win);
                var mu = Smooth(tr.MutationSuccess, win);
                float max = 0.05f;
                for (int i = 0; i < n; i++)
                {
                    if (!float.IsNaN(cx[i])) max = Mathf.Max(max, cx[i]);
                    if (!float.IsNaN(mu[i])) max = Mathf.Max(max, mu[i]);
                }
                _succMax = Mathf.Min(1f, Mathf.Ceil(max * 1.15f * 20f) / 20f); // degraus de 5%
                Series(cv, mu, 1, totalGens, _succMax, MutationCol, false);
                Series(cv, cx, 1, totalGens, _succMax, CrossoverCol, false);
                _lastCx = LastValid(cx);
                _lastMut = LastValid(mu);
            }
            finally { cv.End(); }
        }

        /// <summary>Linha de uma serie em [0, yMax]; NaN quebra a linha. Area opcional embaixo.</summary>
        private static void Series(GpuCanvas cv, List<float> s, int first, int totalGens, float yMax, Color col, bool area)
        {
            int n = s.Count;
            if (n <= first) return;
            float xMax = Mathf.Max(1, Mathf.Max(n - 1, totalGens));
            int stride = Mathf.Max(1, Mathf.CeilToInt(n / (cv.Width / 2f)));
            var fill = col;
            fill.a = 0.14f;
            float px = 0f, py = 0f, bottom = cv.Height - 4f;
            bool has = false;
            for (int g = first; g < n; g += stride)
            {
                float v = s[g];
                if (float.IsNaN(v)) { has = false; continue; }
                float x = X(g, xMax, cv.Width), y = Y(v, 0f, yMax, cv.Height);
                if (has)
                {
                    if (area)
                    {
                        // area ate a base: um retangulo por passo, na altura media do trecho
                        float mid = (py + y) * 0.5f;
                        cv.Rect(px, mid, x - px, bottom - mid, fill);
                    }
                    cv.Line(px, py, x, y, 2f, col, true);
                }
                px = x; py = y; has = true;
            }
        }

        private static List<float> Smooth(List<float> s, int win)
        {
            // somas acumuladas (Queue<> foi stripada do mscorlib do jogo)
            int n = s.Count;
            var sum = new double[n + 1];
            var cnt = new int[n + 1];
            for (int i = 0; i < n; i++)
            {
                bool ok = !float.IsNaN(s[i]);
                sum[i + 1] = sum[i] + (ok ? s[i] : 0f);
                cnt[i + 1] = cnt[i] + (ok ? 1 : 0);
            }
            var o = new List<float>(n);
            for (int i = 0; i < n; i++)
            {
                int from = Math.Max(0, i + 1 - win);
                int c = cnt[i + 1] - cnt[from];
                o.Add(c > 0 ? (float)((sum[i + 1] - sum[from]) / c) : float.NaN);
            }
            return o;
        }

        private static float LastValid(List<float> s)
        {
            for (int i = s.Count - 1; i >= 0; i--) if (!float.IsNaN(s[i])) return s[i];
            return float.NaN;
        }

        // ==================================================================
        // OnGUI: exibe
        // ==================================================================

        public void Draw(GeneticAlgorithm ga, bool running)
        {
            if (ga == null || ga.Trace == null)
            {
                Widgets.BeginCard("Busca");
                GUILayout.Label("Rode o AG (F10): aqui aparece a populacao procurando, geracao a geracao.", Theme.Dim);
                Widgets.EndCard();
                return;
            }
            if (!GpuCanvas.Available)
            {
                Widgets.BeginCard("Busca");
                GUILayout.Label("Sem shader de GPU no build do jogo: os graficos da busca ficam desligados (ver log).", Theme.Dim);
                Widgets.EndCard();
                return;
            }
            var tr = ga.Trace;
            int P = ga.Parameters.PopulationSize;

            int shown = ShownGeneration(tr);
            var frame = shown < 0 ? tr.LiveFrame() : tr.FrameAt(shown);

            Widgets.BeginCard("Onde a populacao procura");
            var hr = Show(_heat, HeatH);
            CornerText(hr, shown < 0 ? "geracao " + ga.Generation + (running ? " (ao vivo)" : "") : "geracao " + shown + " (replay)", true);

            GUILayout.BeginHorizontal();
            if (Widgets.Button(_playing ? "Pausar" : "Reproduzir a busca", _playing ? Theme.Warn : Theme.Accent, 28f))
            {
                if (_playing) _playing = false;
                else
                {
                    // do inicio se estava ao vivo ou no fim; senao continua de onde parou
                    if (!_replay || _pos >= tr.Frames.Count - 1) _pos = 0f;
                    _replay = _playing = true;
                }
            }
            GUI.enabled = _replay;
            if (Widgets.Button("Ao vivo / final", Theme.Card, 28f)) { _replay = _playing = false; }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (tr.Frames.Count > 1)
            {
                int cur = _replay ? Mathf.Clamp(Mathf.FloorToInt(_pos), 0, tr.Frames.Count - 1) : tr.Frames.Count - 1;
                int pick = Widgets.SliderRowInt("Quadro do replay", cur, 0, tr.Frames.Count - 1, Theme.Accent2);
                if (pick != cur) { _replay = true; _playing = false; _pos = pick; }
            }

            OverlayBest = Widgets.Toggle(OverlayBest, "mostrar por cima a melhor rede daquele momento");
            GUILayout.Label("traco mais grosso e escuro = mais individuos usam aquele trecho", Theme.Dim);
            if (tr.FrameStride > 1) GUILayout.Label("replay guarda 1 de cada " + tr.FrameStride + " geracoes", Theme.Dim);
            Widgets.Field("Geracao", ga.Generation + " / " + ga.Parameters.Generations + (running ? "" : "  (parado)"));
            Widgets.Field("Trechos distintos na populacao", frame != null ? frame.Index.Length.ToString() : "-");
            Widgets.Field("Redes validas (agora)", tr.ValidCount + " / " + P);
            Widgets.EndCard();

            Widgets.BeginCard("Fitness de cada individuo");
            var r = Show(_cloud, CloudH);
            Corner(r, _cloudHi, true);
            Corner(r, _cloudLo, false);
            LogScale = Widgets.Toggle(LogScale, "escala logaritmica");
            GUILayout.Label("laranja = individuos (ate " + SearchTrace.MaxQuantiles + " quantis por geracao)    verde = melhor ate agora", Theme.Dim);
            Widgets.EndCard();

            Widgets.BeginCard("Diversidade da populacao");
            var rd = Show(_div, LineH);
            CornerText(rd, "100%", true);
            CornerText(rd, "0%", false);
            float div = tr.Diversity.Count > 0 ? tr.Diversity[tr.Diversity.Count - 1] : 0f;
            Widgets.Field("Agora", string.Format("{0:P0}", div), div < 0.05f ? Theme.Warn : Theme.Accent2);
            GUILayout.Label("fracao media dos trechos que dois individuos nao tem em comum; perto de 0 = convergiu (mais mutacao ajuda)", Theme.Dim);
            Widgets.EndCard();

            Widgets.BeginCard("Filhos melhores que o pai");
            var rs = Show(_succ, LineH);
            CornerText(rs, string.Format("{0:P0}", _succMax), true);
            CornerText(rs, "0%", false);
            Widgets.Field("Crossover (roxo)", float.IsNaN(_lastCx) ? "-" : string.Format("{0:P1}", _lastCx), CrossoverCol);
            Widgets.Field("So mutacao (laranja)", float.IsNaN(_lastMut) ? "-" : string.Format("{0:P1}", _lastMut), MutationCol);
            GUILayout.Label("media movel; crossover compara com o melhor dos dois pais", Theme.Dim);
            Widgets.EndCard();
        }

        private Rect Show(GpuCanvas cv, float height)
        {
            var r = GUILayoutUtility.GetRect(10f, height, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint) return r;
            if (r.width > 32f) _width = r.width;
            if (cv.Texture != null)
            {
                // a textura tem a largura do card; se ainda nao reagiu a um resize, encaixa
                Theme.Blit(r, cv.Texture, Color.white, ScaleMode.StretchToFill, false);
            }
            else Theme.Fill(r, Paper);
            Theme.Frame(r, Theme.Edge);
            return r;
        }

        private static void Corner(Rect r, float v, bool top)
        {
            if (v == 0f || float.IsNaN(v) || float.IsInfinity(v)) return;
            CornerText(r, v.ToString("N3"), top);
        }

        private static void CornerText(Rect r, string text, bool top)
        {
            var lr = new Rect(r.x + 4f, top ? r.y + 1f : r.yMax - 17f, 120f, 16f);
            GUI.Label(lr, text, Theme.Dim);
        }

        public void Dispose()
        {
            _heat.Dispose();
            _cloud.Dispose();
            _div.Dispose();
            _succ.Dispose();
        }
    }
}
