# Revisão técnica do Spell Audio 2.0.2

O Spell Audio é um aplicativo externo para Windows. Ele consulta informações da janela do RTC, analisa os pixels visíveis na tela e reproduz sons da instalação local do Tibia. O programa não abre o processo do jogo, não lê sua memória, não intercepta tráfego e não envia teclas, cliques ou comandos ao cliente.

Para conferir a implementação da versão publicada, veja o [código da versão 2.0.2](https://github.com/Kikoskia/Spell-Audio/tree/v2.0.2), o [mapa dos arquivos](#auditoria-do-código) e os [testes offline](#testes-offline). A [solicitação ao suporte](SUPORTE.md) inclui uma proposta de integração por uma interface oficial de eventos.

## Quando a leitura começa e termina

1. **Abertura.** O app procura o Tibia, valida o catálogo e prepara os efeitos. Nessa etapa, não captura a tela nem toca áudio.
2. **Seleção da janela.** Após a confirmação em **Iniciar**, o app se oculta por três segundos. Ao fim desse prazo, verifica a janela em primeiro plano. Confere o formato do título (`RubinOT Client - Personagem`), o identificador da janela, o ID do processo e a posição na tela. O título ajuda a identificar a janela. O app não verifica a identidade do executável.
3. **Confirmação do jogo.** O app procura as barras horizontais de vida e mana nos 48 pixels superiores da área interna do RTC. Exige leituras válidas por pelo menos 120 ms para liberar o áudio. Assim, a música e o som de perda de vida podem funcionar mesmo que os outros painéis não sejam encontrados. Uma barra vazia pode impedir a confirmação.
4. **Pausa e retomada.** Perder o foco, minimizar o jogo ou deixar de reconhecer as barras pausa a reprodução e invalida as leituras pendentes. Para retomar, o app precisa reconhecer as barras de novo. O tempo até o silêncio também depende dos buffers da saída de áudio.
5. **Encerramento.** Trocar de personagem, fechar a janela do jogo ou mudar seu título encerra a sessão. O botão **Parar** interrompe a leitura e a reprodução. Os efeitos já preparados continuam disponíveis para a próxima sessão.

No **modo automático**, depois de confirmar as barras, o app localiza os painéis na janela inteira. Se o jogador mover ou redimensionar a janela, o app pausa e refaz a detecção. A área interna do RTC precisa ficar inteiramente em um único monitor.

No **modo manual**, antes de começar a leitura, o app abre uma janela translúcida para o jogador marcar as palavras de magia e as últimas linhas do Server Log. Ele continua conferindo a faixa superior. **Enter** pula uma área e **Esc** cancela a seleção. Sem OCR, só é possível marcar as magias. Mover ou redimensionar a janela encerra a sessão nesse modo.

## Áreas e intervalos de leitura

A tabela mostra os intervalos de leitura programados para o modo automático. O tempo real depende da carga do Windows, da captura e do processamento. Esses intervalos não medem o atraso entre uma ação no jogo e o som nos alto-falantes.

| Área | Intervalo solicitado | O que o app verifica |
| --- | --- | --- |
| Faixa superior | 40 ms durante o jogo | Presença das barras. Uma queda de pelo menos 0,3 ponto percentual na vida pode gerar um impacto. |
| Janela do RTC | Normalmente 4 s | Posição dos painéis. Se não localizar a área de jogo, tenta novamente após 1 s. O quadro inteiro não passa pelo OCR. |
| Palavras de magia | 4 ms em recortes de até 90 mil pixels e 8 ms nos maiores | Isola os pixels amarelos e compara o resultado com oito padrões. Usa OCR quando necessário. |
| Centro da área de jogo | 65 ms | Compara quadros de até 640 × 448 px. Procura flashes de cor com um centro brilhante e descarta grandes mudanças de cenário. |
| Server Log | 85 ms | Confere se a aba está ativa antes e depois do OCR. Lê as últimas linhas. No modo manual, usa a área marcada pelo jogador. |
| Avisos abaixo do personagem | 170 ms | Progresso, Bestiário, missões, conquistas e frases definidas nas regras locais. |
| Lista de batalha | 380 ms | Uma única criatura identificada pode sugerir o tipo de ataque recebido. O desaparecimento de uma linha não indica, por si só, uma morte. |
| Equipamento | 550 ms, se houver referências locais | Compara o painel com recortes do jogador. Só considera a arma quando a mensagem é compatível com um ataque do próprio personagem. |
| Minimapa | 1 s | Procura referências de música e áreas com predomínio de azul próximas a outras cores. O som de litoral tem intervalo mínimo de 30 s. |

**Captura.** O app usa `Graphics.CopyFromScreen` e verifica nove pontos de cada área para detectar janelas sobrepostas. Uma sobreposição pequena pode passar entre esses pontos. Nomes e conversas podem aparecer na imagem, principalmente durante a localização dos painéis. Se o jogador mudar de aba no modo manual, o app continua lendo o retângulo escolhido.

**Leitura de texto.** O app tenta usar o OCR do Windows em inglês dos EUA e depois os idiomas do perfil. Cada leitor processa uma região por vez e evita repetir o OCR quando os pixels relevantes continuam iguais. A primeira leitura do Server Log e dos avisos serve de referência para que mensagens antigas não disparem sons. Resultados com mais de 450 ms não geram áudio. Uma falha ou espera superior a três segundos pode desativar o leitor afetado até a próxima sessão.

## Como os efeitos são escolhidos

- **Magias.** A [lista de magias](../src/magias.txt) associa 107 frases a eventos de som. Se o app identificar uma frase pelo formato das letras, já pode tocar o efeito enquanto o OCR verifica outra linha. A cor e a posição do texto nem sempre permitem distinguir quem lançou a magia.
- **Combate.** As regras usam mensagens com horário, principalmente em inglês, para identificar dano recebido ou causado, ataques que erraram o alvo, bloqueios, runas, poções e saques. O app compara até 96 combinações recentes de horário, evento e direção do dano, além do número de ocorrências. Nas mensagens de saque, considera também o nome da criatura. Assim, duas espécies que usam o mesmo som podem ser identificadas no mesmo horário. Mensagens idênticas no mesmo segundo ainda podem se confundir.
- **Criaturas.** Sem outras pistas, uma queda de vida gera um impacto genérico. O nome do atacante ou uma única criatura na lista de batalha pode sugerir uma mordida ou um golpe de garra. O nome na mensagem de saque ajuda a escolher um som de morte.
- **Animações.** O app estima o elemento e a posição estéreo de efeitos de fogo, gelo ou energia. Quando a imagem e o texto apontam para o mesmo impacto em menos de 320 ms, ele suprime a repetição. Animações sobrepostas e movimento da câmera podem prejudicar a identificação.
- **Bestiário e conquistas.** O app associa algumas mensagens em português e inglês aos efeitos 2771 e 2772. O aviso opcional de primeiro saque usa o histórico local. O app não consulta o progresso do personagem no servidor.
- **Música e ambiente.** Mensagens de entrada em cidades, cavernas, pântanos e portos podem acionar sons de ambiente. Por padrão, o app embaralha as faixas do catálogo. Uma [regra ou referência visual](#regras-locais) pode selecionar uma faixa por região. O app não lê coordenadas.

As [definições públicas do Canary](https://github.com/opentibiabr/canary/blob/df64a0754031a5168a65642b7274151da09b59a2/src/creatures/creatures_definitions.hpp) serviram de referência para interpretar os IDs. O catálogo local determina quais arquivos estão disponíveis. O Spell Audio não recebe eventos diretamente do RTC.

## Áudio e memória

O app prepara primeiro uma gravação de cada magia e os sons de alguns eventos frequentes, sem carregar o mesmo arquivo duas vezes. Depois carrega as demais variações e efeitos em segundo plano. Na instalação de teste, 53 arquivos cobriram a etapa inicial. O catálogo tinha 598 eventos, 831 arquivos de efeitos, 92 associações de ambiente e 26 músicas.

O app define o limite de memória ao preparar a saída de áudio e o mantém até trocar de instalação ou fechar o programa. Vale a primeira condição atendida na tabela.

| RAM disponível na preparação | Limite do cache em RAM |
| --- | --- |
| Pelo menos 3 GiB livres e 7,5 GiB de RAM física total | 768 MiB |
| Pelo menos 2 GiB livres | 384 MiB |
| Pelo menos 1 GiB livre | 192 MiB |
| Menos de 1 GiB livre | 96 MiB |

Na máquina de teste, os 831 efeitos carregados ocuparam cerca de 661 MiB em PCM estéreo de 16 bits a 48 kHz. Os decodificadores, a música, a interface, as imagens e o OCR também consomem memória. A tela mostra o tamanho das amostras em cache. Em máquinas com menos memória, o app preserva os sons prioritários e pode descartar os efeitos usados há mais tempo.

### Primeira carga e reabertura

Cada tarefa de preparação reutiliza seu próprio `AudioGraph` do Windows e um buffer de até 2 MiB para ler e gravar entradas do cache. Para arquivos maiores, o app aloca um buffer temporário. A inspeção dos arquivos começa enquanto o Windows prepara a saída de áudio. O app usa os mesmos bytes do Ogg para calcular a chave do cache e, quando necessário, decodificar o efeito. Usa `MediaSource` com um fluxo em memória e recria os nós de entrada e saída para cada efeito. Se o Windows não conseguir abrir a origem dessa forma, o app tenta a alternativa com `StorageFile`.

O grafo usado na conversão não está ligado a uma saída física e pode avançar mais rápido que o decodificador. Para detectar falhas, o app procura blocos de 1 ms em que todas as amostras são zero. Se encontrar algum, repete a conversão com pausas maiores. Aceita o áudio se os blocos desaparecerem ou se ocorrerem nas mesmas posições em duas leituras seguidas. Assim, preserva pausas intencionais. Se não obtiver um resultado consistente em quatro tentativas, descarta a conversão. Essa verificação ocorre fora do mixer.

Durante a conversão, o app confere o avanço da leitura a cada segundo. Se não houver progresso por dois segundos, ele interrompe a tentativa. Os limites totais por tentativa são de 9 s para efeitos curtos e 50 s para os longos.

O teste `cachelocal` da versão 2.0.2 usou uma pasta temporária e a saída de áudio silenciada. A medição começou depois da leitura do catálogo e inclui a preparação da saída. Na segunda execução, o app reutilizou os 831 efeitos sem precisar decodificá-los de novo.

| Etapa | Primeira abertura | Com cache local |
| --- | ---: | ---: |
| 53 efeitos prioritários prontos | 1,02 s | 0,22 s |
| 831 efeitos prontos, incluindo os prioritários | 21,51 s | 0,89 s |

Em uma comparação separada, fizemos três execuções de cada versão no mesmo computador, com o mesmo cache e incluindo a leitura do catálogo. A mediana até os 53 efeitos prioritários ficarem prontos caiu de 473 ms na versão 2.0.1 para 354 ms na 2.0.2. Para os 831 efeitos, a mediana caiu de 1.114 ms para 966 ms. Os tempos variam conforme o computador, o codec e a carga do sistema. Essas medições não incluem a abertura da janela nem a latência durante o jogo.

### Reprodução

O mixer soma as vozes em ponto flutuante, limita picos e reserva 24 vozes para combate, 8 para criaturas, 4 para ambiente e 4 para avisos. Ao esgotar um grupo, considera a prioridade antes de substituir uma voz. Durante a reprodução, o mixer pode pular até 100 ms de silêncio inicial abaixo de −80 dBFS, preservando 1 ms antes do ataque quando disponível. Os arquivos originais permanecem intactos.

Um efeito já carregado dispensa acesso ao arquivo e decodificação no momento do pedido. Se uma variante estiver pronta, ela pode tocar enquanto outra carrega. Há até quatro decodificadores de efeitos em paralelo. Se um efeito precisa ser decodificado na hora, o mixer recebe as amostras antes da gravação do cache em disco. O app descarta pedidos de reprodução com mais de um segundo de atraso. Sons longos fora do cache podem usar até quatro saídas auxiliares. As músicas são lidas em blocos de 64 KiB para fluxos em memória, com até duas faixas na transição de aproximadamente 1,2 s.

## Dados locais

O Spell Audio armazena seus dados em `%LOCALAPPDATA%\SpellAudio`. O arquivo `pasta.txt` guarda o caminho da pasta de sons escolhida. As capturas e os textos reconhecidos ficam apenas na memória durante o processamento. O app não grava nem transmite essas imagens ou conversas.

**Cache de efeitos.** A pasta `cache-v1` contém uma entrada `.sac` por conteúdo de origem. A chave é o SHA-256 do Ogg da instalação. A leitura confere a versão do formato, o tamanho, a posição de início do sinal, a chave e o SHA-256 do cabeçalho e do PCM. Essa conferência serve para detectar corrupção acidental. O app exige o arquivo de origem a cada carga e ignora a entrada se o conteúdo mudar. As músicas ficam fora desse cache.

A gravação usa um arquivo temporário na mesma pasta e só substitui a entrada anterior depois de gravar o arquivo inteiro. O app pode reaproveitar efeitos salvos antes de uma interrupção. O app limita o cache a 1 GiB e procura manter 512 MiB livres na unidade. Sem acesso de gravação ou sem espaço, a preparação continua na RAM. Versões antigas dos efeitos podem permanecer na pasta. Para recuperar o espaço, feche o app e exclua somente `cache-v1`. As entradas contêm áudio do jogo e ficam no computador do usuário.

**Histórico opcional.** A opção **Lembrar espécies por personagem neste computador** vem desmarcada a cada sessão. Quando ativada, depende do OCR e da leitura do Server Log. A primeira mensagem de saque de uma espécie reconhecida para aquele personagem pode gerar um aviso adicional. `historico-v1.dat` guarda até 4.096 identificadores de 16 bytes derivados de personagem e espécie, sem nomes em texto aberto. Esses identificadores são pseudônimos e podem ser correlacionados por quem já conhece os nomes. Como o histórico é local, uma espécie já registrada no Bestiário do personagem pode gerar um aviso na primeira vez que o app a identificar. Se a gravação falhar, o app avisa e mantém a informação em memória. Para zerar o histórico, feche o app e apague o arquivo.

## Regras locais

As regras são opcionais. Crie `%LOCALAPPDATA%\SpellAudio\eventos.txt` em UTF-8. Com o OCR disponível, o app lê o arquivo no início da sessão. No modo manual, é preciso marcar a área do Server Log. Substitua os exemplos por frases que apareçam no seu cliente e IDs que existam na sua instalação.

```text
# Um efeito e uma música podem compartilhar a mesma frase
ambiente:11|Welcome to Thais
musica:8|Welcome to Thais
musica:0|You are leaving Thais
12|Your attack missed
arquivo:448|You have entered the cave
```

O número sem prefixo seleciona um evento e suas variações. `arquivo:` aponta para um efeito individual, `ambiente:` usa uma associação do catálogo e `musica:` seleciona uma faixa. `musica:0` volta ao modo aleatório. Os números das músicas são IDs do catálogo. Para consultar os IDs, compile os [testes](#testes-offline) e execute `.\bin\Testes.exe catalogo`.

O log precisa exibir horário como `15:42:08` ou `15:42`. Omita o horário na regra. Os avisos centrais dispensam horário. A comparação ignora maiúsculas, espaços repetidos e pontos ou exclamações finais. O restante deve coincidir, inclusive números. Cada frase aceita um efeito e uma música. Linhas com `#` no início são comentários. O limite é de 256 KiB por arquivo e 240 caracteres por regra. A frase deve ter pelo menos três caracteres após a normalização. Não há execução de comandos, abertura de URLs ou seleção de arquivos por caminho.

### Referências visuais opcionais

O modo automático aceita até 24 recortes em PNG sem transparência. Antes de iniciar a sessão, coloque os arquivos em `%LOCALAPPDATA%\SpellAudio\referencias`. Use entre 16 e 96 pixels por dimensão, com ao menos cinco cores distinguíveis e tamanho máximo de 128 KiB por arquivo. O app não cria esses recortes.

- `arma-3.png` pode conter a parte estável do ícone de uma espada, sem números ou contadores. Os IDs aceitos são 1, de 3 a 9 e de 13 a 19, desde que existam no catálogo.
- `musica-8.png` pode conter um trecho distintivo do minimapa, sem o marcador do personagem. `musica-8-2.png` permite outra referência para a mesma faixa.

O app procura os mesmos pixels RGB em qualquer posição do painel, na mesma escala. Exige duas leituras consecutivas com o mesmo resultado e desconsidera referências conflitantes. Uma correspondência no minimapa tem prioridade sobre a última regra de música enquanto estiver presente. Alterar escala, zoom ou aparência pode invalidar um recorte. Essas imagens ficam no computador do jogador.

## Auditoria do código

| Arquivos | Responsabilidade |
| --- | --- |
| [App.cs](../src/App.cs), [Layout.cs](../src/Layout.cs) | Interface, confirmação, preferências e início da sessão |
| [Area.cs](../src/Area.cs), [Hud.cs](../src/Hud.cs), [AutoLayout.cs](../src/AutoLayout.cs) | Janela, seleção, foco, barras e localização dos painéis |
| [Monitor.cs](../src/Monitor.cs), [Tracking.cs](../src/Tracking.cs), [Pulse.cs](../src/Pulse.cs) | Captura, agendamento, invalidação de leituras e pausa |
| [Sight.cs](../src/Sight.cs), [LogReader.cs](../src/LogReader.cs), [Scene.cs](../src/Scene.cs) | Máscaras, OCR, movimento, cores e referências |
| [Events.cs](../src/Events.cs), [Discovery.cs](../src/Discovery.cs) | Regras, deduplicação, contexto, avisos e histórico |
| [LocalCache.cs](../src/LocalCache.cs) | Leitura, verificação, gravação e limites do cache de efeitos em disco |
| [Catalog.cs](../src/Catalog.cs), [Audio.cs](../src/Audio.cs), [Music.cs](../src/Music.cs) | Catálogo local, pré-carga, mixer e transições |

## Testes offline

Com o jogo fechado, abra o PowerShell na pasta do projeto. O comando abaixo compila o aplicativo e executa a suíte básica com dados sintéticos e uma simulação de sessão.

```powershell
.\Compilar.cmd testes
```

Os testes adicionais são opcionais. `ocr` usa texto sintético. Os demais comandos deste bloco usam a instalação local do Tibia. Os testes de áudio rodam com a saída silenciada.

```powershell
.\bin\Testes.exe ocr
.\bin\Testes.exe catalogo
.\bin\Testes.exe audio
.\bin\Testes.exe musica
.\bin\Testes.exe cache
.\bin\Testes.exe cachelocal
```

O teste `cache` aguarda a preparação completa sem gravar os efeitos em disco. O `cachelocal` usa uma pasta temporária para duas rodadas, verifica o reaproveitamento dos efeitos no mixer e remove a pasta no fim. Reserve cerca de 1,2 GiB livres para o teste completo. A suíte básica também simula falhas de gravação, alterações no arquivo de origem, dados corrompidos e lacunas no áudio.

Os comandos a seguir percorrem uma pasta de capturas em PNG e suas subpastas. Substitua `D:\Amostras` pela pasta das suas imagens. O teste `tempo` também usa os sons da instalação local.

```powershell
.\bin\Testes.exe telas "D:\Amostras"
.\bin\Testes.exe tempo "D:\Amostras"
```

Para indicar uma instalação diferente, acrescente o caminho do Tibia ao fim dos comandos `catalogo`, `audio`, `musica`, `cache`, `cachelocal` ou `tempo`.

Em uma amostra de 322 capturas da mesma instalação, o detector localizou a área de jogo em 317, a lista de batalha em 303 e a aba ativa do Server Log em 42. Encontrou minimapa e equipamento em 317 e reconheceu ao menos um padrão rápido de magia em 71. Como as imagens não foram classificadas manualmente uma a uma, esses números indicam quantas vezes o detector encontrou cada elemento. Não permitem calcular a taxa de acerto. Os testes sintéticos cobrem as barras entre 100% e 200%. Alguns rótulos laterais podem deixar de ser reconhecidos em escalas fracionárias.

O teste `tempo` simula 100 leituras de recortes com até oito magias. Mede o intervalo entre o quadro já disponível em memória e o primeiro bloco com sinal no mixer. Na amostra com oito magias e intervalo de 4 ms entre leituras, a mediana foi de 7,31 ms e o percentil 95 foi de 12,94 ms. Ficam fora da medição a renderização do jogo, a captura real, as barras, o OCR, o log e a saída física. Os testes offline não avaliam a compatibilidade com o anticheat do RTC.
