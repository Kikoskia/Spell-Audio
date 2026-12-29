# Revisão técnica do Spell Audio 1.1

Este documento descreve o que o aplicativo lê, como decide tocar um som e quais dados permanecem no computador. O projeto ainda não recebeu autorização da equipe do RubinOT. O aviso ao iniciar pede uma confirmação do usuário. Não há consulta de permissões ao servidor.

A principal questão para revisão é se o RTC permite transformar texto e mudanças visuais em áudio. Isso inclui magias de outros jogadores, perda de vida e mensagens do Server Log. Um efeito audível pode chamar atenção para algo que já estava na tela.

## Ciclo de uma sessão

1. Ao abrir, o app procura o Tibia, valida o catálogo e prepara em memória as magias e alguns efeitos frequentes. A saída de áudio permanece parada. O carregamento de outras variações de combate continua em segundo plano.
2. Depois de **Iniciar** e da confirmação, o usuário tem três segundos para ativar o jogo. Uma janela translúcida permite marcar a área de magias e, opcionalmente, as últimas linhas do Server Log. A janela de seleção fecha antes da primeira captura.
3. O app exige um título no formato `RubinOT Client - Personagem`. Além de filtrar o título, verifica o identificador da janela, o ID do processo proprietário, os limites e o foco. Ele não abre o processo do jogo.
4. O monitor lê uma faixa de 48 pixels de altura no topo da área interna do cliente. O detector procura duas barras horizontais compatíveis, com bordas, preenchimento e números. São necessárias leituras válidas separadas por pelo menos 120 ms para liberar música e efeitos.
5. O app verifica novamente as barras a cada 40 ms aproximadamente. Se uma leitura falhar, pausa o áudio. Ao perder o foco, pausa a música, interrompe os efeitos, descarta o estado de reconhecimento e passa a conferir a janela em intervalos maiores. A retomada exige nova confirmação visual. Se o título ou os limites mudarem, encerra a sessão.
6. **Parar** interrompe música, efeitos, temporizador e leitura. O cache de efeitos permanece disponível até trocar a instalação ou fechar o programa. Um resultado de OCR ou um efeito carregado depois da parada não deve reiniciar o áudio.

A intenção é manter o app em silêncio no login. A detecção usa sinais visuais, sem confirmação do servidor. A transição pode levar um intervalo de verificação, além dos buffers do dispositivo. O layout, a escala ou uma barra totalmente vazia podem levar a uma pausa mesmo com o personagem conectado.

## Áreas lidas

| Área | Frequência solicitada | Como é usada |
| --- | --- | --- |
| Topo da janela | A cada 40 ms durante o jogo | Verifica vida e mana. Uma queda de pelo menos 0,3 ponto percentual na vida pode disparar um impacto genérico. |
| Magias, de 85 × 30 a 800 × 400 pixels | A cada 4 ms até 90 mil pixels e 8 ms acima disso | Filtra amarelo, compara a máscara com a anterior e procura oito padrões de texto. Se não encontrar uma frase mapeada, tenta o OCR do Windows. |
| Server Log opcional, de 200 × 24 a 1200 × 180 pixels | No máximo uma leitura a cada 85 ms e um OCR por vez | Só envia ao OCR uma máscara que mudou. A primeira leitura estabelece a referência. As seguintes procuram novas linhas com horário, em inglês. |

Os intervalos dependem da carga do Windows. A checagem de sobreposição usa nove pontos por retângulo selecionado. Uma janela pequena entre os pontos pode aparecer na captura. Ao trocar de aba no jogo, outro conteúdo pode ocupar a área do log. Não inclua conversas, dados pessoais ou notificações.

## O que dispara os sons

A lista de magias mapeia frases para IDs locais. O Server Log pode acrescentar indícios de dano, ataques com uma arma identificada, erros e bloqueios explícitos, uso de itens e runas, avanço de nível e saque. Uma linha de saque permite estimar um som de morte pela família da criatura. Há filtros para não tocar novamente a mesma linha ou contar duas vezes um dano visto também na barra.

