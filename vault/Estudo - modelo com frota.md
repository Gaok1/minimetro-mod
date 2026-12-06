# Estudo — modelo com frota (tempo, frequência, capacidade)

Estudo de 2026-12-06. **Experimental, desligado por padrão** (`FitnessWeights.Fleet`):
com ele desligado o AG reproduz o modelo estático do artigo bit a bit. Ainda não
decide nada no artigo; ver "O que falta" no fim.

## Por quê

No modelo estático ([[Escopo acadêmico]]) o fitness é só geometria: uma linha com
1 trem e a mesma linha com 4 dão o mesmo F, e vagão não muda nada. No jogo é o
contrário: frequência e capacidade são o que separa uma rede que entrega de uma
que estoura ([[Dossiê - o problema de otimização]] §2). O sintoma no mod: as
locomotivas semanais e os vagões escolhidos pelo "Forçar +5" sobravam no estoque.

## O modelo

Unidades do jogo (Dossiê §1 e §6): segundos de jogo, passageiros/s (`/20 s` por dia).

```
andar a→b       = trilho / v + parada            v = 130 u/s, parada = 2,6 s (1,77 s de frear/acelerar + ~2 pulsos de 0,42 s)
volta da linha  C = 2 (comprimento / v + (paradas − 1) · parada)
intervalo       h = C / trens        espera ao embarcar (origem e baldeação) = h / 2
baldeação       + 5 s                (PATH_ROUTE_CHANGE_COST do A* do jogo)
capacidade      6 · (trens + vagões) / C   passageiros/s por sentido
F = tempo_médio / tref + 0,02 · trilho / D + (LostSeconds / tref) · (sem caminho + não cabe)
tref = D / v
```

- Carga contada **trecho a trecho e por sentido**, seguindo o caminho de cada par
  (predecessores do Dijkstra). O que passa da capacidade do pior trecho da linha é
  "não cabe".
- Frota: passe 1 com 1 trem por linha mede embarques e carga; locomotivas e vagões
  extras vão um a um para onde mais reduzem F (trem: espera + capacidade; vagão: só
  capacidade); passe 2 refaz as rotas com a frota final. Respeita
  `4 + (7 − linhas da cidade)` trens por linha.
- Com parada 0, espera 0 e baldeação 0,1·D a aritmética é a do modelo estático: o
  estático é um caso particular.

Lições do histórico que o modelo respeita ([[Diário de decisões]], [[Validação do modelo]]):
unidades reais (senão a capacidade nunca aperta), pior trecho e não média da linha,
e quem não cabe custa na mesma moeda de quem não tem rota.

## Tropeço: a penalidade de 5 deixou de ser "proibitiva"

O custo em tempo é ~5× o geométrico (F ≈ 2,0 contra ≈ 0,35), então "5 × fração sem
caminho" ficou relativamente 5× mais barato e o AG **partiu a rede** para ganhar
tempo (0,8–1,1% da demanda sem caminho; 8–18% com parada de 4 s). A penalidade
virou unidade física: `LostSeconds = 140` (quem fica sem caminho ou sem lugar espera
pelo menos até o próximo upgrade, uma semana). Com 140 s: 0% sem caminho e nenhuma
estação fora nos 6 snapshots. Com 70 s o problema volta.

## Resultados (Bench, pop 120, 300 gerações, 5 sementes)

Snapshots: Londres semanas 3, 5 e 8 do artigo; dois de Londres e um de Paris
capturados jogando (35–38 estações, 10–12 locomotivas).

**1. Regressão:** frota desligada, `london_w5` semente 7: F = 0.41152327315861714,
idêntico ao de antes.

**2. Coerência:** na mesma rede, F nunca piora com +0…6 locomotivas ou +0…6 vagões
(6 de 6 snapshots). Vagão para de ajudar quando nada mais passa da capacidade.

**3. A capacidade aperta.** Redes do AG estático, vistas pelo modelo com frota:

| snapshot | pior trecho, 1 trem/linha | não cabe, 1 trem/linha | não cabe, com extras |
|---|---|---|---|
| london_w3 | 1,76× | 9,6% | 2,1% |
| london_w5 | 2,60× | 18,4% | 4,5% |
| london_w8 | 3,73× | 21,3% | 7,8% |
| jogo 35 est. | 2,25× | 11,9% | 3,9% |
| jogo 38 est. | 2,19× | 7,4% | 0,1% |
| paris 20 est. | 1,91× | 7,7% | 0,1% |

Espera é 60–75% do tempo de viagem com 1 trem por linha.

**4. O modelo muda as decisões.** Cada rede avaliada nos dois modelos:

