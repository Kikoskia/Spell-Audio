# Revisão técnica do Spell Audio 2.0.1

Qualquer pessoa pode usar, adaptar e redistribuir o código em projetos abertos ou fechados sob a [licença 0BSD](../LICENSE). Os áudios de terceiros ficam fora dessa licença. A autorização de uso no RTC cabe à equipe do RubinOT. O [modelo de solicitação](SUPORTE.md) descreve a leitura de tela e propõe uma integração oficial.

## Como o app decide quando tocar

1. Ao abrir, procura o Tibia, valida o catálogo de sons e começa a preparar os efeitos. A saída permanece parada. Não há captura de tela durante essa etapa.
2. Depois de **Iniciar**, o usuário confirma que tem autorização e dispõe de três segundos para ativar o jogo. O app verifica o formato do título `RubinOT Client - Personagem`, o identificador da janela, o ID do processo proprietário, os limites da janela e o foco. O título é uma pista visual e não autentica o executável. O app não abre o processo do jogo.
3. O monitor procura as barras horizontais de vida e mana nos 48 pixels superiores da área interna do cliente. Duas leituras válidas separadas por pelo menos 120 ms liberam a música e o efeito de perda de vida. Isso vale mesmo quando os outros painéis não são reconhecidos. Uma barra vazia ou uma interface diferente pode impedir a detecção.
4. No modo automático, a primeira captura geral só acontece depois da confirmação das barras. O detector estima a escala, identifica a área de jogo e procura os demais painéis. Cada área indisponível fica sem leitura. Ao mover ou redimensionar a janela, o monitor pausa, descarta os recortes e exige nova confirmação. A janela precisa caber em um monitor.
5. O modo manual abre uma seleção translúcida antes da captura. O usuário pode marcar magias e Server Log ou pular cada área com **Enter**. Sem OCR, só há seleção de magias. Sem áreas marcadas, só a faixa superior é capturada. Mover ou redimensionar a janela nesse modo encerra a sessão.
6. Perder o foco, minimizar ou deixar de exibir as barras pausa a reprodução e invalida resultados pendentes. Mudar o título ou trocar de personagem encerra a sessão. **Parar** desliga o monitor e o áudio. Os efeitos em RAM permanecem disponíveis até trocar de instalação ou fechar o app. O cache em disco permanece entre sessões.

O objetivo é manter o login em silêncio. A confirmação é visual e pode falhar. A interrupção do som depende também do intervalo de verificação e dos buffers do dispositivo.

## Áreas e intervalos de leitura

| Área | Intervalo solicitado | Uso |
| --- | --- | --- |
| Faixa superior | 40 ms durante o jogo | Confere as barras. Uma queda de pelo menos 0,3 ponto percentual na vida pode gerar um impacto. |
| Janela do jogo | Na calibração, depois de mudanças e normalmente a cada 4 s | Localiza painéis. Se a área de jogo não aparecer, tenta novamente após 1 s. O quadro inteiro não vai para o OCR. |
| Palavras de magia | 4 ms até 90 mil pixels e 8 ms acima disso | Filtra amarelo, compara a máscara e procura oito padrões de texto. O OCR complementa a leitura quando necessário. |
| Centro da área de jogo | 65 ms | Compara dois quadros de até 640 × 448 px. Procura surtos de cor com núcleo brilhante e rejeita grandes mudanças de cenário. |
| Server Log | 85 ms | No automático, confere a aba ativa na captura e ao receber o resultado. Recorta só as últimas linhas para o OCR. O modo manual depende da área marcada. |
| Avisos abaixo do personagem | 170 ms | Procura mensagens de progresso, Bestiário, missões, conquistas e regras locais. |
| Lista de batalha | 380 ms | Uma única espécie reconhecida pode sugerir o tipo de ataque recebido. O desaparecimento de uma linha não significa morte. |
| Equipamento | 550 ms, com referências locais | Compara o painel com recortes fornecidos pelo usuário. A arma só é considerada em mensagens compatíveis com ataques próprios. |
| Minimapa | 1 s | Procura predomínio de azul em área mista e referências locais de música. A estimativa de litoral tem intervalo mínimo de 30 s entre efeitos. |

Os intervalos dependem da carga do Windows e do tempo de captura. Sem área de magias, o temporizador usa 40 ms. Em pausa, usa 80 ms. Cada leitor de texto processa uma máscara por vez e evita repetir OCR em uma máscara idêntica. A primeira leitura de avisos e do log estabelece a referência. Resultados com mais de 450 ms não geram sons. Uma linha atrasada pode atualizar a referência para não tocar depois. Uma falha ou espera superior a três segundos pode desativar o leitor afetado até a próxima sessão.

