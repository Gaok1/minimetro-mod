namespace MiniMetroGA.UI
{
    using System;
    using UnityEngine;
    using UnityEngine.Experimental.Rendering;

    /// <summary>
    /// Desenho na placa de video: triangulos em modo imediato (GL) numa
    /// RenderTexture com MSAA, que o IMGUI so exibe como textura (assim o
    /// recorte do scroll continua valendo). Diferente do <see cref="Plot"/>
    /// (pixel a pixel na CPU), aguenta milhares de tracos semitransparentes
    /// com antialiasing por frame.
    ///
    /// Uso: <c>if (cv.Begin(fundo)) { cv.Line(...); cv.Disc(...); cv.End(); }</c>.
    /// Coordenadas em pixels da textura, origem no canto superior esquerdo.
    /// Chamar fora do OnGUI (no Update), para nao mexer no alvo do IMGUI.
    /// </summary>
    public sealed class GpuCanvas : IDisposable
    {
        private const int GlTriangles = 4;     // GL.TRIANGLES (as constantes foram stripadas)
        private const int MaxBatchVerts = 60000;

        public int Width { get; private set; }
        public int Height { get; private set; }
        private readonly int _msaa;
        private RenderTexture _rt;
        private RenderTexture _prev;
        private bool _open;
        private int _verts;

        private static Material _mat;
        private static bool _matTried;
        private static bool _linear;

        public GpuCanvas(int width, int height, int msaa = 4)
        {
            Width = width;
            Height = height;
            _msaa = msaa;
        }

        /// <summary>Troca o tamanho (a textura e recriada no proximo Begin). Verdadeiro se mudou.</summary>
        public bool Resize(int width, int height)
        {
            width = Mathf.Clamp(width, 16, 4096);
            height = Mathf.Clamp(height, 16, 4096);
            if (width == Width && height == Height) return false;
            if (_open) End();
            if (_rt != null) { UnityEngine.Object.Destroy(_rt); _rt = null; }
            Width = width;
            Height = height;
            return true;
        }

        /// <summary>A textura para exibir (null antes do primeiro desenho ou sem GPU).</summary>
        public Texture Texture { get { return _rt; } }

        /// <summary>Falso se nenhum shader de cor por vertice veio no build do jogo.</summary>
        public static bool Available { get { return EnsureMaterial(); } }

        private static bool EnsureMaterial()
        {
            if (_mat != null) return true;
            if (_matTried) return false;
            _matTried = true;
            // Internal-Colored e o shader do exemplo de GL da Unity; os outros sao
            // reservas que tambem usam a cor do vertice e misturam por alpha
            foreach (var name in new[] { "Hidden/Internal-Colored", "Sprites/Default", "UI/Default" })
            {
                try
                {
                    var sh = Shader.Find(name);
                    if (sh == null || !sh.isSupported) continue;
                    _mat = new Material(sh);
                    _mat.hideFlags = HideFlags.HideAndDontSave;
                    _mat.SetFloat("_SrcBlend", 5f);   // BlendMode.SrcAlpha
                    _mat.SetFloat("_DstBlend", 10f);  // BlendMode.OneMinusSrcAlpha
                    _mat.SetFloat("_Cull", 0f);
                    _mat.SetFloat("_ZWrite", 0f);
                    _mat.SetFloat("_ZTest", 8f);      // Always
                    _linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
                    Log.Info("GpuCanvas: shader " + name + (_linear ? " (espaco linear)" : ""));
                    return true;
                }
                catch (Exception e) { Log.Warn("GpuCanvas: shader " + name + " falhou: " + e.Message); }
            }
            Log.Warn("GpuCanvas: nenhum shader de cor por vertice; graficos da busca desligados.");
            return false;
        }

        private void EnsureTexture()
        {
            if (_rt != null) return;
            var desc = new RenderTextureDescriptor(Width, Height,
                SystemInfo.GetGraphicsFormat(DefaultFormat.LDR), (GraphicsFormat)0);
            desc.msaaSamples = Math.Max(1, _msaa);
            _rt = new RenderTexture(desc);
            _rt.hideFlags = HideFlags.HideAndDontSave;
            _rt.filterMode = FilterMode.Bilinear;
            _rt.wrapMode = TextureWrapMode.Clamp;
        }

        public bool Begin(Color background)
        {
            if (_open || !EnsureMaterial()) return false;
            EnsureTexture();
            _prev = RenderTexture.active;
            RenderTexture.active = _rt;
            GL.PushMatrix();
            GL.LoadPixelMatrix(0f, Width, Height, 0f);
            GL.Clear(true, true, Col(background), 1f);
            _mat.SetPass(0);
            GL.Begin(GlTriangles);
            _verts = 0;
            _open = true;
            return true;
        }

        public void End()
        {
            if (!_open) return;
            GL.End();
            GL.PopMatrix();
            RenderTexture.active = _prev;
            _prev = null;
            _open = false;
        }

        // ------------------------------------------------------------------
        // Primitivas (todas viram triangulos do mesmo lote)
        // ------------------------------------------------------------------

        private void Room(int verts)
        {
            if (_verts + verts <= MaxBatchVerts) return;
            GL.End();
            GL.Begin(GlTriangles);
            _verts = 0;
        }

        private void Tri(float x0, float y0, float x1, float y1, float x2, float y2)
        {
            GL.Vertex3(x0, y0, 0f);
            GL.Vertex3(x1, y1, 0f);
            GL.Vertex3(x2, y2, 0f);
        }

        public void Rect(float x, float y, float w, float h, Color c)
        {
            if (!_open) return;
            Room(6);
            GL.Color(Col(c));
            Tri(x, y, x + w, y, x + w, y + h);
            Tri(x, y, x + w, y + h, x, y + h);
            _verts += 6;
        }

        /// <summary>Segmento de espessura <paramref name="width"/> com pontas redondas opcionais.</summary>
        public void Line(float x0, float y0, float x1, float y1, float width, Color c, bool roundCaps = false)
        {
            if (!_open) return;
            float dx = x1 - x0, dy = y1 - y0;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4f) { if (roundCaps) Disc(x0, y0, width * 0.5f, c); return; }
            float h = width * 0.5f;
            float nx = -dy / len * h, ny = dx / len * h;
            Room(6);
            GL.Color(Col(c));
            Tri(x0 + nx, y0 + ny, x1 + nx, y1 + ny, x1 - nx, y1 - ny);
            Tri(x0 + nx, y0 + ny, x1 - nx, y1 - ny, x0 - nx, y0 - ny);
            _verts += 6;
            if (roundCaps)
            {
                Disc(x0, y0, h, c);
                Disc(x1, y1, h, c);
            }
        }

        public void Disc(float cx, float cy, float r, Color c)
        {
            if (!_open || r <= 0f) return;
            int seg = r < 2f ? 6 : r < 5f ? 10 : r < 10f ? 16 : 24;
            Room(seg * 3);
            GL.Color(Col(c));
            float step = (float)(Math.PI * 2.0 / seg);
            float px = cx + r, py = cy;
            for (int i = 1; i <= seg; i++)
            {
                float a = i * step;
                float qx = cx + r * (float)Math.Cos(a), qy = cy + r * (float)Math.Sin(a);
                Tri(cx, cy, px, py, qx, qy);
                px = qx; py = qy;
            }
            _verts += seg * 3;
        }

        /// <summary>Estacao no estilo do jogo: anel de cor <paramref name="ring"/> com miolo branco.</summary>
        public void Station(float cx, float cy, float r, float ringWidth, Color ring, Color fill)
        {
            Disc(cx, cy, r, ring);
            Disc(cx, cy, r - ringWidth, fill);
        }

        /// <summary>Grade de fundo com <paramref name="cols"/> x <paramref name="rows"/> celulas.</summary>
        public void Grid(int cols, int rows, Color c)
        {
            for (int i = 1; i < cols; i++) Rect(Mathf.Round(i * Width / (float)cols), 0f, 1f, Height, c);
            for (int j = 1; j < rows; j++) Rect(0f, Mathf.Round(j * Height / (float)rows), Width, 1f, c);
        }

        // as cores do mod sao pensadas em gama; num projeto linear o alvo sRGB as
        // recodifica, entao a cor do vertice precisa entrar ja linearizada
        private static Color Col(Color c)
        {
            if (!_linear) return c;
            var l = c.linear;
            l.a = c.a;
            return l;
        }

        public void Dispose()
        {
            if (_open) End();
            if (_rt != null) { UnityEngine.Object.Destroy(_rt); _rt = null; }
        }
    }
}
