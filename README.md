# MiniMetroGA

Mod do **Mini Metro** que encontra uma rede de linhas com um **algoritmo
genético**, aplicada sobre um snapshot fixo do mapa.

1. **Otimizar (F10)** pausa o jogo, bloqueia o surgimento de novas estações e
   captura o snapshot: estações abertas, formas, linhas e locomotivas, túneis e
   pontes, costa e a **taxa prevista** de passageiros de cada par origem → forma.
   Demanda passada (filas, lotação, histórico) não entra. O AG e uma referência
   gulosa rodam sobre esse snapshot.
2. **Aplicar (F11)** remove a rede antiga, **reinicia a demanda de todas as
   estações** (filas, lotação, efeitos de superlotação), desenha a melhor rede e
   retoma o jogo. A partir daí as estações geram passageiros na taxa prevista e
   o mapa continua sem estações novas, para observar a rede rodando.

O recorte acadêmico está em [Escopo acadêmico](vault/Escopo%20acadêmico.md) e a
organização do código em [Arquitetura do mod](vault/Arquitetura%20do%20mod.md).

## Atalhos

| Tecla | Ação |
|---|---|
| F8 | abre/fecha o painel |
| F9 | pausa/retoma o jogo |
| F10 | captura o snapshot e roda o AG |
| F11 | aplica a melhor solução |
| F7 | abre agora a próxima estação agendada |

No painel:

- **Novas estações: Pausar / Deixar surgir** liga e desliga o surgimento de
  estações a qualquer momento (F10 pausa sozinho). Ao deixar surgir, cada
  estação abre com o tempo que faltava para ela. **Forçar próxima (F7) / +5**
  antecipa as próximas estações da agenda do jogo, mesmo com o surgimento
  pausado, para não esperar dias de jogo. O zoom abre até onde estaria na hora
  original da última estação antecipada, e cada segunda-feira que a agenda
  antecipada atravessa vira um upgrade dado na hora: locomotiva + a escolha que
  o estudo de upgrade (AG curto) recomendar no mapa com as estações novas. O
  jogo não premia essas semanas de novo quando o relógio chegar nelas.
- **Upgrade da semana** roda o AG para cada escolha (vagão/baldeação, linha,
  túnel/ponte, todas com a locomotiva da semana) e recomenda a de melhor fitness.
- **Parâmetros** expõe população, gerações, mutação, crossover, elitismo,
  torneio, semente e o tratamento da restrição de túneis (reparo ou penalidade).
- **Resultado** compara AG e guloso termo a termo e desenha as duas redes, com
  as cores de linha da cidade (as que o jogo usa ao aplicar).

O fitness de cada geração é avaliado em paralelo em todas as threads da
máquina (um avaliador por thread); a mesma semente dá a mesma rede com
qualquer número de threads.

## Estrutura

```
src/Optimizer/     modelo, fitness, AG e guloso — C# puro, sem Unity (a parte do trabalho)
src/MiniMetroGA/   o mod: Integration/ (handlers do jogo), Control/ (sessão), UI/
src/Bench/         experimentos fora do jogo, com os mesmos fontes de src/Optimizer
tools/StripAudit/  confere a DLL contra a BCL stripada do jogo
tools/citydump/    extrai dados de cidades do resources.assets
vault/             documentação (Obsidian) — comece por "00 - Índice"
entrega/           artigo e experimentos do Trabalho Final
build.ps1          setup + build + instalação no Windows
build.sh, linux/   idem no Linux
```

## Compilar e instalar (Windows)

```powershell
.\build.ps1                # setup (Doorstop + lib/), compila e instala no jogo
.\build.ps1 -Run -Tail     # idem, abre o jogo e segue o log
.\build.ps1 -Bench         # compila também o runner de experimentos
```

O script acha o jogo em `D:\SteamLibrary\steamapps\common\MiniMetro` (ou use
`-GameDir`). Ele usa o `dotnet` do PATH ou, se não houver, o .NET SDK 8 em
`D:\tools\dotnet`, com cache, NuGet e temporários também em `D:\tools`. Para
instalar o SDK lá:

```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile D:\tools\dotnet-install.ps1
D:\tools\dotnet-install.ps1 -Channel 8.0 -InstallDir D:\tools\dotnet -NoPath
```

O setup baixa o Unity Doorstop 4.5.0 (x86) para a pasta do jogo e a
`UnityEngine.IMGUIModule` não-stripada + `netstandard.dll` para
`<jogo>\MiniMetroGA\lib`, todos conferidos por sha256.

## Experimentos

Cada execução no jogo grava em `<jogo>\MiniMetroGA\experiments\`:

- `<data>_<cidade>.txt`: o snapshot, em texto;
- `runs.csv`: parâmetros, fitness inicial e final, pares sem caminho,
  comprimento, travessias, tempo do AG e o resultado do guloso.

Para repetir fora do jogo, com várias sementes:

```powershell
$env:DOTNET_ROOT = "D:\tools\dotnet"   # só se o dotnet não estiver no PATH
src\Bench\bin\Release\net8.0\mmga-bench.exe <snapshot.txt> --seeds 1-10 --pop 80 --gens 300 --mut 0.3 --csv resultados.csv
src\Bench\bin\Release\net8.0\mmga-bench.exe <snapshot.txt> --seeds 1-10 --constraint penalty   # penalidade x reparo (padrão)
src\Bench\bin\Release\net8.0\mmga-bench.exe <snapshot.txt> --seeds 1 --upgrades 5              # upgrade da semana, 5 sementes por opção
src\Bench\bin\Release\net8.0\mmga-bench.exe <snapshot.txt> --pop 500 --gens 2000 --elite 5 --tour 2 --mut 0.8 --threads 0   # configuracao ajustada do artigo
```

Varredura de parâmetros em paralelo (uma tarefa por combinação × semente, em
todas as threads):

```powershell
mmga-bench.exe --grid --problem a.txt,b.txt --pop 50,200,1000 --gens 3000 --elite 0,2.5%,10% --tour 3 --cx 0.8 --mut 0.3 --seeds 1-20 --csv grade.csv --checkpoints 100,300,1000
.\tools\experiments-v2.ps1     # bateria do artigo (E1 população, E2 operadores, E2b elitismo x população)
.\tools\analyze-v2.ps1         # tabelas, Mann-Whitney e dados das figuras
```

O jogo otimiza a cópia arredondada que vai para o arquivo e o gerador aleatório
é próprio, para que a mesma semente dê a mesma rede no jogo e no Bench. Para
conferir, compare a coluna `rede_ag` do `runs.csv` com a saída do Bench.

## Desinstalar

Windows: apague `winhttp.dll`, `.doorstop_version`, `doorstop_config.ini` e a
pasta `MiniMetroGA` da pasta do jogo. Nada em `MiniMetro_Data\` é modificado.
