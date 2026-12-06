# Artigo

Modelo IEEE (classe `IEEEtran`, conferência), em português.

| Arquivo | Conteúdo |
|---|---|
| `main.tex` | texto: introdução, revisão, metodologia, estudo experimental e conclusão |
| `refs.bib` | referências; três trabalhos relacionados de revistas a partir de 2023 (Hüsselmann et al. 2024, Yoo et al. 2023, Mahmoudi et al. 2024) |
| `figs/` | dados das figuras, gerados por `tools/article-figs.ps1` a partir de `../experimentos` |

## Compilar

No Overleaf: crie um projeto em branco, envie `main.tex`, `refs.bib` e a pasta `figs/`
mantendo os caminhos, e compile com pdfLaTeX. Localmente, com qualquer TeX Live ou MiKTeX:

```
pdflatex main && bibtex main && pdflatex main && pdflatex main
```

Pacotes usados: IEEEtran, babel (brazil), amsmath, booktabs, subfig, tikz, pgfplots, url.

## Regerar figuras e números

```powershell
.\tools\capture.ps1 -City london -Weeks 3,5,8 -Seeds 1      # snapshots (jogo fechado, mod instalado)
# Bench: ver ../experimentos/README.md
.\tools\article-figs.ps1                                     # figs/conv_w5.dat e figs/net_w5_*.tex
```
