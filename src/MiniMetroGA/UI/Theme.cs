using UnityEngine;

namespace MiniMetroGA.UI
{
    /// <summary>
    /// Paleta, texturas e estilos do mod, no visual do Mini Metro: papel claro,
    /// cartoes brancos de cantos redondos, texto grafite e as cores das linhas do
    /// metro como destaque; controles desenhados como estacoes (circulos).
    ///
    /// Regra de ouro deste arquivo: NAO construir RectOffset e NAO mexer em
    /// padding/border/margin. O stripping do jogo removeu o ctor de 4 argumentos
    /// e os setters de RectOffset, entao todo estilo aqui nasce como copia de um
    /// estilo do GUI.skin (que ja vem com espacamentos validos) e so troca cor,
    /// tamanho, alinhamento e a textura de fundo (feita aqui, do tamanho da borda
    /// 9-slice que o skin ja tem). Ver "Managed stripping - o problema central" no vault.
    /// </summary>
    public static class Theme
    {
        // ---- paleta (cores de linha do jogo + papel) ----
        public static readonly Color Bg = new Color(0.965f, 0.957f, 0.937f, 1f);     // papel do mapa
        public static readonly Color Card = new Color(1f, 1f, 1f, 1f);
        public static readonly Color CardAlt = new Color(0.925f, 0.918f, 0.900f, 1f);
        public static readonly Color Accent = new Color(0.20f, 0.62f, 0.33f);   // linha verde
        public static readonly Color Accent2 = new Color(0.13f, 0.45f, 0.78f);  // linha azul
        public static readonly Color Warn = new Color(0.93f, 0.56f, 0.07f);     // linha laranja
        public static readonly Color Danger = new Color(0.86f, 0.22f, 0.17f);   // linha vermelha
        public static readonly Color Yellow = new Color(0.98f, 0.76f, 0.11f);   // linha amarela
        public static readonly Color Text = new Color(0.17f, 0.17f, 0.17f);
        public static readonly Color TextDim = new Color(0.47f, 0.47f, 0.46f);
        public static readonly Color Track = new Color(0.85f, 0.84f, 0.82f);
        public static readonly Color Edge = new Color(0.83f, 0.82f, 0.80f, 1f);       // contorno opaco

        /// <summary>Cores de linha, na ordem em que o jogo costuma distribui-las.</summary>
        public static readonly Color[] Lines = { Danger, Yellow, Accent2, Accent, Warn, new Color(0.55f, 0.32f, 0.65f) };

        // ---- estilos ----
        public static GUIStyle Title, Header, Label, Dim, Mono, Value, Center, Chip, Card9, Btn, BtnInk;

        private static bool _ready;
        private static Texture2D _white, _soft, _circle;

        /// <summary>Textura 1x1 branca propria. Serve de base para tudo que e pintado na mao.</summary>
        public static Texture2D White
        {
            get { EnsureTextures(); return _white; }
        }

        /// <summary>Gradiente vertical leve (mantido para quem ainda pinta volume).</summary>
        public static Texture2D Soft
        {
            get { EnsureTextures(); return _soft; }
        }

        /// <summary>Circulo branco com borda suavizada: estacoes, botoes redondos e cantos.</summary>
        public static Texture2D CircleTex
        {
            get { EnsureTextures(); return _circle; }
        }

        private static void EnsureTextures()
        {
            if (_white != null) return;

            _white = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _white.SetPixel(0, 0, Color.white);
            _white.Apply(false);
            _white.hideFlags = HideFlags.HideAndDontSave;

            const int s = 16;
            _soft = new Texture2D(s, s, TextureFormat.RGBA32, false);
            var px = new Color32[s * s];
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float t = 1f - (y / (float)(s - 1)) * 0.10f;
                    byte v = (byte)Mathf.Clamp(Mathf.RoundToInt(255f * t), 0, 255);
                    px[y * s + x] = new Color32(v, v, v, 255);
                }
            }
            _soft.SetPixels32(px);
            _soft.Apply(false);
            _soft.filterMode = FilterMode.Bilinear;
            _soft.hideFlags = HideFlags.HideAndDontSave;

