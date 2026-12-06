# Escopo acadêmico

Decisão de escopo em 2026-10-13, **implementada em 2026-12-06** (versão 2 do mod;
ver [[Arquitetura do mod]]). Mudanças em relação ao texto original estão marcadas
como *Atualização*.

## Objetivo

**Dado um snapshot fixo do Mini Metro com estações sem passageiros, encontrar
uma configuração de linhas usando um algoritmo genético.**

O resultado é a melhor solução encontrada pelo AG, sem garantia de ótimo global.
O trabalho avalia a qualidade da rede naquele mapa; sobreviver semanas ou bater
recordes no jogo não é critério de sucesso.

## Entrada e saída

A entrada contém apenas estações já abertas (identificador, posição e forma),
limite de linhas, locomotivas disponíveis e informação de travessias de rios.
Mapa e recursos ficam constantes durante toda a otimização. Filas começam em
zero; não há passageiros em trânsito nem histórico de lotação no modelo.

**Comportamento confirmado e implementado:** pode existir uma rede e passageiros
na partida. O cálculo desconsidera essa carga; ao aplicar, o mod remove a rede
antiga, zera passageiros e cronômetros e reconstrói a solução com os recursos
liberados. Não é necessário preparar manualmente uma partida vazia. Mapa,
relógio, semana e placar são preservados; passageiros removidos não pontuam.

A saída contém as sequências de estações por linha, o valor do fitness,
sua evolução por geração e o tempo de execução. A solução pode ser visualizada
e aplicada manualmente ao cenário preparado.

## Simplificações do modelo

- Apenas linhas abertas, com um trem por linha e sem vagões adicionais.
  O número de linhas usadas respeita o menor limite entre linhas e locomotivas.
- Estações podem participar de mais de uma linha para permitir baldeações,
  mas não se repetem dentro de uma mesma linha. Cada linha tem ao menos duas estações.
- Passageiros são representados por consultas estáticas de origem e forma de
  destino; não há geração ou simulação de filas.
  *Atualização (2026-12-06):* cada par pesa a **taxa prevista** pelo jogo no
  instante do snapshot (passageiros/dia da tabela de spawn × escala da cidade ×
  centralidade × tensão do relógio, média da semana), sem nenhum histórico. Ao
  aplicar, a demanda de todas as estações é reiniciada e o jogo volta a gerar
  passageiros exatamente nessa taxa, então o que se observa rodando é o que foi
  otimizado. Se a tabela não puder ser lida, todos os pares pesam 1.
- O mapa fica congelado durante o teste: ao capturar, o mod adia a abertura das
  estações agendadas ([[Arquitetura do mod|StationFreeze]]).
- Para cada estação, considerar as formas presentes nas outras estações do
  snapshot. O destino é a estação alcançável mais próxima da forma desejada,
  excluindo a própria origem. Se não houver pares válidos, rejeitar o cenário.
- Usar distância geométrica dos trechos e custo fixo por baldeação para medir
  caminhos. Esse custo é uma aproximação de conectividade, não previsão de tempo
  real, capacidade de transporte ou risco de game over.
- Manter o limite de túneis/pontes como restrição de viabilidade, reaproveitando
  a detecção existente. Começar a demonstração com um único cenário de Londres.

## Fitness simples

Minimizar a soma de três termos: custo médio dos caminhos dos pares atendidos,
comprimento total das linhas com peso fixo e penalidade por par sem caminho.

*Implementado* (`src/Optimizer/Model/Evaluator.cs`), com D = diagonal do mapa:

    F = custo_médio / D + 0,02 · comprimento / D + 5 · demanda_sem_caminho / demanda_total

A média é ponderada pela taxa de cada par; a baldeação custa 0,10 · D. Uma rede
que não atende ninguém vale 5, mais do que custam o caminho médio e o trilho de
uma rede razoável. Redes inválidas recebem 1000 + excesso de travessias.
Usar zero para a média quando não houver pares atendidos; a penalidade deve fazer
uma rede que não atende ninguém perder para uma rede viável com atendimento.
Definir e registrar os pesos na implementação, usando as mesmas unidades de
distância e os mesmos pesos em todas as comparações do mesmo experimento.

