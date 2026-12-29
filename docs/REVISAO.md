# Revisão técnica do Spell Audio

O objetivo desta revisão é saber se a equipe do RubinOT permite que um aplicativo externo leia continuamente uma pequena área visível da janela do jogo e use as palavras das magias para acionar efeitos sonoros locais. A avaliação precisa considerar que um som pode chamar atenção para uma magia de outro jogador que esteja na mesma área.

**O projeto ainda não recebeu autorização.** O aviso exibido antes de iniciar pede a confirmação do usuário. O aplicativo não consulta uma lista de permissões nem verifica a autorização junto ao servidor.

## O que acontece ao clicar em Iniciar

1. O usuário confirma a leitura e traz o jogo para a frente. Após três segundos, o app identifica a janela em primeiro plano. Uma janela translúcida temporária permite marcar o retângulo. Ela é fechada antes da primeira captura. O app não verifica se o executável selecionado é o RubinOT.
2. O app guarda o identificador da janela, o ID do processo que a criou e os limites originais. A área aceita tem de 85 a 800 pixels de largura e de 30 a 400 pixels de altura, dentro de um único monitor.
3. Antes e depois de cada cópia, o app confere a janela, o foco, a posição e nove pontos da área. Se perder o foco ou detectar outra janela por cima, descarta os buffers de captura e pausa a leitura. Uma sobreposição pequena pode passar entre os pontos. Evite notificações e informações sensíveis na área.
4. O app usa `Graphics.CopyFromScreen` para ler somente o retângulo marcado. Ele separa os pixels amarelos, compara a máscara com a anterior e procura padrões de letras. Se não encontrar uma frase mapeada pelo método rápido, tenta o OCR local do Windows. Uma leitura antiga perde a validade quando a máscara muda, a janela perde o foco ou a sessão termina.
5. Uma frase reconhecida é associada a um ID do catálogo local. O mixer reproduz uma das variações carregadas na memória. Um filtro de repetição evita tocar o mesmo som a cada quadro.
6. **Parar** encerra o temporizador de leitura, descarta a área, invalida o OCR pendente e para a saída de áudio. Os efeitos decodificados ficam na memória para um novo início. Ao trocar de instalação ou fechar o app, o cache é liberado.

## Onde conferir no código

| Arquivo | Responsabilidade |
| --- | --- |
| [App.cs](../src/App.cs) e [Layout.cs](../src/Layout.cs) | Janela, confirmação, seleção da pasta, preferências e ciclo da sessão |
| [Area.cs](../src/Area.cs) | Seleção do retângulo, chamadas à API de janelas do Windows e única chamada a `CopyFromScreen` |
| [Monitor.cs](../src/Monitor.cs) e [Pulse.cs](../src/Pulse.cs) | Pausa por perda de foco, descarte de resultados antigos, repetição e frequência da leitura |
| [Sight.cs](../src/Sight.cs) | Filtro de cor, contagem de pixels por coluna e `Windows.Media.Ocr` |
| [Catalog.cs](../src/Catalog.cs) e [magias.txt](../src/magias.txt) | Leitura do índice de sons e tabela no formato `id do efeito\|palavras\|intervalo de referência em segundos` |
| [Audio.cs](../src/Audio.cs) | Decodificação local, cache de PCM e mixagem de até seis efeitos simultâneos |
| [Compilar.cmd](../Compilar.cmd) e [app.manifest](../src/app.manifest) | Compilação, recursos incorporados e execução com as permissões do usuário |

## Acessos e limites

