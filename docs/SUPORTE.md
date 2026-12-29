# Pedido de avaliação à equipe do RubinOT

[Central de tickets do RubinOT](https://rubinot.com.br/tickets)

**Assunto sugerido — Uso do Spell Audio 2.0.2 no RTC**

Olá, equipe do RubinOT!

Desenvolvi o [Spell Audio](https://github.com/Kikoskia/Spell-Audio), um aplicativo gratuito e de código aberto para Windows que toca músicas e efeitos sonoros durante o jogo. Até agora, fiz os testes offline. Antes de usar o app no servidor ou divulgá-lo à comunidade, gostaria de confirmar com vocês se **o uso da [versão 2.0.2](https://github.com/Kikoskia/Spell-Audio/releases/tag/v2.0.2) é permitido no RTC durante o jogo, inclusive em PvP**.

O app confere o título e o foco da janela, o ID do processo e as barras de vida e mana. Ele fica em silêncio no login e pausa quando o jogo perde o foco.

No modo automático, o app captura a área interna da janela, em geral a cada quatro segundos, para localizar os painéis. Entre essas capturas, analisa recortes menores com processamento de imagem e OCR do Windows. A busca por palavras de magia ocorre em intervalos programados de 4 a 8 ms. No modo manual, o app lê apenas a faixa superior e as áreas marcadas pelo jogador.

O app pode reconhecer magias de outros jogadores, mensagens do Server Log e avisos na tela. Também analisa animações, a lista de batalha e o minimapa. O jogador pode associar sons a mensagens específicas. Se ativar o histórico local por personagem, o app pode emitir um alerta quando uma espécie aparece pela primeira vez nas mensagens de saque.

Os sons vêm da instalação do Tibia do jogador. O app mantém um cache local dos efeitos. Não salva capturas ou transcrições, não envia dados, não abre o processo do RTC, não lê sua memória, não intercepta tráfego nem automatiza ações.

Deixei o [código da versão](https://github.com/Kikoskia/Spell-Audio/tree/v2.0.2) e a [revisão técnica](https://github.com/Kikoskia/Spell-Audio/blob/v2.0.2/docs/REVISAO.md) disponíveis para análise. Algum recurso precisa de ajustes por causa das regras ou do anticheat? Há algum procedimento de teste que vocês recomendam?

**O RTC já oferece ou poderia oferecer uma interface local de eventos de áudio, somente para leitura?** O cliente poderia informar os IDs dos efeitos, quando tocá-los, quais devem soar juntos e quando mudar a música ou o ambiente. Isso permitiria sincronizar o áudio sem depender da interpretação das imagens.

Se preferirem integrar o áudio diretamente ao RTC, fiquem à vontade para usar e adaptar o código, inclusive em uma versão fechada, conforme a [licença 0BSD](https://github.com/Kikoskia/Spell-Audio/blob/v2.0.2/LICENSE).

Obrigado pela atenção!
