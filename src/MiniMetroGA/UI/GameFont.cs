namespace MiniMetroGA.UI
{
    using System;
    using System.Reflection;
    using System.Text;
    using UnityEngine;

    /// <summary>
    /// Tenta usar no painel uma fonte que o proprio jogo carregou, para o texto
    /// do mod parecer o do jogo. Tudo por reflexao: Resources.FindObjectsOfTypeAll
    /// pode ter sido removido pelo stripping, e entao fica a fonte padrao do IMGUI.
    /// Registra no log as fontes encontradas, para escolher melhor depois.
    /// </summary>
    public static class GameFont
    {
        private static readonly string[] Preferred = { "metro", "din", "gotham", "futura", "helvet", "sans", "roboto" };
        private static readonly string[] Avoid = { "arial", "legacy", "icon", "symbol", "mono", "emoji" };

        public static Font Found { get; private set; }

        public static void TryApply(params GUIStyle[] styles)
        {
            try
            {
                var find = typeof(Resources).GetMethod("FindObjectsOfTypeAll", new[] { typeof(Type) });
                if (find == null) { Log.Info("Fonte do jogo: FindObjectsOfTypeAll indisponivel; fonte padrao."); return; }
                var all = find.Invoke(null, new object[] { typeof(Font) }) as UnityEngine.Object[];
                if (all == null || all.Length == 0) { Log.Info("Fonte do jogo: nenhuma Font carregada; fonte padrao."); return; }

                var names = new StringBuilder();
                Font best = null;
                int bestRank = int.MaxValue;
                foreach (var o in all)
                {
                    var f = o as Font;
                    if (f == null) continue;
                    string n = f.name ?? "";
                    names.Append(n).Append("; ");
                    string low = n.ToLowerInvariant();
                    bool avoid = false;
                    foreach (var a in Avoid) if (low.Contains(a)) avoid = true;
                    if (avoid || low.Length == 0) continue;
                    for (int i = 0; i < Preferred.Length; i++)
                        if (low.Contains(Preferred[i]) && i < bestRank) { best = f; bestRank = i; }
                }
                Log.Info("Fontes carregadas pelo jogo: " + names);
                if (best == null) { Log.Info("Fonte do jogo: nenhuma reconhecida; fonte padrao."); return; }
                Found = best;
                foreach (var st in styles) if (st != null) st.font = best;
                Log.Info("Painel usando a fonte do jogo: " + best.name);
            }
            catch (Exception e)
            {
                Log.Warn("Fonte do jogo indisponivel (" + e.Message + "); fonte padrao.");
            }
        }
    }
}