            _circle = Rounded(64, 32, 1f);
        }

        /// <summary>
        /// Retangulo branco (x <paramref name="shade"/>) de cantos redondos com
        /// borda suavizada. Com size = 2*radius vira um circulo.
        /// </summary>
        private static Texture2D Rounded(int size, int radius, float shade)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color32[size * size];
            byte v = (byte)Mathf.Clamp(Mathf.RoundToInt(255f * shade), 0, 255);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // distancia ao canto arredondado mais proximo (0 no miolo)
                    float cx = Mathf.Clamp(x + 0.5f, radius, size - radius);
                    float cy = Mathf.Clamp(y + 0.5f, radius, size - radius);
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(radius - d + 0.5f);
                    px[y * size + x] = new Color32(v, v, v, (byte)Mathf.RoundToInt(255f * a));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.HideAndDontSave;
            return tex;
        }

        /// <summary>Fundo 9-slice do tamanho da borda que o estilo do skin ja tem.</summary>
        private static Texture2D RoundedFor(GUIStyle style, float shade)
        {
            int l = style.border.left, r = style.border.right, t = style.border.top, b = style.border.bottom;
            int radius = Mathf.Min(Mathf.Min(l, r), Mathf.Min(t, b));
            int max = Mathf.Max(Mathf.Max(l, r), Mathf.Max(t, b));
            if (radius < 2) return Rounded(8, 0, shade);
            return Rounded(2 * max + 2, radius, shade);
        }

        private static void SetBackgrounds(GUIStyle st, Color text)
        {
            st.normal.background = RoundedFor(st, 1f);
            st.hover.background = RoundedFor(st, 0.93f);
            st.active.background = RoundedFor(st, 0.84f);
            st.focused.background = st.normal.background;
            st.onNormal.background = st.active.background;
            st.onHover.background = st.active.background;
            st.onActive.background = st.active.background;
            st.normal.textColor = text;
            st.hover.textColor = text;
            st.active.textColor = text;
            st.focused.textColor = text;
        }

        public static void Ensure()
        {
            if (_ready) return;
            EnsureTextures();

            Title = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 15 };
            Title.normal.textColor = Text;

            Header = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 11 };
            Header.normal.textColor = TextDim;

            Label = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = false };
            Label.normal.textColor = Text;

            Dim = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = true };
            Dim.normal.textColor = TextDim;

            Mono = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = false };
            Mono.normal.textColor = Text;

            Value = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.MiddleRight, fontStyle = FontStyle.Bold };
            Value.normal.textColor = Accent2;

            Center = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.MiddleCenter };
            Center.normal.textColor = Text;

            Chip = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            Chip.normal.textColor = Text;

            Card9 = new GUIStyle(GUI.skin.box);
            Card9.normal.background = RoundedFor(Card9, 1f);

            // botao claro (texto grafite) e botao de cor de linha (texto branco)
            Btn = new GUIStyle(GUI.skin.button) { fontSize = 12, fontStyle = FontStyle.Bold };
            SetBackgrounds(Btn, Text);
            BtnInk = new GUIStyle(GUI.skin.button) { fontSize = 12, fontStyle = FontStyle.Bold };
            SetBackgrounds(BtnInk, Color.white);

            GameFont.TryApply(Title, Header, Label, Dim, Mono, Value, Center, Chip, Btn, BtnInk);
            _ready = true;
        }

        // Bordas zeradas, criadas uma vez. Ver Blit() para o porque de existirem.
        private static readonly Vector4 NoBorder = new Vector4(0f, 0f, 0f, 0f);

        /// <summary>
        /// UNICO caminho de desenho de textura do mod.
        ///
        /// GUI.DrawTexture(rect, tex) parece inofensivo mas delega ate a sobrecarga
        /// que faz `Vector4.one * borderWidth`, e Vector4.one/op_Multiply foram
        /// removidos do CoreModule pelo stripping. A sobrecarga que recebe os dois
        /// Vector4 prontos e publica e nao passa por aquela linha, entao e por ela
        /// que tudo aqui desenha.
        /// </summary>
        public static void Blit(Rect r, Texture tex, Color c, ScaleMode mode = ScaleMode.StretchToFill, bool alphaBlend = true)
        {
            GUI.DrawTexture(r, tex, mode, alphaBlend, 0f, c, NoBorder, NoBorder);
        }

        public static void Fill(Rect r, Color c)
        {
            Blit(r, White, c);
        }

        public static void Fill(Rect r, Color c, Texture2D tex)
        {
            Blit(r, tex, c);
        }

        /// <summary>Moldura de 1px desenhada com quatro retangulos.</summary>
        public static void Frame(Rect r, Color c, float w = 1f)
        {
            Fill(new Rect(r.x, r.y, r.width, w), c);
            Fill(new Rect(r.x, r.yMax - w, r.width, w), c);
            Fill(new Rect(r.x, r.y, w, r.height), c);
            Fill(new Rect(r.xMax - w, r.y, w, r.height), c);
        }

        public static void Circle(Rect r, Color c)
        {
            Blit(r, CircleTex, c);
        }

        /// <summary>Estacao: anel de cor <paramref name="ring"/> com miolo <paramref name="fill"/>.</summary>
        public static void Station(Vector2 center, float d, float thickness, Color ring, Color fill)
        {
            Circle(new Rect(center.x - d * 0.5f, center.y - d * 0.5f, d, d), ring);
            float i = d - 2f * thickness;
            if (i > 0f) Circle(new Rect(center.x - i * 0.5f, center.y - i * 0.5f, i, i), fill);
        }

        /// <summary>
        /// Retangulo de cantos redondos, montado com quatro circulos e dois
        /// retangulos. So para cores opacas: as partes se sobrepoem no miolo.
        /// </summary>
        public static void RoundRect(Rect r, float radius, Color c)
        {
            radius = Mathf.Min(radius, Mathf.Min(r.width, r.height) * 0.5f);
            float d = radius * 2f;
            Fill(new Rect(r.x + radius, r.y, r.width - d, r.height), c);
            Fill(new Rect(r.x, r.y + radius, r.width, r.height - d), c);
            Circle(new Rect(r.x, r.y, d, d), c);
            Circle(new Rect(r.xMax - d, r.y, d, d), c);
            Circle(new Rect(r.x, r.yMax - d, d, d), c);
            Circle(new Rect(r.xMax - d, r.yMax - d, d, d), c);
        }

        /// <summary>Cartao com contorno fino: o contorno e um RoundRect 1px maior por baixo.</summary>
        public static void Panel(Rect r, float radius, Color fill, Color edge)
        {
            RoundRect(new Rect(r.x - 1f, r.y - 1f, r.width + 2f, r.height + 2f), radius + 1f, edge);
            RoundRect(r, radius, fill);
        }

        /// <summary>Fileira de faixas nas cores das linhas, a assinatura visual do painel.</summary>
        public static void LineStripes(Rect r)
        {
            float w = r.width / Lines.Length;
            for (int i = 0; i < Lines.Length; i++)
                Fill(new Rect(r.x + i * w, r.y, w + 0.5f, r.height), Lines[i]);
        }

        public static bool IsNeutral(Color c)
        {
            return c == Card || c == CardAlt || c == Bg;
        }
    }
}
