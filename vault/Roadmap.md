# Roadmap

## Prioridade atual — versão acadêmica

O plano vigente é [[Escopo acadêmico]]. As listas abaixo são histórico da
versão dinâmica e não são requisitos para a entrega da faculdade.

- [x] Desconsiderar filas herdadas no cálculo e reiniciar passageiros, lotação e
      rede ao aplicar, liberando a frota imediatamente.
- [x] Reduzir o snapshot ao modelo estático (2026-12-06), com a demanda pela
      taxa prevista do jogo e o mapa congelado durante o teste.
- [x] Reduzir genoma e fitness para otimização estática de rotas (`src/Optimizer`).
- [x] Simplificar UI e aplicação manual; automação, upgrades e núcleo Rust removidos.
- [x] Referência gulosa no mesmo snapshot (painel e Bench).
- [ ] Rodar o Bench num snapshot de Londres (10+ sementes) e registrar em `entrega/experimentos`.
- [ ] Conferir em jogo que a rede aplicada coincide com a exibida e que a mesma
      semente dá a mesma rede no jogo e no Bench.

## Validação pendente

- [x] A UI desenha. Confirmado por screenshot em 2026-08-20, com
      `output_log.txt` em zero exceções. Ver [[Diário de decisões]].
- [x] Aplicar constrói linhas de verdade (o log registrou várias aplicações
      bem-sucedidas numa partida do jogador).
- [x] Rodar o AG numa partida real e conferir que `Snapshot.Capture` lê estações,
      linhas e orçamento corretamente. O self-test faz isso a cada rodada, e a
      [[Validação do modelo]] conferiu comprimento de trilho, ciclo e lotação
      lidos do jogo.
- [x] Conferir se a rede aplicada bate com o genoma. O `Applier` relê cada
      linha depois de desenhar ou editar e redesenha se não bateu (Londres,
      2026-09-24: 9 de 9 edições por gesto bateram).
- [x] Testar vagões numa cidade que já ofereceu vagão: Londres, self-test de
      2026-09-25 e 2026-09-27 (`vagoes +8/8`, vagões movidos entre linhas).
- [x] Calibrar o modelo contra o jogo. Feito em [[Validação do modelo]]: demanda,
      vazão, comprimento de trilho, ciclo e lotação batem com o medido na partida.
- [ ] Calibrar o **risco de estação estourar**. Desde 2026-09-27 o self-test
      mede isso em todo game over e em todo "alarme" (estação com o cronômetro
      de lotação passando da metade): em que posição do risco previsto ela
      estava. Primeiras 6 partidas: o game over entre 1º e 33º de 33 a 45
      estações, 3 de 32 alarmes no top 3. O modelo quase não ordena quem está
      para estourar. Ver [[Validação do modelo]].
- [ ] **Fila atual escoa pela folga somada das linhas.** A autópsia de
      2026-09-27 (semente 22) achou uma estação com 7 a 9 trens passando e a
      fila subindo de 10 para 23, prevista em 0% do tempo acima da capacidade.
      Em `station_risk` o `bl_drain` escoa pela folga de todas as linhas que
      embarcam ali (`spare`), mas o passageiro só sobe na linha que leva à
      forma dele; se essa vem cheia, ele fica. A folga precisa ser por destino
      (ou pelo menos pela linha que o roteamento escolheu).
- [x] Testar em cidade com rio (Londres) para validar a detecção de travessia:
      toda aplicação loga "travessias N (modelo N)" e elas batem.

## Melhorias no algoritmo

- [x] **Modo incremental:** o `Applier` mexe só no que mudou (linha igual
      fica, estação nova entra por gesto com os trens rodando, linha que muda é
      apagada com `Mothball`, trem sobrando é movido) e o fitness cobra o custo
      de cada mexida (`change.rs`). Ver [[Aplicação da solução no jogo]].
      Conferido em jogo (2026-09-24): 9 de 9 edições por gesto (ponta e meio do
      trecho) sem refazer linha, 0 passageiro sumido, travessias do jogo = do
      modelo. A primeira rodada lia a rota na ordem da lista de links e achava
      que a inserção no meio tinha falhado; o `ExtractRoute` agora segue as
      conexões.
- [x] Conferir em jogo o **movimento de trem/vagão entre linhas** e o
      **interchange posto sozinho**. Londres, 2026-09-25: trens e vagões movidos
      sem sumir passageiro, interchanges nas estações #11 e #17.
- [x] **Chegar a 1000 passageiros em Londres** no self-test: 1064, semana 7
      (2026-09-25), depois de a aplicação esperar a rede assentar. Ver
      [[Diário de decisões]].
- [x] **Edição que precisa de travessia temporária.** Encaixar estação num
      trecho que cruza o rio, com um dos trechos novos também cruzando, foi
      recusado com 0 travessias livres (Londres, 2026-09-25: `queria
      2-8-1-0-15-19-27`) e o `Applier` redesenhou a linha. Desde 2026-09-27
      `change.rs` cobra essa edição como redesenho (com o transitório). A
      hipótese de que o link antigo segura a travessia até os trens saírem
      não confere com o decompilado: `HandleLinkTouchBegan` marca o link
      `IsPendingMothball` antes de criar os novos, e isso já devolve a
      travessia. A regra ficou a observada; o mecanismo exato (provavelmente
      o trecho novo enquanto o dedo anda) ainda não foi visto no jogo.
- [ ] **Passar da semana 7 em Londres.** A rodada de 1064 morreu depois de uma
      pendência travada (corrigida) seguida de três rodadas redesenhando 3 a 4
      linhas. Se o redesenho em massa continuar no fim de jogo, o custo de mexer
      (`change.rs`) precisa enxergar o transiente: trem fora de serviço até voltar
      do depósito e estação perto da capacidade sem atendimento nesse meio-tempo.
