# Revisão técnica do Spell Audio 1.2.0

**Reutilização do código.** Qualquer pessoa pode adaptar, integrar e redistribuir o código em projetos abertos ou fechados sob a [licença 0BSD](../LICENSE). A autorização para uso no RTC cabe à equipe do RubinOT. O [modelo de solicitação](SUPORTE.md) inclui uma proposta de integração oficial.

Este documento descreve o que o aplicativo lê, como decide tocar um som e quais dados permanecem no computador. O projeto ainda não recebeu autorização da equipe do RubinOT. O aviso ao iniciar pede uma confirmação do usuário. Não há consulta de permissões ao servidor.

A principal questão para revisão é se o RTC permite transformar texto e mudanças visuais em áudio. Isso inclui magias de outros jogadores, perda de vida e mensagens do Server Log. Um efeito audível pode chamar atenção para algo que já estava na tela.

## Ciclo de uma sessão

1. Ao abrir, o app procura o Tibia, valida o catálogo e prepara uma variação de cada magia e de alguns efeitos frequentes. O app reaproveita os arquivos em comum. A saída de áudio permanece parada. As demais variações e outros efeitos de combate carregam em segundo plano.
2. Depois de **Iniciar** e da confirmação, o usuário tem três segundos para ativar o jogo. O app confere a janela antes da seleção. Uma janela translúcida fica sobre a área interna do cliente e fecha antes da primeira captura. O usuário pode pular cada área com Enter. Sem OCR disponível, a etapa do log é omitida.
3. O app exige um título no formato `RubinOT Client - Personagem`. Além de filtrar o título, verifica o identificador da janela, o ID do processo proprietário, os limites e o foco. Ele não abre o processo do jogo.
4. O monitor lê uma faixa de 48 pixels de altura no topo da área interna do cliente. O detector procura duas barras horizontais compatíveis, com bordas, preenchimento e números. São necessárias leituras válidas separadas por pelo menos 120 ms para liberar música e efeitos.
5. O app verifica novamente as barras a cada 40 ms aproximadamente. Se uma leitura falhar, pausa o áudio. Ao perder o foco, pausa a música, interrompe os efeitos, descarta o estado de reconhecimento e passa a conferir a janela em intervalos maiores. A retomada exige nova confirmação visual. Se o título ou os limites mudarem, encerra a sessão.
6. **Parar** interrompe música, efeitos, temporizador e leitura. O cache de efeitos permanece disponível até trocar a instalação ou fechar o programa. Um resultado de OCR ou um efeito carregado depois da parada não deve reiniciar o áudio.

A intenção é manter o app em silêncio no login. A detecção usa sinais visuais, sem confirmação do servidor. A transição pode levar um intervalo de verificação, além dos buffers do dispositivo. O layout, a escala ou uma barra totalmente vazia podem levar a uma pausa mesmo com o personagem conectado.

## Áreas lidas

| Área | Frequência solicitada | Como é usada |
| --- | --- | --- |
| Topo da janela | A cada 40 ms durante o jogo | Verifica vida e mana. Uma queda de pelo menos 0,3 ponto percentual na vida pode disparar um impacto genérico. |
| Magias opcionais, de 85 × 30 a 800 × 400 pixels | A cada 4 ms até 90 mil pixels e 8 ms acima disso | Filtra amarelo, compara a máscara com a anterior e procura oito padrões de texto. Também tenta o OCR quando não há correspondência ou há indícios de linhas adicionais. |
| Server Log opcional, de 200 × 24 a 1200 × 180 pixels | No máximo uma leitura a cada 85 ms e um OCR por vez | Só envia ao OCR uma máscara que mudou. A primeira leitura estabelece a referência. As seguintes procuram novas linhas com horário, em inglês. |

Sem área de magias, o temporizador passa a solicitar uma verificação a cada 40 ms. Sem nenhuma área selecionada, a única captura é a faixa das barras. Os intervalos dependem da carga do Windows. A checagem de sobreposição usa nove pontos por área, inclusive na faixa superior antes e depois da captura. Uma janela pequena entre os pontos pode aparecer na imagem. Ao trocar de aba no jogo, outro conteúdo pode ocupar a área do log. Não inclua conversas, dados pessoais ou notificações.