O app não sabe qual arma está equipada, onde o personagem está ou qual ação o servidor aceitou. Por isso não inventa um ataque a cada turno nem presume que a ausência de dano seja uma falha. Se o cliente não mostrar a ação, pode faltar o som correspondente. Há risco de falsos positivos, de atraso e de perda de eventos simultâneos.

As músicas seguem uma lista embaralhada sem repetição até o fim do ciclo. O app mantém uma faixa de música por vez e uma saída separada para efeitos longos. O mixer de efeitos curtos aceita até seis reproduções simultâneas, usa PCM estéreo de 48 kHz e limita o cache a 192 MiB. Pode pular até 100 ms iniciais abaixo de −80 dBFS, preservando 1 ms antes do ataque quando disponível. Os originais não são alterados.

## Regras locais

O uso normal dispensa configuração. Quem quiser associar um efeito adicional a uma mensagem visível pode criar `%LOCALAPPDATA%\SpellAudio\eventos.txt` em UTF-8. As regras entram em vigor ao iniciar uma sessão. Cada linha contém o ID e a mensagem, separados por uma barra vertical. Linhas iniciadas por `#` são comentários.

```text
# Exemplo para um log que mostre a frase abaixo
12|Your attack missed
# Exemplo com o ID de um arquivo local de ambiente
arquivo:653|You have entered the forest
```

Use frases que o seu servidor realmente exiba. O exemplo de ambiente é ilustrativo. O OCR precisa encontrar um horário como `15:42:08` ou `15:42` antes da frase. Omita o horário na regra. A correspondência ignora maiúsculas, espaços duplicados e pontos ou exclamações finais. Valores variáveis, como quantidades de dano, fazem parte da frase. Uma regra exata tem prioridade sobre as associações padrão.

O número sem prefixo seleciona um evento e suas variações. O prefixo `arquivo:` seleciona um arquivo de efeito específico, reproduzido uma vez pelo canal de efeitos longos. O app não aceita comandos, caminhos ou URLs nessa lista. Para consultar os IDs válidos na sua instalação, compile os testes e rode `.\bin\Testes.exe catalogo`. Uma regra inválida impede o início até ser corrigida ou removida.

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

O caminho do Tibia é opcional na instalação padrão. O primeiro comando usa dados sintéticos, sem depender do jogo. Os testes de áudio e música rodam com a saída silenciada. Para conferir as transições entre músicas, o teste avança até perto do final de cada faixa. Nenhum desses comandos inicia a leitura da tela.

O teste `tempo` usa PNGs locais fornecidos pelo revisor e percorre as subpastas da pasta indicada. Busca até oito frases diferentes em recortes de referência de 440 × 155 pixels próximos ao centro. Mede 100 chegadas simuladas, desde o recorte em memória até o primeiro bloco do mixer com sinal. Não inclui renderização, captura de tela, detecção das barras, OCR, leitura do log ou saída física. O resultado não equivale ao atraso ouvido em uma partida.

Na instalação de desenvolvimento foram identificados 598 eventos, 831 arquivos de efeitos e 26 músicas. Em 305 imagens salvas do mesmo computador, o detector aceitou 302 com as barras compatíveis e rejeitou três da tela de login. Essa amostra não valida outras escalas nem substitui um teste autorizado com o RTC.

## Perguntas para a equipe do RubinOT

1. A leitura contínua dessas áreas, incluindo o Server Log e possíveis magias de outros jogadores, é permitida?
2. Há restrições quanto às mensagens, às áreas ou à frequência das leituras?
3. Existe uma interface autorizada que informe IDs de efeitos, resultados de ataques, ambiente e estado de conexão?
4. É necessário testar uma compilação específica em um ambiente indicado pela equipe antes de usar o aplicativo em servidor público?
