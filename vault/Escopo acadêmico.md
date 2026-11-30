# Escopo acadêmico

Decisão de escopo em 2026-10-13. Este documento define a versão simplificada
pretendida. O reset ao aplicar já está implementado; os demais cortes abaixo
continuam sendo propostas para as próximas etapas.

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
  destino. Cada par válido tem o mesmo peso; não há geração ou simulação de filas.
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
Usar zero para a média quando não houver pares atendidos; a penalidade deve fazer
uma rede que não atende ninguém perder para uma rede viável com atendimento.
Definir e registrar os pesos na implementação, usando as mesmas unidades de
distância e os mesmos pesos em todas as comparações do mesmo experimento.

Redes que excedem recursos são inválidas, independentemente do fitness.
Não entram no fitness filas, urgência, mudanças na rede anterior, transientes,
demanda futura, calendário ou capacidade de embarque.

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

1. Reset implementado: o snapshot ignora passageiros e o jogo os remove ao
   aplicar. Ainda falta reduzir os outros dados do contrato do snapshot.
2. Implementar o fitness estático e restringir o genoma a rotas abertas e um
   trem por linha. Reaproveitar apenas os operadores compatíveis.
3. Remover chamadas de automação e upgrades, simplificar a UI e a aplicação
   para a rede reiniciada. Recusar aplicação se o cenário mudou após a captura.
4. Comparar com a referência, conferir aplicação no jogo e remover os módulos
   dinâmicos sem uso. Atualizar a documentação operacional para o código final.

Não basta zerar pesos na configuração: a versão final deve retirar do caminho
de execução os cálculos e módulos que ficaram fora do escopo.
