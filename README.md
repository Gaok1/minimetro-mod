# MiniMetroGA

Mod do **Mini Metro** que calcula uma rede com um **algoritmo genético** e
aplica a solução como um novo experimento, sem atraso acumulado da rede anterior.

- O cálculo considera estações sem filas e trens sem passageiros herdados.
- Ao aplicar, pausa o jogo, remove a rede antiga, libera os recursos e zera
  passageiros, cronômetros de lotação e efeitos de superlotação agendados.
- Reconstrói as linhas e aloca a frota imediatamente, sem esperar trens antigos.
- Mantém mapa, recursos, semana e placar; passageiros removidos não viram pontos.
- Se a aplicação falhar, informa o problema e mantém o jogo pausado.
- O núcleo continua em Rust, com UI e integração com o jogo em C#.

Este reset já está implementado. Outros cortes propostos para a faculdade estão
em [Escopo acadêmico](vault/Escopo%20acadêmico.md) e ainda não foram todos implementados.
O modelo continua estimando a demanda e a lotação que a nova rede pode gerar;
ele desconsidera o atraso **herdado** da partida.

## Atalhos

| Tecla | Ação |
|---|---|
| F8 | abre/fecha o painel |
| F9 | pausa/retoma o jogo |
| F10 | roda o AG |
| F11 | aplica a melhor solução |

## Testar uma solução no mesmo mapa

Na aba **Controle** (F8), clique em **Bloquear novas estações**, otimize (F10),
aplique (F11) e retome o jogo (F9). Deixe o **modo automático desligado** para
observar a mesma rede sem novas aplicações zerando as filas.

O botão passa a **Liberar novas estações**. Ao liberar, o agendamento retoma
com o tempo restante, sem aparecerem todas as estações atrasadas de uma vez.
O bloqueio vale para a partida atual. Passageiros, demanda, calendário e upgrades
continuam; ele bloqueia apenas o surgimento de estações. O AG ignora as futuras
enquanto o bloqueio estiver ligado.

No self-test, para aplicar uma única solução e observar seu desempenho:

```bash
MINIMETROGA_SELFTEST=london MINIMETROGA_SELFTEST_START_WEEK=6 \
MINIMETROGA_SELFTEST_FREEZE_STATIONS=1 MINIMETROGA_SELFTEST_SINGLE_SOLUTION=1 \
MINIMETROGA_SELFTEST_SECONDS=180 MINIMETROGA_SELFTEST_QUIT=1 <jogo>/MiniMetroGA/run.sh
```

No NixOS, acrescente `steam-run` antes do `run.sh`. Para testar também a retomada,
`MINIMETROGA_SELFTEST_RELEASE_STATIONS_AFTER=30` libera novas estações após
30 segundos de observação. O log verifica que a contagem ficou fixa até liberar.

## Estrutura

```
MiniMetroGA/
  bin/          MiniMetroGA.dll (o mod) + libmmopt.so / mmopt.dll (núcleo nativo)
  lib/          UnityEngine.IMGUIModule.dll não-stripada + netstandard.dll
  src/          código-fonte C#
  native/mmopt/ núcleo nativo em Rust (AG + avaliador) e o mmopt-bench
  problems/     last.bin: o último problema enviado ao núcleo (para o bench)
  tools/        StripAudit (audita uma DLL contra a BCL stripada do jogo,
                inclusive métodos de tipo genérico como List<int>),
                citydump (extrai trens/cidades/rios do resources.assets) e
                validate (compara previsto x medido no jogo)
  vault/        vault Obsidian com a documentação  ← comece por "00 - Índice"
  build.ps1     build/instalação no Windows
  build.sh      build/instalação no Linux
  linux/run.sh  lançador Linux (Doorstop via LD_PRELOAD)
  MiniMetroGA.log
```

## Compilar

```powershell
.\build.ps1            # compila e instala
.\build.ps1 -Run -Tail # compila, abre o jogo e segue o log
```

Precisa do .NET SDK no PATH. O núcleo nativo (o otimizador) sai do `cargo`
(alvo `i686-pc-windows-msvc`, o jogo de Windows é 32 bits), se houver Rust
instalado; `-NoNative` pula. Sem Rust no Windows, dá para compilar a DLL no Linux
(`./build.sh --windows-dll`, abaixo) e o csproj a instala.

### Linux (build nativo da Steam)

```bash
./build.sh                 # baixa Doorstop + lib/, compila e instala em <jogo>/MiniMetroGA
./build.sh --run --tail    # idem, abre o jogo e segue o log
```

Depois, na Steam, em **Mini Metro → Propriedades → Opções de inicialização**:

```
"/home/<você>/.local/share/Steam/steamapps/common/MiniMetro/MiniMetroGA/run.sh" %command%
```