Redes que excedem recursos são inválidas, independentemente do fitness.
Não entram no fitness filas, urgência, mudanças na rede anterior, transientes,
demanda futura, calendário ou capacidade de embarque.

## Tratamento da restrição de travessias

*Atualização (2026-12-06):* dois tratamentos, escolhidos em `GaParameters.Constraint`
e comparados nos experimentos:

- **Penalidade** (pena de morte graduada): a rede que estoura fica na população
  com fitness 1000 + excesso.
- **Reparo** (padrão): antes de avaliar, o filho que estoura é cortado num trecho
  sobre a água sorteado; o pedaço maior fica na linha e o menor vai para uma
  linha vazia ou é descartado. Repete até caber. Cada corte remove ao menos uma
  travessia e não cria nenhuma.

No problema sintético de 30 estações com rio e 2 travessias, 10 sementes cada:
penalidade 0,2750 ± 0,0048 e reparo 0,2805 ± 0,0064 (guloso 0,4026).

## Escolha do upgrade da semana

*Atualização (2026-12-06):* o jogo dá uma locomotiva por semana e o jogador escolhe
mais um item. `UpgradeStudy` roda o mesmo AG (mesmas sementes) sobre o snapshot com
cada opção somada ao estoque: vagão/baldeação (só a locomotiva, já que o modelo
estático não tem capacidade), linha e túnel/ponte. Recomenda a de menor fitness;
empate fica com vagão/baldeação. Vale o melhor de N sementes por opção (3 no jogo).

## O que fica e o que sai

Ficam captura do snapshot, AG com seleção por torneio, elitismo, crossover e
mutações de rotas, preview, gráfico de convergência e aplicação manual.
Manter inicialmente a integração C# / Rust existente evita acrescentar uma
reescrita de linguagem à redução de escopo.

Saem da entrega acadêmica: modo automático, upgrades, estações futuras, modelos
de demanda e lotação, edição incremental da rede, otimização de vagões e sentidos
de loops, busca local, autópsia de game over e testes de sobrevivência prolongada.
As notas e resultados anteriores continuam como histórico, não como requisitos.

A UI final precisa de capturar, otimizar, visualizar e aplicar. Expor somente
população, gerações, taxa de mutação e semente; os demais parâmetros ficam fixos.

## Validação e conclusão

Comparar o AG com uma construção gulosa por vizinho mais próximo, usando o mesmo
snapshot, recursos e fitness. Executar o AG com sementes registradas e limite
por gerações, sem parada por tempo, para facilitar a repetição dos experimentos.

Registrar fitness inicial e final, pares sem caminho, comprimento da rede e
tempo de execução. Relatar a variação entre sementes, mesmo quando o AG não
superar a referência. Verificar restrições e conferir se a rede aplicada coincide
com a solução exibida. Continuar jogando serve apenas como demonstração opcional.

A entrega termina com um snapshot reproduzível, uma execução completa do AG,
uma rede válida visualizada/aplicada e uma comparação com a referência gulosa.

## Sequência de implementação

1. [x] Snapshot reduzido ao modelo estático; reset da demanda ao aplicar.
2. [x] Fitness estático; genoma de rotas abertas com um trem por linha.
3. [x] Automação, upgrades, self-test, validação dinâmica, autópsia e núcleo
   Rust removidos do repositório. UI reduzida a capturar, otimizar,
   visualizar e aplicar. A aplicação é recusada se o mapa mudou após a captura.
4. [x] Referência gulosa implementada e comparada no Bench e no painel.
5. [ ] Rodar os experimentos num snapshot de Londres (Bench, 10+ sementes) e
   conferir no jogo que a rede aplicada coincide com a exibida.

*Atualização:* o núcleo foi reescrito em C# puro (`src/Optimizer`) em vez de manter
o Rust, para compilar no Windows com um único SDK e para separar a modelagem da
integração com o jogo.
