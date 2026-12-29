# Spell Audio

Música e efeitos sonoros para quem joga no Windows. O Spell Audio usa os áudios que você já tem na instalação do Tibia. Ele reconhece palavras de magia e mudanças visíveis na interface do RubinOT. Também pode ler as últimas linhas do **Server Log**.

**[Baixar para Windows x64](https://github.com/Kikoskia/Spell-Audio/releases/latest)** · [Revisão técnica](docs/REVISAO.md) · [Magias mapeadas](src/magias.txt) · [Código-fonte](src)

> [!IMPORTANT]
> O projeto é independente e ainda não recebeu autorização da equipe do RubinOT. Aguarde a avaliação antes de abrir o app junto com o cliente. Os testes foram feitos offline.

![Spell Audio com uma pasta de exemplo e a contagem do catálogo local](docs/interface.png)

## Como baixar

Em [Releases](https://github.com/Kikoskia/Spell-Audio/releases), abra a versão mais recente e baixe **SpellAudio.exe** na seção **Assets**. É um arquivo portátil. Os dois pacotes *Source code* são para quem quer revisar ou compilar o projeto.

Você precisa do Windows 10 ou 11 de 64 bits, .NET Framework 4.8, suporte a Ogg Vorbis e uma instalação local do Tibia com os sons. Para ler o Server Log e ampliar o reconhecimento de magias, o app usa o OCR do Windows. Ele tenta primeiro o inglês dos EUA e depois os idiomas do perfil.

O executável não tem assinatura digital. Confira o SHA-256 publicado na página da versão antes de abrir o arquivo.

## Como usar depois da autorização

1. **Escolher pasta** — o Spell Audio procura o Tibia em `%LOCALAPPDATA%\Tibia`. Se necessário, escolha a pasta da instalação ou uma das subpastas `packages`, `packages\Tibia` ou `sounds`. Aguarde o carregamento inicial.
2. Entre com o personagem no RTC e deixe as **barras horizontais de vida e mana no topo**. Se quiser efeitos do registro de combate, abra a aba **Server Log** com o horário das mensagens visível.
3. Clique em **Iniciar** e confirme a autorização. Você tem três segundos para trazer o jogo para a frente.
4. Arraste o mouse em volta das palavras amarelas das magias. Uma área de 400 × 150 pixels é um bom ponto de partida. Na segunda etapa, marque as últimas duas ou três linhas do Server Log, incluindo o horário. Pressione **Enter** para pular essa etapa ou **Esc** para cancelar tudo.
5. Para encerrar, volte ao Spell Audio na barra de tarefas e clique em **Parar**. Use o mixer do Windows para ajustar o volume.

### Quando o som fica desligado

O app só libera o áudio depois de conferir o título da janela com o personagem e reconhecer as duas barras no topo. Na tela de login, deixa a música por conta do RubinOT. Se a janela perder o foco ou as barras sumirem, o áudio entra em pausa. Mudanças no título, no tamanho ou na posição da janela encerram a sessão.

Se o app ficar em pausa dentro do jogo, confira o layout das barras, o foco e a visibilidade das áreas marcadas. Barras vazias, outra escala de interface ou uma captura bloqueada podem impedir o reconhecimento. O app não tenta contornar bloqueios de captura.

## O que dá para ouvir

| Fonte | Comportamento |
| --- | --- |
| Música | Toca as faixas locais em ordem aleatória, sem repetir até terminar a lista. A seleção independe da cidade ou região. |
| Palavras das magias | São 107 frases mapeadas, oito delas com reconhecimento rápido por forma. O OCR complementa a leitura. |
| Barra de vida | Uma queda visível pode acionar um impacto genérico. A barra sozinha não identifica o atacante ou a arma. |
| Server Log opcional | Mensagens em inglês com horário podem indicar dano, falha de ataque, bloqueio, uso de poções e runas, saque ou avanço de nível. O nome no saque ajuda a estimar a família da criatura. |
| Regras locais opcionais | Você pode associar uma mensagem exata do Server Log a outro efeito ou arquivo do catálogo. Consulte o [formato das regras](docs/REVISAO.md#regras-locais). |

**O total do catálogo não é o total de eventos detectados.** Na instalação usada nos testes, o app encontrou 831 arquivos de efeitos e 26 músicas. O catálogo descrevia 598 eventos sonoros, vários com mais de uma variação. Todos os arquivos podem ser referenciados localmente. Os efeitos automáticos dependem de uma pista visível.

Uma animação sem texto pode passar despercebida. Se o RTC não exibir uma mensagem de erro ou bloqueio, o app não tem como distinguir esses resultados com segurança. Também pode reconhecer magias de outros jogadores, perder mensagens sobrepostas ou tocar um som atrasado. O app não recebe eventos internos do servidor.

## Privacidade

O app lê o título da janela, uma faixa de 48 pixels no topo e as áreas marcadas. Evite incluir chats, notificações ou dados pessoais. O processamento é local, sem gravar capturas, transcrições ou histórico em disco. O único dado salvo automaticamente após uma escolha manual é o caminho da pasta, em `%LOCALAPPDATA%\SpellAudio\pasta.txt`.

O Spell Audio não modifica o jogo, não acessa a memória do cliente, não intercepta pacotes e não envia comandos. Não é necessário indicar a pasta do RubinOT. Nenhum áudio da CipSoft acompanha o executável ou o código-fonte.

## Como compilar

Baixe o código-fonte, extraia o pacote e abra **Compilar.cmd**. O script usa o compilador C# do próprio Windows e gera `bin\SpellAudio.exe`. Não exige o Visual Studio nem privilégios de administrador.

Para rodar os testes básicos, execute `.\Compilar.cmd testes` no terminal. O [guia de revisão](docs/REVISAO.md) explica os testes opcionais com áudio silenciado.

Projeto sem vínculo com a CipSoft ou com a equipe do RubinOT. As marcas e os arquivos do jogo pertencem aos respectivos titulares.