Se o jogo estiver em outro lugar: `./build.sh --game-dir <pasta>`. O `build.sh`
também compila o núcleo nativo com `cargo` (`--no-native` pula), e
`./build.sh --windows-dll` compila o núcleo para o jogo de Windows (x86, com
mingw), sem precisar do jogo instalado. No NixOS o
`dotnet` e o `cargo` vêm sozinhos via `nix shell`. Detalhes em
`vault/Linux - build nativo.md` e `vault/Núcleo nativo (Rust).md`.

### Núcleo nativo fora do jogo

```bash
cd native/mmopt
cargo run --release --bin mmopt-bench -- synth --active 40 --future 8 --week 6
cargo run --release --bin mmopt-bench -- file "<jogo>/MiniMetroGA/problems/last.bin" --change 0 --transient 0
```

Recomendação de upgrade num problema gravado (base, controle e cada oferta):

```bash
cargo run --release --bin mmopt-bench -- upgrade "<jogo>/MiniMetroGA/problems/last.bin"
```

Teste de ponta a ponta sem mão humana (o mod abre Londres e joga sozinho, como
o modo automático: pausa, otimiza, aplica, escolhe o upgrade):

```bash
MINIMETROGA_SELFTEST=london MINIMETROGA_SELFTEST_SECONDS=1800 \
MINIMETROGA_SELFTEST_QUIT=1 <jogo>/MiniMetroGA/run.sh
```

No NixOS, o executável da Steam precisa de `steam-run` na frente do `run.sh`.

Para não esperar o fim de jogo, `MINIMETROGA_SELFTEST_START_WEEK=N` pula a
partida para a semana N antes da primeira rodada, pelo relógio do próprio jogo:
as estações daquela semana abrem, a tela de upgrade oferece as N escolhas (o
recomendador escolhe) e a demanda sai com a tensão da semana N. A rede começa
vazia. Londres na semana 6 fica pronta em ~40 s, com 29 estações.
Cada aplicação zera os passageiros; os antigos pesos de mudança e transitório
não se aplicam mais ao mod.

```bash
MINIMETROGA_SELFTEST=london MINIMETROGA_SELFTEST_START_WEEK=6 \
MINIMETROGA_SELFTEST_SECONDS=1200 MINIMETROGA_SELFTEST_QUIT=1 <jogo>/MiniMetroGA/run.sh
```

**Semente.** A cidade sai de `MINIMETROGA_SELFTEST_SEED` (o mesmo caminho do
desafio diário): lugar, forma e hora das estações, spawn de passageiros e
ofertas de upgrade. Sem a variável a semente é sorteada e logada, então toda
partida dá para repetir. O log traz a impressão digital do mapa
(`SELFTEST mapa: 54 estacoes (3 ativas), 74369843`); mesma semente, mesma
impressão. Cada partida acrescenta uma linha em `MiniMetroGA/selftest.jsonl`
(placar, semana, linhas apagadas, autópsia), com `MINIMETROGA_SELFTEST_LABEL`
para separar configurações.

Os testes antigos de sobrevivência e autópsia documentam a versão incremental.
Seus placares não são comparáveis aos deste modo, que remove os passageiros a
cada aplicação. O log informa quantos passageiros foram zerados.

Validação do modelo contra o jogo (congela a rede em janelas e mede o que o
modelo previu; ver `vault/Validação do modelo.md`):

```bash
MINIMETROGA_SELFTEST=london MINIMETROGA_SELFTEST_MODE=validate \
MINIMETROGA_VALIDATE_FROM_DAY=8 MINIMETROGA_SELFTEST_QUIT=1 <jogo>/MiniMetroGA/run.sh
python3 tools/validate/analyze.py "<jogo>/MiniMetroGA/validation.jsonl"
```

## Documentação

Abra a pasta `vault/` no Obsidian (ou leia os `.md` direto). Comece por
`00 - Índice.md`. Tudo que o jogo faz e que entra no problema de otimização
(spawn, rios, trens, pathfinding, upgrades, dados de cada cidade) está em
`Dossiê - o problema de otimização.md`, levantado do código decompilado, e o
quanto o modelo do AG acerta está em `Validação do modelo.md`. Se for mexer no código, leia antes
`Managed stripping - o problema central.md` — este build do jogo tem metade da
BCL removida e isso muda como tudo tem que ser escrito.

## Desinstalar

Windows: apague `winhttp.dll`, `.doorstop_version`, `doorstop_config.ini` e esta pasta.
Nada dentro de `MiniMetro_Data/` foi modificado.

Linux: apague `<jogo>/MiniMetroGA/` e a opção de inicialização na Steam.
