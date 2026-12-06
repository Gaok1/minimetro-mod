namespace MiniMetroGA.UI
{
    using System.Collections.Generic;
    using MiniMetroGA.Control;
    using UnityEngine;

    /// <summary>
    /// Overlay sempre visivel no canto inferior esquerdo. Existe por dois motivos:
    /// lembrar quais teclas o mod usa (e piscar a tecla quando ela e apertada, para
    /// o jogador ver que o mod recebeu o comando) e mostrar o AG progredindo mesmo
    /// com o painel fechado.
    ///
    /// Desenha tudo em coordenadas absolutas de tela, sem GUILayout: overlay nao
    /// deve competir por espaco de layout com nada.
    /// </summary>
    public class Hud
    {
        public bool Visible = true;

        // preenchidos pelo ModBehaviour/GaWindow a cada frame
        public bool PanelOpen;
        public bool GamePaused;
        public bool HasGame;
        public SessionState State = SessionState.Idle;
        public int Generation, TotalGenerations;
        public double BestFitness = double.MaxValue;

        /// <summary>Clique num botao do canto: recebe o indice (mesma ordem das teclas).</summary>
        public System.Action<int> OnChip;

        private struct Chip
        {
            public string Key;
            public string Label;
            public float Flash;
        }

        private readonly Chip[] _chips =
        {
            new Chip { Key = "F8",  Label = "painel" },
            new Chip { Key = "F9",  Label = "pausar" },
            new Chip { Key = "F10", Label = "otimizar" },
            new Chip { Key = "F11", Label = "aplicar" },
            new Chip { Key = "F7",  Label = "estacao" },
        };

        private struct Toast
        {
            public string Text;
            public Color Color;
            public float Born;
        }

        private readonly List<Toast> _toasts = new List<Toast>(8);
        private const float ToastLife = 5f;

        // ==================================================================
        public void FlashKey(int index)
        {
            if (index < 0 || index >= _chips.Length) return;
            _chips[index].Flash = 1f;
        }

        public void Say(string text, Color color)
        {
            _toasts.Add(new Toast { Text = text, Color = color, Born = Time.unscaledTime });
            if (_toasts.Count > 5) _toasts.RemoveAt(0);
        }

        public void Say(string text) { Say(text, Theme.Text); }

        public void Tick()
        {
            float dt = Time.unscaledDeltaTime;
            for (int i = 0; i < _chips.Length; i++)
                if (_chips[i].Flash > 0f) _chips[i].Flash = Mathf.Max(0f, _chips[i].Flash - dt * 2.2f);

            for (int i = _toasts.Count - 1; i >= 0; i--)
                if (Time.unscaledTime - _toasts[i].Born > ToastLife) _toasts.RemoveAt(i);
        }

        // ==================================================================
        private const float ChipW = 104f, ChipH = 28f, Gap = 6f;
        private const float MarginX = 14f, MarginY = 14f;

        public void Draw()
        {
            if (!Visible) return;
            Theme.Ensure();

            float totalW = _chips.Length * ChipW + (_chips.Length - 1) * Gap;
            float baseY = Screen.height - MarginY - ChipH;

            DrawChips(MarginX, baseY, totalW);

            float y = baseY - 8f - 21f;
            if (DrawStatusStrip(MarginX, y, totalW)) y -= 30f;

            DrawToasts(MarginX, y);
        }

        /// <summary>Area dos botoes, em coordenadas de GUI (y para baixo).</summary>
        public bool Contains(Vector2 guiPoint)
        {
            return Visible && _area.Contains(guiPoint);
        }

        private Rect _area;

        private void DrawChips(float x, float y, float totalW)
        {
            var e = Event.current;
            _area = new Rect(x - 2f, y - 2f, totalW + 4f, ChipH + 4f);

            for (int i = 0; i < _chips.Length; i++)
            {
                var r = new Rect(x + i * (ChipW + Gap), y, ChipW, ChipH);
                var c = _chips[i];
                var line = Theme.Lines[i % Theme.Lines.Length];
                bool hover = r.Contains(e.mousePosition);

                if (e.type == EventType.MouseDown && e.button == 0 && hover)
                {
                    FlashKey(i);
                    if (OnChip != null) OnChip(i);
                    e.Use();
                    continue;
                }
                if (e.type != EventType.Repaint) continue;

                // pilula branca; ligado (painel aberto, jogo pausado) fica na cor da linha
                bool on = (i == 0 && PanelOpen) || (i == 1 && GamePaused);
                float lit = Mathf.Max(on ? 1f : 0f, c.Flash);
                Color bg = Color.Lerp(hover ? Theme.CardAlt : Theme.Card, line, lit);
                Theme.Panel(r, ChipH * 0.5f, bg, lit > 0.5f ? line : Theme.Edge);

                // estacao na cor da linha, a tecla e a acao
                var dot = new Vector2(r.x + ChipH * 0.5f, r.center.y);
                Theme.Station(dot, 12f, 3f, lit > 0.5f ? Color.white : line, lit > 0.5f ? line : Color.white);

                var ks = Theme.Chip;
                var prev = ks.normal.textColor;
                ks.normal.textColor = lit > 0.5f ? Color.white : Theme.Text;
                GUI.Label(new Rect(r.x + 22f, r.y, 28f, r.height), c.Key, ks);
                ks.normal.textColor = prev;

                var ls = Theme.Dim;
                var prevL = ls.normal.textColor;
                ls.normal.textColor = lit > 0.5f ? Color.white : Theme.TextDim;
                GUI.Label(new Rect(r.x + 50f, r.y + 4f, r.width - 52f, r.height), c.Label, ls);
                ls.normal.textColor = prevL;
            }
        }

        /// <summary>Faixa com o estado do AG. Devolve false quando nao ha nada a dizer.</summary>
        private bool DrawStatusStrip(float x, float y, float totalW)
        {
            if (Event.current.type != EventType.Repaint)
                return !HasGame || State == SessionState.Running || State == SessionState.Done;

            var pill = new Rect(x, y - 3f, totalW, 24f);
            if (!HasGame)
            {
                Theme.Panel(pill, 12f, Theme.Card, Theme.Edge);
                GUI.Label(new Rect(x + 12f, y, totalW - 16f, 20f), "sem partida ativa - entre numa cidade", Theme.Dim);
                return true;
            }

            if (State != SessionState.Running && State != SessionState.Done) return false;

            Theme.Panel(pill, 12f, Theme.Card, Theme.Edge);
            float t = TotalGenerations > 0 ? Mathf.Clamp01(Generation / (float)TotalGenerations) : 0f;
            var barRect = new Rect(x + 10f, y + 15f, totalW - 20f, 3f);
            Widgets.Bar(barRect, t, State == SessionState.Running ? Theme.Accent : Theme.Accent2);

            string fit = BestFitness == double.MaxValue ? "-" : string.Format("{0:N4}", BestFitness);
            string txt = State == SessionState.Running
                ? string.Format("AG rodando  ger {0}/{1}  melhor {2}", Generation, TotalGenerations, fit)
                : string.Format("AG pronto  melhor {0}  - F11 aplica", fit);

            GUI.Label(new Rect(x + 10f, y - 3f, totalW - 20f, 18f), txt, Theme.Mono);
            return true;
        }

        private void DrawToasts(float x, float y)
        {
            for (int i = _toasts.Count - 1; i >= 0; i--)
            {
                var t = _toasts[i];
                float age = Time.unscaledTime - t.Born;
                float alpha = Mathf.Clamp01((ToastLife - age) / 1.2f);
                if (alpha <= 0f) continue;

                if (Event.current.type != EventType.Repaint) { y -= 26f; continue; }
                var st = Theme.Mono;
                float textW = Mathf.Min(560f, st.CalcSize(new GUIContent(t.Text)).x);
                var r = new Rect(x, y, textW + 34f, 22f);

                // pilula branca com a estacao na cor da mensagem; some esmaecendo
                var oldColor = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, alpha);
                Theme.Panel(r, 11f, Theme.Card, Theme.Edge);
                Theme.Station(new Vector2(r.x + 12f, r.center.y), 10f, 2.5f, t.Color, t.Color);
                GUI.Label(new Rect(r.x + 22f, r.y + 1f, textW + 8f, r.height), t.Text, st);
                GUI.color = oldColor;

                y -= 26f;
            }
        }
    }
}