A captura usa `Graphics.CopyFromScreen`. A verificação de sobreposição amostra nove pontos por área. Uma janela pequena pode passar entre eles. Durante a calibração, chats e dados pessoais podem aparecer no quadro. Mudar uma aba ou reposicionar um painel também pode colocar outro conteúdo sob um recorte. A validação da aba reduz o risco no log automático. Evite expor conteúdo sensível e use o modo manual para limitar as áreas lidas. O app não tenta contornar bloqueios de captura.

## Como os efeitos são escolhidos

- A lista de [magias](../src/magias.txt) relaciona 107 frases a eventos. O app também pode reconhecer uma magia de outra pessoa. A leitura de formas pode disparar um som enquanto o OCR procura outra linha.
- O registro de combate usa mensagens com horário, principalmente em inglês. As regras distinguem dano recebido e causado, usos de runas e poções, saques, erros e bloqueios explícitos. Não há ataque automático a cada turno. Até 96 combinações recentes de horário, evento e direção, com contagem de ocorrências, ajudam a reduzir repetições. Mensagens idênticas no mesmo segundo podem se confundir.
- Uma queda de vida sem contexto usa um impacto genérico. O atacante explícito ou uma espécie isolada na lista de batalha pode sugerir, por exemplo, mordida ou garra. O nome no saque ajuda a escolher uma família de sons de morte. O OCR e a associação de nomes podem errar.
- Surtos visuais compatíveis com fogo, energia e gelo recebem posição estéreo aproximada. O app reduz repetições entre pistas visuais e mensagens do mesmo efeito. Isso não confirma elemento, dano, autoria ou posição exata. Animações sobrepostas e movimento da câmera podem ocultar o sinal.
- Algumas mensagens em português e inglês acionam os avisos 2771 e 2772. A escolha para o Bestiário é aproximada. O som de pergaminho e o progresso real do personagem não foram confirmados pelo RTC.
- Entradas explícitas em áreas como cidade, caverna, pântano e porto podem tocar um efeito de ambiente. A trilha padrão segue uma lista embaralhada. A seleção de uma música específica por região exige uma regra ou um recorte local. O app não lê coordenadas.

