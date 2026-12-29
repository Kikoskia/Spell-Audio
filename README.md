# Spell Audio

> **O código é livre. Pode usar, copiar, modificar, melhorar, distribuir e até vender, sem precisar pedir permissão, dar crédito ou publicar suas alterações.** A equipe do RubinOT também está convidada a aproveitar qualquer parte do código diretamente no RTC, inclusive em versões de código fechado. A [licença 0BSD](LICENSE) vale para o código do Spell Audio. Os áudios, as marcas e outros recursos de terceiros continuam sob os direitos dos respectivos titulares.

O Spell Audio é um aplicativo para Windows que toca músicas e efeitos da sua instalação do Tibia conforme o que aparece na janela do RubinOT. A versão **2.0.1** reaproveita os efeitos já preparados no seu computador. O app localiza as áreas de leitura automaticamente e permite que magias, impactos, criaturas e avisos soem ao mesmo tempo.

**[Baixar SpellAudio.exe para Windows x64](https://github.com/Kikoskia/Spell-Audio/releases/latest/download/SpellAudio.exe)** · [Versões e código-fonte](https://github.com/Kikoskia/Spell-Audio/releases) · [Revisão técnica](docs/REVISAO.md) · [Modelo de pedido ao suporte](docs/SUPORTE.md)

> [!IMPORTANT]
> A autorização para usar o aplicativo no RTC depende da equipe do RubinOT. Os testes foram feitos offline. Aguarde a autorização antes de abrir o programa junto com o jogo. A permissão do servidor e os direitos sobre os áudios são questões separadas.

![Janela do Spell Audio 2.0 com uma pasta de exemplo, contagem do catálogo e progresso do carregamento](docs/interface.png)

## Como usar depois da autorização

1. Baixe **SpellAudio.exe** em *Releases → Assets*. O executável é portátil e não tem assinatura digital. Confira o SHA-256 na página da versão.
2. Abra o app. Ele procura o Tibia em `%LOCALAPPDATA%\Tibia`. Se precisar, clique em **Escolher pasta** e indique a instalação do Tibia ou a subpasta `sounds`. Não é preciso apontar a pasta do RubinOT.
3. Entre com o personagem e mantenha as barras horizontais de vida e mana no topo. Para o registro de combate, deixe a aba **Server Log** aberta e o horário das mensagens visível, de preferência com os segundos.
4. Clique em **Iniciar**. Depois da confirmação, você tem três segundos para voltar à janela do jogo. No modo automático, o app encontra as áreas sozinho e refaz a leitura se a janela mudar de tamanho ou posição.
5. Para encerrar a sessão, volte ao app pela barra de tarefas e clique em **Parar**. O volume pode ser ajustado pelo mixer do Windows.

O botão **Iniciar** fica disponível assim que os sons prioritários estão na memória. O restante carrega em segundo plano. Para reduzir a espera pelo primeiro uso de efeitos raros, aguarde o fim da carga indicada na janela.

### Primeira abertura e cache local

Na primeira vez, o Windows decodifica os efeitos direto da memória. O app reutiliza a estrutura de áudio entre arquivos e salva cada efeito pronto em `%LOCALAPPDATA%\SpellAudio\cache-v1`. Se fechar antes de terminar, na próxima abertura ele aproveita o que já foi salvo. A tela mostra quantos sons estão na RAM e quantos foram salvos ou reutilizados.

A cada abertura, o app confere os arquivos originais do Tibia. Se um efeito mudar ou a cópia local estiver danificada, ele prepara aquele efeito de novo. As músicas continuam sendo lidas da instalação do jogo e ficam fora do cache de efeitos.

- **Espaço em disco.** Os 831 efeitos da instalação de teste ocuparam cerca de 661 MiB no disco, além da RAM usada na reprodução. O limite de gravação é de 1 GiB, com reserva de 512 MiB livres. Se não puder gravar, o app continua funcionando em memória.
- **Como limpar.** Feche o app e apague apenas a pasta `cache-v1`. Na próxima abertura, o app prepara os efeitos de novo.
- **Direitos sobre os áudios.** Use apenas arquivos para os quais você tenha autorização. Não publique nem compartilhe o cache, nem mesmo em partes. A [política da CipSoft para vídeos e capturas de tela](https://www.cipsoft.com/en/video-policy) não autoriza distribuir os recursos do jogo separadamente.

### Se alguma área não for reconhecida

Mantenha o jogo visível em um único monitor. Confira as barras superiores, a aba ativa e a escala da interface. Alguns painéis podem passar despercebidos em escalas fracionárias. Se precisar, clique em **Parar → Iniciar** e marque a opção de seleção manual. Arraste sobre as palavras amarelas das magias e depois sobre as últimas linhas do Server Log. **Enter** pula uma área e **Esc** cancela. Nesse modo, os demais painéis ficam fora da leitura e mover a janela encerra a sessão.

O app aguarda a janela do personagem e as barras de vida e mana antes de liberar o áudio. A tela de login fica por conta do RubinOT. Perder o foco, minimizar o jogo ou deixar de exibir as barras pausa a reprodução. Trocar de personagem exige iniciar outra sessão.

## Recursos da versão 2.0.1

| Recurso | Como funciona |
| --- | --- |
| Efeitos em memória | A carga se ajusta à RAM disponível. Nesta instalação, os 831 arquivos de efeitos ocuparam cerca de 661 MiB em PCM estéreo. A memória total do processo é maior. |
| Sons simultâneos | O mixer reserva até 24 vozes para combate, 8 para criaturas, 4 para ambiente e 4 para avisos. Há controle de prioridade, balanço estéreo e limitação de picos. |
| Magias e combate | [107 frases](src/magias.txt), oito padrões rápidos e OCR complementar. A barra de vida e o Server Log ajudam a reconhecer dano, ataques, erros, bloqueios, runas, poções e saque. |
| Animações e criaturas | Mudanças locais de cor sugerem fogo, energia ou gelo, com posição estéreo aproximada. O saque e uma espécie isolada na lista de batalha ajudam a estimar sons de criaturas. |
| Bestiário e conquistas | Mensagens visíveis de progresso, tarefas, missões e conquistas podem disparar avisos. Com o histórico opcional, o app também sinaliza o primeiro saque reconhecido de cada espécie por personagem. |
| Música e ambiente | As faixas locais tocam em ordem embaralhada, com transições suaves. Mensagens de entrada podem indicar ambientes. O minimapa pode sugerir litoral. [Regras e recortes locais](docs/REVISAO.md#regras-locais) permitem associar uma música à região e um som à arma visível. |

**O que os números significam.** Na instalação usada nos testes, o catálogo tinha 598 eventos, 831 arquivos de efeitos e 26 músicas. Alguns eventos têm várias gravações. Ter todos os arquivos em memória elimina a leitura e a decodificação no primeiro uso de um efeito já carregado. A captura, o reconhecimento e a saída de áudio continuam levando tempo.

**O que ainda depende do RTC.** A leitura visual pode confundir ações de outros jogadores, deixar passar eventos sobrepostos e interpretar uma animação de forma incorreta. Um saque novo para o app pode ser de uma criatura que o personagem já derrotou antes. Os alertas são aproximações, inclusive o som de atualização do Bestiário. A identificação exata de cada ataque, região e progresso dependeria de uma [interface oficial de eventos](docs/SUPORTE.md).

## Privacidade

O modo automático faz capturas periódicas da área interna da janela do jogo para localizar os painéis. Entre essas capturas, analisa recortes menores. Chats, nomes e outras janelas sobrepostas podem aparecer nas imagens. Todo o processamento ocorre no computador. O programa não grava capturas nem transcrições, não modifica o RTC, não acessa a memória do jogo, não intercepta pacotes e não envia comandos.

O caminho escolhido fica em `%LOCALAPPDATA%\SpellAudio\pasta.txt`. O histórico por personagem vem **desativado**. Se você optar por usá-lo, o app salva identificadores derivados do personagem e da espécie em `historico-v1.dat` na mesma pasta. Para apagar o histórico, feche o app e exclua esse arquivo. A [revisão técnica](docs/REVISAO.md) detalha os limites e os arquivos opcionais.

## Requisitos e compilação

Use Windows 10 ou 11 de 64 bits, .NET Framework 4.8, suporte a Ogg Vorbis e uma instalação local do Tibia com os sons. O OCR do Windows amplia o reconhecimento de magias e permite ler avisos, lista de batalha e Server Log. O app tenta o inglês dos EUA e depois os idiomas do perfil. Sem OCR, continuam disponíveis os padrões rápidos de magia, as barras, a música e a análise visual.

Para compilar, baixe o *Source code (zip)* da versão, extraia o conteúdo e execute `Compilar.cmd`. O script usa o compilador C# do Windows e gera `bin\SpellAudio.exe`. Não exige Visual Studio nem privilégios de administrador. Para rodar a suíte básica no PowerShell, use `.\Compilar.cmd testes`. Veja os [testes adicionais](docs/REVISAO.md#testes-offline) para validar o áudio, o OCR e o cache.

## Quer contribuir?

Abra uma [issue](https://github.com/Kikoskia/Spell-Audio/issues) com a versão do app, a escala da interface, o que aconteceu e o que você esperava. Também pode fazer um fork, rodar os testes e enviar um pull request. Use exemplos fictícios e deixe de fora áudios do jogo, capturas de conversas, nomes de personagens e dados de conta.

Projeto independente, sem vínculo com a CipSoft ou com a equipe do RubinOT. Nenhum áudio do jogo acompanha o código ou o executável. O código é fornecido sem garantia, conforme a [licença 0BSD](LICENSE).
