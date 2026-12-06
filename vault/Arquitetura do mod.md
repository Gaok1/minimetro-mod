# Arquitetura do mod

Versão 2 (2026-12-06), alinhada ao [[Escopo acadêmico]]. O código está em três camadas, e só a primeira é "o trabalho":

```
src/
  Optimizer/            MODELAGEM + ALGORITMO (C# puro, sem Unity e sem o jogo)
    Model/Problem.cs      instância: estações, formas, demanda, recursos, costa
    Model/Geometry.cs     trilho octilinear e travessia de água
    Model/Network.cs      solução: rotas abertas, um trem por linha
    Model/Router.cs       menor caminho no grafo (linha, posição) com baldeação
    Model/Evaluator.cs    fitness e seus termos
    Algorithms/GeneticAlgorithm.cs   AG geracional (torneio, elitismo)
    Algorithms/Operators.cs          inicialização, crossover, 6 mutações
    Algorithms/GreedyBuilder.cs      referência gulosa (vizinho mais próximo)
    Algorithms/Rng.cs, GaParameters.cs
    IO/ProblemFile.cs     snapshot em texto (repetível no Bench)

  MiniMetroGA/          O MOD (pode ser complexo: fala com o jogo)
    Integration/          handlers do jogo, um por responsabilidade
      GameHook.cs           acha Game/City/estações por reflexão
      SnapshotReader.cs     jogo → Problem (+ referências vivas)
      SpawnTable.cs         taxa de spawn do jogo (passageiros/dia por par)
      StationFreeze.cs      impede novas estações enquanto testamos o snapshot
      DemandReset.cs        zera filas/lotação e refaz a agenda de spawn
      NetworkApplier.cs     Network → linhas no jogo, pelo LineBuilder
    Control/              orquestração
      OptimizerSession.cs   capturar → AG + guloso → registrar → aplicar
      ExperimentLog.cs      experiments/*.txt (snapshot) e experiments/runs.csv
    UI/                   apresentação (GaWindow, Hud, Plot, Theme, Widgets)
    Entrypoint.cs, ModBehaviour.cs

  Bench/                experimentos fora do jogo, com os mesmos fontes de Optimizer/
```

## Fluxo

```
F10  OptimizerSession.Start
       ├─ pausa o jogo e StationFreeze.Freeze      (o mapa fica o do snapshot)
       ├─ SnapshotReader.Capture → Problem          (só estações abertas e a taxa prevista)
       ├─ ExperimentLog.SaveProblem                 (experiments/<data>_<cidade>.txt)
       ├─ GreedyBuilder.Build                       (referência)
       └─ GeneticAlgorithm                          (Step() por frame, ~25 ms)
     → terminou: ExperimentLog.AppendRun (runs.csv)

F11  NetworkApplier.Apply
       ├─ recusa se o mapa mudou desde a captura
       ├─ DemandReset: remove a rede, zera passageiros e lotação de todas as
       │  estações e refaz a agenda de spawn do resto do dia
       ├─ desenha cada linha pelo LineBuilder e confere a rota lida de volta
       └─ retoma o jogo: as estações geram passageiros na taxa prevista
```

## Regras que valem para o código

- `Optimizer/` não pode referenciar `UnityEngine` nem tipos do jogo. Ele entra no
  mod como fonte (`<Compile Include="..\Optimizer\**\*.cs">`), então também
  compila contra o mscorlib stripado; o StripAudit confere a DLL final.
- Nos arquivos do mod, os `using` ficam **dentro** do `namespace`: o jogo declara
  centenas de tipos no namespace global, que de outro modo ganhariam a resolução.
- O AG roda na main thread, em fatias por frame. Não há threads nem DLL nativa.
- O mesmo snapshot dá o mesmo resultado no jogo e no Bench: o jogo otimiza a cópia
  arredondada do arquivo (`ProblemFile.RoundTrip`), o gerador é próprio
  (`Rng`, SplitMix64) e nenhuma ordenação depende do runtime.

## Entrada do mouse

Enquanto o cursor está sobre o painel, o mod liga `game.IsLocked = true`, para
um clique na UI não virar traço de linha no mapa.