O monitor ignora resultados de OCR com mais de 450 ms. Linhas atrasadas do log atualizam a referência sem disparar sons. Esse limite vale para o resultado do reconhecimento. Um arquivo ainda não carregado pode levar mais tempo para tocar. Se o OCR falhar ou ficar pendente por mais de três segundos, o app pode suspender a leitura afetada até a próxima sessão. Os padrões rápidos continuam disponíveis. Para tentar de novo, use **Parar** e **Iniciar**.

## O que dispara os sons

A lista de magias mapeia frases para IDs locais. O Server Log pode acrescentar indícios de dano, ataques com uma arma identificada, erros e bloqueios explícitos, uso de itens e runas, avanço de nível e saque. Uma linha de saque permite estimar um som de morte pela família da criatura. O filtro distingue dano causado de dano recebido e tenta evitar a duplicação entre o log e a barra de vida. O histórico usa até 96 combinações de horário, efeito e direção do dano. Duas ocorrências com o mesmo horário, efeito e número de linhas visíveis podem ser confundidas, especialmente sem os segundos no horário.

O app não sabe qual arma está equipada, onde o personagem está ou qual ação o servidor aceitou. Por isso não inventa um ataque a cada turno nem presume que a ausência de dano seja uma falha. Se o cliente não mostrar a ação, pode faltar o som correspondente. Há risco de falsos positivos, de atraso e de perda de eventos simultâneos.

As músicas seguem uma lista embaralhada sem repetição até o fim do ciclo. O app mantém uma faixa de música por vez e uma saída separada para efeitos longos. O mixer de efeitos curtos aceita até seis reproduções simultâneas, usa PCM estéreo de 48 kHz e limita o cache a 192 MiB. Pode pular até 100 ms iniciais abaixo de −80 dBFS, preservando 1 ms antes do ataque quando disponível. Os originais não são alterados.

O cache preserva os efeitos preparados ao abrir o app. Quando precisa de espaço, descarta primeiro os efeitos extras usados há mais tempo. A pré-carga de combate e os pedidos durante o jogo compartilham até quatro decodificadores. Se uma variação estiver pronta, o app pode usá-la enquanto outra carrega. Uma solicitação de efeito curto sob demanda vence em um segundo. A música é carregada em blocos de 64 KiB e reproduzida a partir de um fluxo em memória.

## Regras locais

O uso normal dispensa configuração. Quem quiser associar um efeito adicional a uma mensagem visível pode criar `%LOCALAPPDATA%\SpellAudio\eventos.txt` em UTF-8. O app lê o arquivo apenas ao iniciar uma sessão com o Server Log selecionado. Cada linha contém o ID e a mensagem, separados por uma barra vertical. Linhas iniciadas por `#` são comentários.

```text
# Exemplo para um log que mostre a frase abaixo
12|Your attack missed
# Exemplo com o ID de um arquivo local de ambiente
arquivo:653|You have entered the forest
```

Use frases que o seu servidor realmente exiba. O exemplo de ambiente é ilustrativo. O OCR precisa encontrar um horário como `15:42:08` ou `15:42` antes da frase. Omita o horário na regra. A correspondência ignora maiúsculas, espaços duplicados e pontos ou exclamações finais. Valores variáveis, como quantidades de dano, fazem parte da frase. Uma regra exata tem prioridade sobre as associações padrão.

O número sem prefixo seleciona um evento e suas variações. O prefixo `arquivo:` seleciona um arquivo de efeito específico, reproduzido uma vez pelo canal de efeitos longos. O app não aceita comandos, caminhos ou URLs nessa lista. Para consultar os IDs válidos na sua instalação, compile os testes e rode `.\bin\Testes.exe catalogo`. Se uma regra for inválida, o aviso indica a linha a corrigir. Para continuar sem usar as regras, pule a seleção do log.

## Auditoria do código

