# Modelo de solicitação ao suporte do RubinOT

**Assunto sugerido — Avaliação do Spell Audio e proposta de integração de áudio no RTC**

Olá, equipe do RubinOT!

Desenvolvi o [Spell Audio](https://github.com/Kikoskia/Spell-Audio), um aplicativo gratuito e de código aberto para reproduzir músicas e efeitos durante o jogo. Gostaria de confirmar com vocês se posso usar e recomendar a versão [1.2.0](https://github.com/Kikoskia/Spell-Audio/releases/tag/v1.2.0) no RTC, quais limites devo respeitar e se há um ambiente autorizado para testes.

O aplicativo confere o título e o foco da janela e lê uma faixa de 48 pixels no topo para reconhecer as barras de vida e mana. O jogador pode marcar duas áreas opcionais para reconhecer palavras de magia e as últimas mensagens do Server Log. A leitura pode incluir magias de outros jogadores e transformar informações visíveis em sinais sonoros. A música é embaralhada e o app foi projetado para manter a tela de login em silêncio.

O processamento é local. O programa usa os áudios que o jogador já tem na própria instalação do Tibia. Não distribui esses arquivos, não salva capturas ou transcrições, não modifica o RTC, não acessa a memória do jogo, não intercepta tráfego e não envia comandos. Os testes até aqui foram feitos offline. O [guia técnico](https://github.com/Kikoskia/Spell-Audio/blob/v1.2.0/docs/REVISAO.md) detalha as áreas, frequências, limitações e testes.

**Vocês permitem esse tipo de leitura de tela e reprodução de áudio?** Se algum recurso for incompatível com as regras ou com o anticheat, poderiam indicar o que precisa ser removido ou ajustado antes de qualquer teste no servidor?

**O RTC já oferece uma forma oficial de receber eventos de áudio?** Se não houver, vocês considerariam disponibilizar uma interface local, opcional e somente de leitura? Bastaria o RTC indicar quando iniciar ou parar a reprodução, qual efeito tocar e quando trocar a música ou o ambiente. Isso ajudaria a sincronizar magias, ataques, acertos, erros e bloqueios sem depender do OCR. O próprio cliente escolheria quais eventos disponibilizar, sem expor nomes, conversas, posições, dados de conta ou informações ocultas do jogo.

Se preferirem implementar o recurso diretamente no RTC, fiquem à vontade para aproveitar e adaptar o código, inclusive em uma versão fechada do cliente. A [licença 0BSD](https://github.com/Kikoskia/Spell-Audio/blob/v1.2.0/LICENSE) permite esse uso. A licença cobre o código do projeto e não concede direitos sobre os áudios de terceiros.

Obrigado pela atenção!