- **Arquivos** — o app lê `catalog-sound.json`, o índice `sounds-….dat` e os `sound-….ogg` correspondentes na instalação local do Tibia. A pasta do RubinOT não é necessária. A preferência de pasta fica em `%LOCALAPPDATA%\SpellAudio\pasta.txt`. O app não grava imagens, transcrições, histórico de magias ou arquivos de áudio.
- **Cliente** — o app não abre o processo do jogo, não lê ou altera sua memória, não injeta DLLs, não instala drivers ou hooks e não envia teclas ou cliques. A seleção usa apenas eventos de mouse e teclado da própria janela do Spell Audio.
- **Rede** — não há captura de pacotes, conexão ao servidor, telemetria ou atualização automática. As referências a metadados do Windows usadas pelo compilador não iniciam conexões.
- **Proteção de tela** — o app usa a imagem visível que o Windows disponibiliza. Se a captura for bloqueada, não há método alternativo para obter a imagem. Isso não garante que o anticheat aceite o programa.
- **Precisão** — o app não recebe eventos do servidor. A contagem de frases mapeadas indica cobertura do catálogo. A leitura depende da cor, fonte, escala e visibilidade do texto. Um acerto pelo método rápido pode impedir a leitura de outra frase simultânea pelo OCR.

## Como testar com o cliente fechado

No terminal, na raiz do repositório, execute os comandos abaixo. Os testes de áudio usam uma saída silenciada. Nenhum dos testes inicia a captura da tela.

```powershell
.\Compilar.cmd testes
.\bin\Testes.exe audio "D:\Jogos\Tibia"
.\bin\Testes.exe tempo "D:\Testes\Imagens" "D:\Jogos\Tibia"
```

- **Testes básicos** — o primeiro comando compila o app e os testes. Usa dados sintéticos para verificar o catálogo, arquivos inválidos, o filtro de cor, as escalas 1× e 2×, a rejeição de prefixos, os limites da área e a supressão de repetições. Dispensa o Tibia.
- **Áudio** — o segundo comando requer uma instalação do Tibia, um dispositivo de saída e suporte a Ogg Vorbis. Testa as variações encontradas, a sobreposição de efeitos, a parada, o reinício e o encerramento durante a preparação.
- **Tempo de resposta** — o terceiro comando é opcional. Aponte para uma pasta local com PNGs próprios de teste. Só esse utilitário percorre as subpastas e lê imagens salvas. Ele procura até oito frases distintas em recortes de 440 × 155 pixels próximos ao centro, com a mesma geometria da medição original. Se nenhuma servir, a medição é interrompida. Os caminhos são exemplos. O último argumento pode ser omitido quando o Tibia está na pasta padrão.

## Como interpretar os tempos

O temporizador solicita uma leitura a cada 4 ms em áreas de até 90 mil pixels e a cada 8 ms em áreas maiores. Esses intervalos variam conforme o Windows e a carga da máquina. O pré-carregamento evita abrir arquivos a cada magia. O mixer solicita o menor bloco disponível no dispositivo e usa PCM estéreo de 48 kHz. Em memória, ele pode pular até 100 ms iniciais abaixo de −80 dBFS, preservando 1 ms antes do ataque quando disponível.

Em duas execuções na mesma máquina, cada uma com oito frases e 100 chegadas simuladas, o tempo variou conforme a espera pelo temporizador.

| Medição local | Mediana | Percentil 95 |
| --- | ---: | ---: |
| Primeira execução | 8,03 ms | 13,13 ms |
| Nova compilação em pasta limpa | 9,10 ms | 16,71 ms |

A contagem começa quando o recorte já está na memória e termina ao processar o primeiro bloco que contém sinal. Inclui a espera pelo temporizador, o filtro de cor, o reconhecimento rápido e a espera pelo mixer. Ficam de fora a renderização do jogo, a cópia da tela, o OCR e o atraso dos fones ou alto-falantes. A medição não prevê o atraso total durante uma partida.

## Perguntas para a equipe do RubinOT

1. Esse uso de leitura contínua da tela, inclusive com OCR e sons acionados por frases de outros jogadores, é permitido no RTC?
2. Há alguma restrição quanto à área selecionada, à frequência de leitura ou às magias que podem acionar sons?
3. É necessário validar uma compilação específica ou testar em um ambiente indicado pela equipe antes de usar o aplicativo em um servidor público?