| Arquivo | Responsabilidade |
| --- | --- |
| [App.cs](../src/App.cs) e [Layout.cs](../src/Layout.cs) | Confirmação, pasta do Tibia, controles e sessão |
| [Area.cs](../src/Area.cs) | Seleção, título, foco, posição e única chamada a `Graphics.CopyFromScreen` |
| [Hud.cs](../src/Hud.cs), [Monitor.cs](../src/Monitor.cs) e [Pulse.cs](../src/Pulse.cs) | Barras, bloqueio de áudio, pausa, temporização e descarte de resultados antigos |
| [Sight.cs](../src/Sight.cs) e [LogReader.cs](../src/LogReader.cs) | Filtros de cor e OCR local |
| [Events.cs](../src/Events.cs) e [magias.txt](../src/magias.txt) | Condições de reprodução, regras e supressão de repetições |
| [Catalog.cs](../src/Catalog.cs) | Leitura dos índices locais de arquivos, efeitos, ambiente, itens e música |
| [Audio.cs](../src/Audio.cs) e [Music.cs](../src/Music.cs) | Cache, mixagem, leitura de Ogg, música e efeitos longos |
| [Compilar.cmd](../Compilar.cmd) e [app.manifest](../src/app.manifest) | Compilação e execução com as permissões do usuário |

Como referência para interpretar os IDs, foram consultadas as [definições públicas do projeto Canary](https://github.com/opentibiabr/canary/blob/df64a0754031a5168a65642b7274151da09b59a2/src/creatures/creatures_definitions.hpp). As associações são aproximações. O catálogo local determina quais arquivos existem.

**Arquivos e rede.** O programa consulta `catalog-sound.json`, o índice `sounds-….dat` e os arquivos `sound-….ogg` do Tibia. Não precisa ler a pasta do RubinOT. Salva somente a preferência de pasta em `%LOCALAPPDATA%\SpellAudio\pasta.txt`. O título e as imagens são processados em memória. O filtro do log guarda temporariamente resumos numéricos das mensagens recentes. Não há telemetria, interceptação de pacotes, leitura da memória do jogo, injeção de DLLs, drivers, hooks, envio de cliques ou comandos. Uma tela bloqueada não aciona outro método de captura.

## Como testar com o jogo fechado

```powershell
.\Compilar.cmd testes
.\bin\Testes.exe catalogo "D:\Jogos\Tibia"
.\bin\Testes.exe audio "D:\Jogos\Tibia"
.\bin\Testes.exe musica "D:\Jogos\Tibia"
.\bin\Testes.exe tempo "D:\Testes\Imagens" "D:\Jogos\Tibia"
```

O caminho do Tibia é opcional na instalação padrão. O primeiro comando usa dados sintéticos, sem depender do jogo. Além dos testes individuais, ele compila e executa uma [simulação de sessão](../tests/simulacao/Simulation.cs) com o monitor, os eventos e o temporizador do aplicativo. A simulação substitui captura, OCR e áudio por componentes de teste, conferindo inclusive a perda de foco durante a captura, o login, a retomada, as áreas puladas e o descarte de resultados atrasados. Os testes de áudio e música rodam com a saída silenciada. Para conferir as transições entre músicas, o teste avança até perto do final de cada faixa. Nenhum desses comandos inicia a leitura da tela.

O teste `tempo` usa PNGs locais fornecidos pelo revisor e percorre as subpastas da pasta indicada. Busca até oito frases diferentes em recortes de referência de 440 × 155 pixels próximos ao centro. Mede 100 chegadas simuladas, desde o recorte em memória até o primeiro bloco do mixer com sinal. Não inclui renderização, captura de tela, detecção das barras, OCR, leitura do log ou saída física. O resultado não equivale ao atraso ouvido em uma partida.

Na instalação de desenvolvimento foram identificados 598 eventos, 831 arquivos de efeitos e 26 músicas. Em 305 imagens salvas do mesmo computador, o detector aceitou 302 com as barras compatíveis e rejeitou três da tela de login. Essa amostra não valida outras escalas nem substitui um teste autorizado com o RTC.

## Perguntas para a equipe do RubinOT

1. A leitura contínua dessas áreas, incluindo o Server Log e possíveis magias de outros jogadores, é permitida?
2. Há restrições quanto às mensagens, às áreas ou à frequência das leituras?
3. Já existe uma interface autorizada que informe IDs de efeitos, resultados de ataques, ambiente e estado de conexão? Se ainda não existir, seria possível oferecer um canal local opcional, somente de leitura, limitado aos sons que o próprio cliente decidir reproduzir?
4. É necessário testar uma compilação específica em um ambiente indicado pela equipe antes de usar o aplicativo em servidor público?
