# Spell Audio

O Spell Audio toca o som de uma magia quando as palavras dela aparecem na tela. Se você usar `exori gran`, por exemplo, o app reconhece a frase em amarelo e toca o efeito que já está na sua instalação do Tibia.

**[Guia para a equipe do RubinOT](docs/REVISAO.md)** · [Magias mapeadas](src/magias.txt) · [Código-fonte](src) · [Testes](tests)

> [!IMPORTANT]
> Este projeto é independente e ainda não tem autorização da equipe do RubinOT. Aguarde a avaliação antes de abrir o app junto com o cliente. É possível compilar e testar com o jogo fechado.

![Janela do Spell Audio pronta para iniciar, com um caminho de exemplo para a instalação do Tibia](docs/interface.png)

## Como compilar

Você precisa do Windows 10 ou 11 de 64 bits com o .NET Framework 4.8 e os componentes de mídia do Windows. A reprodução usa o decodificador de Ogg Vorbis do sistema. Para reconhecer frases por OCR, o app tenta usar o inglês dos EUA e depois os idiomas do perfil do Windows.

1. Clique em **Code → Download ZIP** e extraia o conteúdo em uma pasta onde você possa gravar arquivos.
2. Abra **Compilar.cmd**. Ele usa o compilador C# do Windows, sem baixar pacotes. Se preferir acompanhar a saída, execute `.\Compilar.cmd` no terminal.
3. Abra **bin\SpellAudio.exe**. O app começa com a leitura da tela desligada.

Não precisa instalar o Visual Studio, executar como administrador nem colocar arquivos na pasta do RubinOT.

## Como usar após a autorização

1. **Escolher pasta** — o app procura o Tibia em `%LOCALAPPDATA%\Tibia`. Se você instalou em outro lugar, escolha a pasta do Tibia. Também dá para selecionar `packages`, `packages\Tibia` ou `sounds` diretamente. A pasta precisa estar em uma unidade local.
2. **Iniciar** — aguarde o carregamento dos sons e confirme que tem autorização. Você tem três segundos para deixar o jogo em primeiro plano. Arraste o mouse ao redor das palavras amarelas acima do personagem, com uma folga dos dois lados. Pressione **Esc** para cancelar.
3. **Parar** — volte ao Spell Audio pela barra de tarefas e clique em **Parar** para encerrar a leitura e o áudio. Se você só alternar de janela, a leitura entra em pausa e volta quando o jogo estiver em primeiro plano.

Uma área pequena, de cerca de 400 × 150 pixels, costuma ser um bom ponto de partida. Evite incluir o chat ou notificações. Se mudar o tamanho ou a posição da janela, inicie de novo e marque a área. Para ajustar o volume, use o mixer do Windows.

## O que dá para ouvir

Há **107 frases mapeadas**. O total disponível depende dos arquivos encontrados no seu computador. O reconhecimento rápido cobre oito frases frequentes. Para as demais, o app usa o OCR do Windows quando disponível.

O app lê as palavras que aparecem na área marcada. Ele pode tocar a magia de outro jogador, perder uma frase encoberta ou confundir textos sobrepostos. O som também pode tocar mesmo que o servidor não tenha confirmado a ação. Música, sons do ambiente, ataques de criaturas e efeitos sem texto ficam fora desta versão.

## Privacidade e arquivos

O processamento é local. O Spell Audio não envia dados, não inspeciona pacotes de rede, não acessa a memória do cliente e não simula comandos. O único dado que o app salva é a pasta escolhida, em `%LOCALAPPDATA%\SpellAudio\pasta.txt`. Para esquecer a preferência, feche o app e apague esse arquivo.

Os sons continuam na instalação original do Tibia. O repositório não inclui áudios, catálogos do jogo, capturas de partidas nem executáveis compilados. Tibia e RubinOT são marcas de seus respectivos titulares. O projeto não tem vínculo com a CipSoft nem com a equipe do RubinOT.

## Para quem vai revisar ou contribuir

Rode `.\Compilar.cmd testes` com o jogo fechado. O [guia de revisão](docs/REVISAO.md) mostra onde ocorre a captura, quais dados ficam na memória e como medir o tempo de resposta com a saída de áudio silenciada.

Se encontrar um problema, informe a versão do Windows, a escala da tela e a frase que tentou reconhecer. Evite anexar dados da conta, arquivos do jogo ou capturas com informações pessoais.
