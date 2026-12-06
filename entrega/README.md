# Trabalho Final de Otimização de Sistemas

**Entrega no Canvas** em 6 de dezembro de 2026, às 23h59, por caixa de texto. O enunciado pede código-fonte e artigo em modelo de revista, como Abakós, SBC ou IEEE. O trabalho vale 10 pontos e pode ser feito em grupos de até três pessoas. O enunciado prevê uma proposta para parecer antes da implementação. [Página da atividade](https://pucminas.instructure.com/courses/283124/assignments/1435021) · [Enunciado da disciplina](https://pucminas.instructure.com/courses/283124/files?preview=18061919)

## Onde encontrar cada parte

| Parte | Local |
|---|---|
| Recorte acadêmico e sequência de implementação | [Escopo acadêmico](../vault/Escopo%20acad%C3%AAmico.md) |
| Modelo, fitness, algoritmo genético e referência gulosa | [Núcleo de otimização](../src/Optimizer/) |
| Captura do snapshot, reset da demanda e aplicação no jogo | [Integração com o jogo](../src/MiniMetroGA/Integration/) |
| Execução dos experimentos fora do jogo | [Bench](../src/Bench/) |
| Compilação, controles e demonstração | [README do projeto](../README.md#compilar) |
| Estrutura e materiais do artigo | [Artigo](artigo/) |
| Cenário, protocolo e resultados | [Experimentos](experimentos/) |

## Checklist da entrega

- [ ] Confirmar o parecer da proposta e o recorte adotado no artigo.
- [ ] Conferir o código-fonte e registrar o commit correspondente à versão entregue.
- [x] Registrar o cenário reproduzível, as configurações, os resultados e as limitações do estudo experimental.
- [ ] Compilar o artigo (IEEE, `artigo/main.tex`), revisar o texto e completar os autores do grupo. Três trabalhos relacionados de revistas a partir de 2023 já estão citados.
- [ ] Conferir como disponibilizar o código e o artigo pela caixa de texto do Canvas.

O mod captura o snapshot com o mapa congelado, roda o algoritmo genético e a referência gulosa com o fitness estático e aplica a rede reiniciando a demanda de todas as estações. Os experimentos em três snapshots de Londres estão em [experimentos](experimentos/).
