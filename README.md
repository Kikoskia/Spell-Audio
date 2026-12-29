# Spell Audio

> **O código é livre.** A [licença 0BSD](LICENSE) permite que qualquer pessoa use, modifique e distribua o Spell Audio, inclusive em projetos comerciais ou de código fechado. A equipe do RubinOT está convidada a aproveitar o código diretamente no RTC. Os áudios do Tibia não fazem parte da distribuição.

O Spell Audio é um aplicativo para Windows que toca músicas e efeitos sonoros enquanto você joga no RubinOT. Ele identifica ações pelo que aparece na janela do cliente (RTC) e usa os sons da sua instalação do Tibia.

Quando o app reconhece `exori gran` em amarelo, por exemplo, ele toca o som da magia. Se você sofrer dano no mesmo instante, pode ouvir o impacto junto com a magia.

> [!IMPORTANT]
> A autorização para usar o aplicativo no RTC depende da equipe do RubinOT. Os testes foram feitos offline.

**[Baixar SpellAudio.exe para Windows x64](https://github.com/Kikoskia/Spell-Audio/releases/latest/download/SpellAudio.exe)** · [Como instalar](#como-instalar) · [Como usar](#como-usar) · [Revisão técnica](docs/REVISAO.md) · [Versões e código-fonte](https://github.com/Kikoskia/Spell-Audio/releases)

## Como funciona

No modo automático, o app captura a área interna da janela do RTC para localizar os painéis. Ele repete essa busca a cada quatro segundos em condições normais e refaz a leitura quando você move ou redimensiona a janela. Entre as buscas, analisa recortes menores e combina padrões visuais com o reconhecimento de texto (OCR) do Windows.

| O que o app observa | O que você pode ouvir |
| --- | --- |
| Palavras em amarelo | Efeitos das [107 magias cadastradas](src/magias.txt). |
| Barra de vida e mensagens do **Server Log** | Sons de ataques, impactos, golpes que erram o alvo, bloqueios e uso de runas e poções. |
| Cores e posição das animações | Efeitos de fogo, gelo e energia, com o som mais à esquerda ou à direita conforme a posição na tela. |
| Lista de batalha e mensagens de saque | Sons de ataque ou de morte associados à criatura identificada. |
| Avisos na tela | Alertas de conquistas, missões e atualizações do Bestiário. |
| Mensagens de entrada em áreas e minimapa | Sons de ambiente. As músicas tocam em ordem aleatória, com transições suaves. Você pode [associar faixas a regiões](docs/REVISAO.md#regras-locais). |

Como o app não recebe os eventos diretamente do RTC, ele só reconhece ações que deixam pistas visíveis na tela. Em uma luta com vários jogadores, pode captar a magia de outra pessoa ou perder uma animação que ficou encoberta.

**O processamento é local.** O app não altera o RTC, não lê a memória do jogo, não intercepta pacotes nem envia comandos. Nomes e conversas podem aparecer nas capturas. O app não salva nem transmite as capturas ou as transcrições. Veja os [intervalos de leitura](docs/REVISAO.md#áreas-e-intervalos-de-leitura) e os [dados salvos no computador](docs/REVISAO.md#dados-locais).

## Como instalar

**Requisitos** — Windows 10 ou 11 de 64 bits, .NET Framework 4.8, suporte a Ogg Vorbis e uma instalação do Tibia com os arquivos de áudio.

1. Baixe o **SpellAudio.exe** pelo link acima ou em *Assets* na [página da versão](https://github.com/Kikoskia/Spell-Audio/releases/latest). Salve o arquivo na pasta que preferir e abra-o. O executável é portátil e não tem assinatura digital.
2. Na primeira abertura, o app procura o Tibia em `%LOCALAPPDATA%\Tibia`. Se os sons não forem encontrados, clique em **Escolher pasta** e selecione a pasta da instalação ou a subpasta `sounds`. Não é preciso indicar a pasta do RubinOT.
3. Aguarde até o botão **Iniciar** ficar disponível. Isso acontece assim que os sons prioritários estão prontos. Os demais carregam em segundo plano.

![Spell Audio 2.0.2 com a pasta do Tibia selecionada e os efeitos carregados](docs/interface.png)

Na imagem, o catálogo do Tibia tem **598 efeitos**. Cada efeito pode ter várias gravações. O indicador **831/831 sons** mostra que o app carregou todos os arquivos de efeitos dessa instalação. Esses números variam conforme a versão do Tibia.

## Como usar

1. Entre no jogo com o seu personagem. Deixe a janela do RTC inteira em um único monitor e mantenha as barras horizontais de vida e mana visíveis no topo.
2. Para que o app reconheça ataques, bloqueios e saques pelo texto, deixe a aba **Server Log** aberta e mostre os horários das mensagens, de preferência com os segundos. A maioria das regras de combate usa mensagens em inglês.
3. No Spell Audio, clique em **Iniciar**. Para usar o modo automático com as configurações padrão, deixe as duas opções desmarcadas.
4. Clique em **Tenho autorização e quero iniciar** e volte à janela do RTC em até **3 segundos**. O Spell Audio se minimiza e libera o áudio quando reconhece as barras. O áudio da tela de login fica por conta do RubinOT.
5. Ajuste o volume pelo mixer do Windows. Para encerrar, abra o Spell Audio pela barra de tarefas e clique em **Parar**.

O app pausa o áudio quando o jogo perde o foco e retoma a reprodução assim que você volta ao RTC com as barras visíveis. Se trocar de personagem, inicie uma nova sessão.

## Dúvidas frequentes

<details>
<summary>O app fica em “Aguardando” ou “Pausado”. O que conferir?</summary>

Deixe o jogo em primeiro plano e as duas barras visíveis. Confira se outro programa está cobrindo a janela do RTC. Uma barra totalmente vazia também pode impedir o reconhecimento.

</details>

<details>
<summary>Como marcar as áreas de magia e do Server Log manualmente?</summary>

Se já iniciou uma sessão, clique em **Parar**. Clique em **Iniciar**, marque a opção de seleção manual, confirme e volte ao jogo em até três segundos. Arraste o mouse sobre as palavras amarelas da magia e depois sobre as últimas linhas do **Server Log**, incluindo o horário. **Enter** pula uma área e **Esc** cancela.

Nesse modo, o app lê apenas a faixa superior e as áreas marcadas. Se mover ou redimensionar a janela, refaça a seleção. Sem OCR, só é possível marcar a área de magia.

</details>

<details>
<summary>O que significa “Reconhecimento limitado”?</summary>

O OCR do Windows está indisponível. O app ainda toca música, acompanha as barras e reconhece oito padrões de magia. No modo automático, também analisa as animações. A leitura do log, dos avisos e da lista de batalha depende do OCR.

</details>

<details>
<summary>Por que a primeira abertura demora mais? Como limpar o cache?</summary>

O app prepara os efeitos a partir dos arquivos originais e os salva em `%LOCALAPPDATA%\SpellAudio\cache-v1`. Nas próximas aberturas, confere os originais e reutiliza os efeitos já preparados. Você pode fechar o app antes de terminar sem perder os efeitos salvos. As músicas ficam fora do cache.

Na instalação de teste, os 831 arquivos de efeitos ocuparam cerca de 661 MiB em disco. O uso de memória se ajusta à RAM disponível. Para liberar espaço, feche o app e apague apenas a pasta `cache-v1`. O app recria o cache na próxima abertura.

</details>

<details>
<summary>Para que serve a opção “Lembrar espécies por personagem neste computador”?</summary>

Com essa opção ativada, o app pode emitir um alerta quando uma espécie aparece pela primeira vez nas mensagens de saque do **Server Log**. Ele mantém um histórico local por personagem, independente do Bestiário do jogo. Para apagá-lo, feche o app e exclua `%LOCALAPPDATA%\SpellAudio\historico-v1.dat`.

</details>

## Como compilar e contribuir

Baixe o arquivo *Source code (zip)* da [versão desejada](https://github.com/Kikoskia/Spell-Audio/releases), extraia os arquivos e execute `Compilar.cmd`. O script gera `bin\SpellAudio.exe` sem exigir o Visual Studio. Para compilar e rodar os [testes](docs/REVISAO.md#testes-offline), abra o PowerShell na pasta do projeto e execute `.\Compilar.cmd testes`.

Para relatar um problema, [abra uma issue](https://github.com/Kikoskia/Spell-Audio/issues) com a versão do app, a escala da interface e os passos para reproduzir o erro. Pull requests são bem-vindos. Evite anexar arquivos de áudio, dados de conta ou o cache local.
