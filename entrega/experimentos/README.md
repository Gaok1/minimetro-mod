# Experimentos

Use esta pasta para guardar o cenário utilizado, os parâmetros, os registros de execução e as tabelas e figuras do artigo. O [escopo acadêmico](../../vault/Escopo%20acad%C3%AAmico.md) propõe um cenário fixo de Londres e a comparação com uma referência gulosa por vizinho mais próximo.

## Resultados (Londres, semente de mapa 1, 10 sementes do AG)

| Semana | Estações | Guloso | AG reparo | AG penalidade | Tempo AG |
|---|---|---|---|---|---|
| 3 | 18 | 1,1521 | 0,4198 ± 0,0054 | 0,4216 ± 0,0055 | 0,14 s |
| 5 | 25 | 0,6597 | 0,4123 ± 0,0082 | 0,4157 ± 0,0101 | 0,28 s |
| 8 | 39 | 0,6215 | 0,3870 ± 0,0071 | 0,3893 ± 0,0030 | 0,81 s |

O AG superou o guloso em 10/10 sementes nos três cenários. Arquivos em `snapshots/` e `resultados/` (`wN_<restricao>.csv` por semente, `_conv.csv` por geração, `wN_upgrades.txt`).

## Protocolo

1. Capture o snapshot. Automático: `.\tools\capture.ps1 -City london -Weeks 3,5,8 -Seeds 1` (com o jogo fechado) abre a cidade com a semente de mapa dada, pula para cada semana, concede os upgrades e grava em `snapshots/`. Manual: no jogo, aperte F10; o snapshot fica em `<jogo>\MiniMetroGA\experiments\<data>_<cidade>.txt`.
2. Rode o AG com várias sementes e o guloso no mesmo snapshot:

   ```powershell
   ..\..\src\Bench\bin\Release\net8.0\mmga-bench.exe london.txt --seeds 1-10 --pop 80 --gens 300 --mut 0.3 --csv londres.csv
   ```

   O Bench imprime cada execução (fitness inicial e final, custo médio, pares sem caminho, comprimento, travessias, linhas, tempo e a rede) e o resumo das sementes: média, desvio, mínimo, máximo e em quantas o AG superou o guloso.
3. Compare os tratamentos da restrição de túneis no mesmo snapshot: rode o passo 2 com `--constraint penalty` e com `--constraint repair` (padrão).
4. Estudo do upgrade da semana: `mmga-bench.exe london.txt --seeds 1 --upgrades 10` roda o AG com 10 sementes para cada escolha e recomenda a melhor.
5. No jogo, aplique (F11) a solução de uma semente e confira que a rede desenhada é a exibida no painel. O log registra cada linha que ficou diferente do pedido e compara as travessias do jogo com as do modelo.

## O que registrar

- Commit, ambiente (Windows, .NET 8), snapshot, recursos (linhas, travessias) e parâmetros.
- Snapshot, restrições e fitness iguais entre os métodos; sementes e limite de gerações do AG.
- Fitness inicial e final, pares sem caminho, comprimento total, travessias e tempo de execução.
- A variação entre sementes, mesmo quando o AG não superar a referência.

As medições da versão dinâmica antiga ([validação histórica](../../vault/Valida%C3%A7%C3%A3o%20do%20modelo.md)) usam outro protocolo e outro código, já removido.