| snapshot | ganho no F-frota | perda no F-estático | não cabe (estático → frota) | paradas/linha (estático → frota) |
|---|---|---|---|---|
| london_w3 | 16,1% | 9,9% | 2,1% → 0,0% | 4,8 → 4,7 |
| london_w5 | 18,3% | 13,1% | 4,5% → 0,0% | 6,7 → 6,2 |
| london_w8 | 17,9% | 16,6% | 7,8% → 0,1% | 8,0 → 7,1 |
| jogo 35 est. | 14,9% | 12,0% | 3,9% → 0,1% | 6,9 → 6,1 |
| jogo 38 est. | 5,2% | 9,3% | 0,1% → 0,0% | 7,1 → 6,6 |
| paris 20 est. | 12,2% | 13,7% | 0,1% → 0,0% | 7,2 → 5,8 |

O desvio entre sementes do F-frota cai 2–4× (o estático não controla capacidade,
e algumas de suas soluções lotam muito). As redes com frota têm linhas mais curtas
e 2–3 trens nas linhas carregadas.

**5. Custo:** 1,2–1,6× o tempo do estático por execução.

**6. Sensibilidade** (`london_w5`/`w8`, 3 sementes): o ganho vai de 9% a 38%
conforme a parada (1,8–4,0 s) e `LostSeconds` (70–280 s). A conclusão qualitativa
(capacidade aperta, otimizar com frota muda a rede) se mantém; o tamanho do efeito
depende desses dois números, que precisam de calibração.

## Validação no jogo (A/B, 2026-12-06)

`tools/validate-fleet.ps1` + `Control/AutoValidate.cs`, numa cópia do jogo. Mesmo
mapa (Londres, semente do mapa, semana), mesma semente do AG; aplica a rede, 1 dia
de aquecimento e 10 dias medidos, estações congeladas, regra de fim de jogo do
próprio jogo (anotada; depois a medição segue sem lotação). Estático = AG do artigo
+ frota extra pela regra fixa do Aplicar; frota = AG com frota + a frota dele.
Dados: `entrega/experimentos/resultados/frota/validacao_no_jogo.csv`.

| mapa | modelo | entregues | tempo no sistema medido (previsto) | estações que lotaram | fim de jogo |
|---|---|---|---|---|---|
| w5 s1 | estático | 92,6% | 29,0 s (~31) | 0 | — |
| w5 s1 | frota | 94,1% | 29,4 s (~31) | 0 | — |
| w8 s1 | estático | 84,1% | 37,7 s (36,5) | 10 | **204 s** |
| w8 s1 | frota | 79,1% | 36,8 s (37,0) | 13 | — |
| w8 s2 | estático | 89,3% | 30,3 s (35,4) | 4 | — |
| w8 s2 | frota | 81,9% | 38,4 s (34,3) | 12 | **205 s** |
| w11 s1 | estático | 80,8% | 41,0 s (39,8) | 33 | **198 s** |
| w11 s1 | frota | 80,4% | 42,3 s (39,4) | 32 | **202 s** |

Conclusões:

- **O ganho não aparece no jogo.** Fim de jogo 2 × 2; o estático entregou igual ou
  mais nos 4 pares. n pequeno (uma semente de AG por mapa), mas nada parecido com os
  5–18% do Bench: o ganho no F-frota era do próprio modelo.
- **O modelo prevê bem a média, não a diferença entre redes.** Tempo no sistema
  (Little: vivos / taxa de criação) a ±15% do previsto e demanda criada ≈ prevista
  (29 × 32 pass/dia em w5). Mas em w8 s2 previu frota melhor (34,3 × 35,4 s) e o
  jogo deu o contrário (38,4 × 30,3 s).
- **Capacidade média não explica a lotação.** As redes com frota tinham "não cabe"
  previsto 0% e ainda assim 12–13 estações passaram da capacidade: quem derruba é
  acúmulo local (estação de 6 lugares, pico do spawn, passageiro que só embarca no
  sentido da sua rota), não a capacidade média do trecho.
- **Calibração:** parada efetiva = **3,46 s** (estável entre 6 redes e 40 linhas:
  (volta do jogo − 2·trilho/v) / 2·(paradas−1)); com 2,6 s a volta sai 1,18× curta.

Veredito: não entra no artigo como melhoria. No máximo como resultado negativo
nas limitações (modelar frota pela média não reduz fim de jogo; o gargalo é local).

## O que faltava antes de decidir pelo artigo (histórico)

- **Validação no jogo.** O ganho no F-frota é circular (a rede foi otimizada para
  ele). O teste que decide é um A/B no mesmo snapshot: aplicar a melhor rede do
  estático e a do modelo com frota (com a frota dele), rodar o mesmo tempo com o
  mapa congelado e comparar passageiros entregues e o pior cronômetro de lotação.
  Medir também o tempo de volta dos trens, para calibrar a parada (o avaliador v3
  em Rust acertava o ciclo com razão 0,96, mas tinha cinemática, cruzamentos e
  "pula estação vazia"; este não tem).
- O snapshot não grava vagões (`fleet carriages ...` existe no formato, falta o
  `SnapshotReader` ler) e o `NetworkApplier` ainda distribui a frota pela regra
  fixa, não pela alocação do modelo.
- Demanda média do dia: os picos de hora marcada (Dossiê §3.2) ficam de fora.

Ver também: [[Função de fitness]], [[Validação do modelo]].