- [ ] Otimização multiobjetivo (NSGA-II): expor a fronteira de Pareto entre tempo
      de viagem e lotação em vez de uma soma ponderada.
- [x] Busca local (memético) no melhor indivíduo a cada N gerações. Feito no
      [[Núcleo nativo (Rust)]].
- [x] Levar em conta as estações futuras: elas já estão em `City.stations` desde
      a largada e o núcleo nativo as encaixa virtualmente.
- [x] **Recomendar o upgrade da semana** (`upgrade.rs` + `UpgradeAdvisor`): a
      rede otimizada com cada oferta, mesmo orçamento e semente, partindo da
      melhor rede sem upgrade. No bench (Londres, semana 6), descontado o
      controle: vagão −12%, interchange −9%, travessia ~0.
- [x] **Túnel/ponte acima do estoque = rede inviável** (reparo + custo 10⁶), e o
      `Applier` confere o que o jogo gastou contra o modelo.
- [x] Remover o AG em C# (o nativo é o único otimizador).
- [ ] Microssimulação discreta (as regras do [[Dossiê - o problema de otimização]]
      passo a passo) para validar o modelo analítico e reordenar os melhores.
- [ ] Build nativo para Windows. `build.ps1` compila `i686-pc-windows-msvc` e
      `./build.sh --windows-dll` compila `i686-pc-windows-gnu` no Linux (mingw,
      conferido com `objdump`: PE32, 13 exportações, só DLLs do sistema).
      **Falta rodar num Windows de verdade** (ou no wine, que não está no cache
      do nixpkgs). Ver [[Núcleo nativo (Rust)]].
- [x] Modelar interchanges: capacidade da cidade (`InterchangeCapacity`) e
      embarque num pulso; o recomendador escolhe a estação.
- [ ] Ferries/`LinkType.Nautical` — hoje ignorados.

## Melhorias de UI

- [x] Aba de log dentro do painel.
- [x] Overlay de atalhos com feedback de tecla + progresso do AG (`UI/Hud.cs`).
- [x] Cartão de inventário lido direto do `AssetDatabase`.
- [ ] Overlay da solução **no mapa do jogo**, não só na miniatura do painel.
      Precisa converter `CityLayer` local → tela via Futile.
- [ ] Salvar/carregar presets de parâmetros em disco.
- [ ] Comparar A/B: fitness da rede atual vs. da proposta, lado a lado.
- [ ] Campo numérico para digitar parâmetro. Hoje só slider, porque
      `GUI.TextField` estoura neste build ([[APIs ausentes - lista viva]]) —
      precisaria de um editor de texto escrito na mão.

## Infra

- [x] Auditor de stripping (`tools/StripAudit`) — confere os `MemberRef` de uma
      assembly contra o que o jogo realmente carrega. Rodar sempre que entrar
      uma DLL nova em `lib/`. Desde 2026-09-24 confere também método de tipo
      genérico instanciado (`List<int>.GetRange` passava batido e estourou em
      jogo). Rodar com a IMGUI de `lib/` numa pasta só dela: o `netstandard.dll`
      de `lib/` define `List<T>` inteiro e esconde o que o jogo não tem.
- [x] Teste offline do avaliador: `mmopt-bench` (sintético ou o
      `problems/last.bin` gravado pelo mod).
- [x] Teste de ponta a ponta sem mão humana: `MINIMETROGA_SELFTEST=london`.
- [x] **Semente fixa no self-test e comparação justa entre configurações.**
      Com o mesmo código, Londres deu 727 e 1064 em partidas diferentes: a
      cidade sorteia estações outras a cada partida, e uma partida por
      configuração não separa efeito de sorte.
      - `MINIMETROGA_SELFTEST_SEED` (2026-09-27): o self-test abre a cidade
        como o desafio diário (`DailyChallengeScreen.Play`: um `Randomator`
        para `City` e `Game`). Com ele saem o `CityPlanner` (lugar, forma e
        hora das estações), o `StationSchedule` (spawn) e a `NewAssetScreen`
        (ofertas). Conferido: semente 11 duas vezes deu o mesmo mapa
        (`74369843`, 54 estações) e as mesmas 7 ofertas; semente 12, outro
        mapa. Sobra aleatoriedade fora dela (`RXRandom` e `UnityEngine.Random`
        em detalhes de passageiro, e o AG com orçamento de tempo em várias
        threads), então a mesma semente ainda varia um pouco.
      - Protocolo: `tools/selftest/batch.sh` roda as mesmas sementes para cada
        configuração, alternando; `tools/selftest/summary.py` mostra placar e
        semana por semente, a média e a diferença pareada.
      - **A partida continua, não zera.** O teste principal carrega as decisões
        passadas e o acúmulo (fila, estação cheia, trem em trânsito), porque é
        isso que dá o game over, e todos os bugs de 2026-09-25 (redesenho em
        massa, frota presa, trem sem locomotiva, travessia presa no link
        antigo) só apareceram com histórico. Zerar a cada rede melhor mediria
        outra coisa (se a rede que o modelo acha melhor é melhor mesmo), e isso
        o modo de validação já mede (ver [[Validação do modelo]]).
- [ ] Verificar o mod contra uma atualização do jogo: os nomes de campo usados por
      reflexão (`Main.controller`, `GameController.game`, `City.stations`) são o
      ponto frágil. Ver [[Engenharia reversa - API do Mini Metro]].
- [ ] Outros algoritmos além do AG (o pedido original diz "AG por enquanto"):
      simulated annealing e ACO reusariam o mesmo `Evaluator` e a mesma UI.