As [definições públicas do Canary](https://github.com/opentibiabr/canary/blob/df64a0754031a5168a65642b7274151da09b59a2/src/creatures/creatures_definitions.hpp) serviram de referência para interpretar IDs. A disponibilidade dos arquivos depende do catálogo local. A correspondência com o RTC não é garantida.

## Áudio e memória

O app prepara primeiro uma opção por magia e alguns eventos frequentes, evitando arquivos duplicados. Depois carrega as demais variações e efeitos em segundo plano. Na instalação de teste, 53 arquivos cobriram a etapa inicial. O catálogo tinha 598 eventos, 831 arquivos de efeitos, 92 associações de ambiente e 26 músicas.

O orçamento é escolhido ao preparar a saída e permanece fixo nessa sessão de áudio. A primeira condição aplicável determina o limite.

| RAM disponível na preparação | Limite do cache em RAM |
| --- | --- |
| Pelo menos 3 GiB livres e 7,5 GiB de RAM física total | 768 MiB |
| Pelo menos 2 GiB livres | 384 MiB |
| Pelo menos 1 GiB livre | 192 MiB |
| Menos de 1 GiB livre | 96 MiB |

A carga integral nesta máquina ocupou cerca de 661 MiB em PCM estéreo de 16 bits a 48 kHz. O processo também usa memória para decodificadores, música, janelas, imagens e OCR. A tela mostra o tamanho das amostras em cache. Em máquinas com menos memória, o cache mantém os sons iniciais e pode descartar outros por ordem de uso.

### Primeira carga e reabertura

Cada tarefa de preparação reutiliza seu próprio `AudioGraph` do Windows. O app lê cada Ogg uma vez para calcular a chave e, quando necessário, decodificar o mesmo conteúdo. Usa `MediaSource` com um fluxo em memória e recria os nós de entrada e saída para cada efeito. Se o Windows não conseguir abrir a origem dessa forma, o app tenta a alternativa com `StorageFile`.

Sem uma saída física para dar o ritmo, o grafo pode avançar mais rápido do que o decodificador. A conversão cede tempo ao codec e procura blocos de 1 ms inteiramente zerados. Se encontrar algum, repete a leitura com mais folga e compara as posições. Aceita um resultado sem lacunas ou com a mesma sequência de blocos zerados em duas leituras seguidas, sem cortar o silêncio entre trechos. Após quatro resultados inconsistentes, descarta aquela tentativa. Essa verificação é uma heurística e só ocorre na preparação. O mixer não espera por ela.

Em um teste offline com saída silenciada, medimos a preparação desde a leitura do catálogo em dois processos separados no mesmo computador. A segunda abertura reutilizou os 831 efeitos e não gravou nenhum de novo.

| Etapa | Primeira abertura | Com cache local |
| --- | ---: | ---: |
| 53 efeitos prioritários prontos | 4,51 s | 1,32 s |
| 831 efeitos prontos, incluindo os prioritários | 98,37 s | 3,19 s |

O teste usou uma pasta temporária e não mediu a abertura da janela nem a latência durante o jogo. Os tempos variam conforme o computador, a carga do Windows, o codec e o catálogo. Em um teste separado, duas decodificações de cada um de 25 efeitos de tamanhos variados produziram amostras idênticas.

### Reprodução

O mixer soma as vozes em ponto flutuante, limita picos e reserva 24 vozes para combate, 8 para criaturas, 4 para ambiente e 4 para avisos. Ao esgotar um grupo, considera a prioridade antes de substituir uma voz. Em memória, pode pular até 100 ms de silêncio inicial abaixo de −80 dBFS, preservando 1 ms antes do ataque quando disponível. Os arquivos originais permanecem intactos.

Um efeito já carregado dispensa acesso ao arquivo e decodificação no momento do pedido. Se uma variante estiver pronta, ela pode tocar enquanto outra carrega. Há até quatro decodificadores de efeitos em paralelo. Um pedido sob demanda vence em um segundo. Sons longos fora do cache podem usar até quatro saídas auxiliares. As músicas são lidas em blocos de 64 KiB para fluxos em memória, com até duas faixas na transição de aproximadamente 1,2 s.

## Dados locais

O diretório do aplicativo é `%LOCALAPPDATA%\SpellAudio`. A pasta escolhida fica em `pasta.txt`. O processamento das capturas e do OCR é local e temporário. O aplicativo não grava imagens ou conversas, não consulta o servidor, não intercepta pacotes, não lê memória do RTC e não envia teclas ou cliques.

**Cache de efeitos.** A pasta `cache-v1` contém uma entrada `.sac` por conteúdo de origem. A chave é o SHA-256 do Ogg da instalação. A leitura confere a versão do formato, o tamanho, a posição de início do sinal, a chave e o SHA-256 do cabeçalho e do PCM. Essa conferência detecta corrupção acidental. Não é uma assinatura digital. O app exige o arquivo de origem a cada carga e ignora a entrada se o conteúdo mudar. As músicas ficam fora desse cache.

A gravação usa um arquivo temporário na mesma pasta e só publica a entrada ao concluir a escrita. O app pode reaproveitar efeitos salvos antes de uma interrupção. O limite é de 1 GiB para as entradas, preservando 512 MiB livres na unidade. Sem acesso de gravação ou sem espaço, a preparação continua na RAM. Versões antigas dos efeitos podem permanecer na pasta. Para recuperar o espaço, feche o app e exclua somente `cache-v1`. Os arquivos contêm áudio de terceiros e não devem ser enviados em issues ou incluídos em distribuições.

**Histórico opcional.** A caixa vem desmarcada a cada início. Quando ativada, um saque novo de uma espécie reconhecida pode gerar um aviso adicional. `historico-v1.dat` guarda até 4.096 identificadores de 16 bytes derivados de personagem e espécie, sem nomes em texto aberto. Esses identificadores são pseudônimos e podem ser correlacionados por quem já conhece os nomes. O histórico não comprova o primeiro abate nem sincroniza com a conta. Se a gravação falhar, o app avisa e mantém a informação em memória. Para zerar o histórico, feche o app e apague o arquivo.

## Regras locais

As regras são opcionais. Crie `%LOCALAPPDATA%\SpellAudio\eventos.txt` em UTF-8. O app lê o arquivo ao iniciar com OCR no modo automático ou com o log marcado no manual. Substitua os exemplos por frases que apareçam no seu cliente e IDs que existam na sua instalação.

```text
# Um efeito e uma música podem compartilhar a mesma frase
ambiente:11|Welcome to Thais
musica:8|Welcome to Thais
musica:0|You are leaving Thais
12|Your attack missed
arquivo:448|You have entered the cave
```

O número sem prefixo seleciona um evento e suas variações. `arquivo:` aponta para um efeito individual, `ambiente:` usa uma associação do catálogo e `musica:` seleciona uma faixa. `musica:0` volta ao modo aleatório. Os números das músicas são IDs do catálogo. Consulte os valores pelo comando `.\bin\Testes.exe catalogo`.

O log precisa exibir horário como `15:42:08` ou `15:42`. Omita o horário na regra. Os avisos centrais dispensam horário. A comparação ignora maiúsculas, espaços repetidos e pontos ou exclamações finais. O restante deve coincidir, inclusive números. Cada frase aceita um efeito e uma música. Linhas com `#` no início são comentários. O arquivo tem limite de 256 KiB e cada regra, de 240 caracteres. Não há execução de comandos, abertura de URLs ou seleção de arquivos por caminho.

### Referências visuais opcionais

Com o app parado, coloque em `%LOCALAPPDATA%\SpellAudio\referencias` até 24 recortes PNG opacos feitos por você. Use entre 16 e 96 pixels por dimensão, com ao menos cinco cores distinguíveis e tamanho máximo de 128 KiB por arquivo. O app não cria esses recortes.

- `arma-3.png` pode conter a parte estável do ícone de uma espada, sem números ou contadores. Os IDs aceitos são 1, de 3 a 9 e de 13 a 19, desde que existam no catálogo.
- `musica-8.png` pode conter um trecho distintivo do minimapa, sem o marcador do personagem. `musica-8-2.png` permite outra referência para a mesma faixa.

A comparação procura os mesmos pixels RGB em qualquer posição do painel, na mesma escala. Exige duas leituras seguidas e desconsidera referências conflitantes. Uma correspondência no minimapa tem prioridade sobre a última regra de música enquanto estiver presente. Alterar escala, zoom ou aparência pode invalidar um recorte. Não publique imagens do jogo com o projeto.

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

Com o jogo fechado, execute no PowerShell a partir da pasta do projeto. A primeira linha compila e roda a suíte básica com dados sintéticos e uma simulação de sessão. As demais são opcionais.

```powershell
.\Compilar.cmd testes
.\bin\Testes.exe ocr
.\bin\Testes.exe catalogo
.\bin\Testes.exe audio
.\bin\Testes.exe musica
.\bin\Testes.exe cache
.\bin\Testes.exe cachelocal
.\bin\Testes.exe telas "D:\Amostras"
.\bin\Testes.exe tempo "D:\Amostras"
```

Os testes de áudio usam saída silenciada. `cache` aguarda a preparação completa sem persistência. `cachelocal` usa uma pasta temporária para duas rodadas, verifica o reaproveitamento dos efeitos no mixer e remove a pasta no fim. Reserve cerca de 1,2 GiB livres para o teste completo. A suíte básica também cobre corrupção, atualização da origem, gravação interrompida, pasta indisponível e lacunas no áudio com dados sintéticos. `ocr` usa texto sintético e o OCR do Windows. `telas` e `tempo` percorrem a pasta local de PNGs indicada e suas subpastas. Use apenas imagens que você possa analisar. Para indicar uma instalação diferente, acrescente o caminho do Tibia ao fim dos comandos `catalogo`, `audio`, `musica`, `cache`, `cachelocal` ou `tempo`.

Em 311 imagens salvas de uma instalação, o detector localizou a área de jogo em 306, a lista de batalha em 292 e a aba ativa do Server Log em 42. Encontrou minimapa e equipamento em 306 e reconheceu ao menos um padrão rápido de magia em 67. Essas contagens medem detecções na amostra. Não há classificação manual de todos os eventos nem garantia de acerto em outras interfaces. Os testes sintéticos cobrem as barras entre 100% e 200%. Alguns rótulos laterais podem deixar de ser reconhecidos em escalas fracionárias.

O teste `tempo` mede 100 chegadas simuladas de recortes de até oito magias, do quadro já em memória até o primeiro bloco com sinal no mixer. Ficam fora da medição a renderização do jogo, a captura real, as barras, o OCR, o log e a saída física. A latência durante uma partida e a compatibilidade com o anticheat dependem de testes autorizados pela equipe do RubinOT.
