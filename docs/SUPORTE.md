# Modelo de solicitação ao suporte do RubinOT

**Assunto sugerido — Avaliação do Spell Audio 2.0.1 e proposta de integração de áudio no RTC**

Olá, equipe do RubinOT!

Desenvolvi o [Spell Audio](https://github.com/Kikoskia/Spell-Audio), um aplicativo gratuito e de código aberto para reproduzir músicas e efeitos durante o jogo. Antes de usá-lo no RTC ou recomendar o uso a outros jogadores, gostaria de pedir a avaliação de vocês sobre a [versão 2.0.1 para Windows](https://github.com/Kikoskia/Spell-Audio/releases/tag/v2.0.1).

**Vocês permitem o uso dessa versão no servidor?** O programa pode chamar atenção para informações que já aparecem na tela, inclusive ações de outros jogadores. Gostaria de confirmar quais recursos são permitidos pelas regras do RubinOT e se há restrições relacionadas ao anticheat.

- O app verifica o título e o foco da janela e procura as barras de vida e mana no topo. Foi projetado para ficar em silêncio no login e pausar quando o jogo perde o foco.
- No modo automático, captura a área interna da janela para localizar os painéis, normalmente a cada quatro segundos. Entre essas capturas lê regiões menores, com frequências diferentes. A leitura mais rápida procura palavras de magia em intervalos solicitados de 4 a 8 ms. O modo manual restringe a captura à faixa superior e às áreas de magia e registro escolhidas pelo usuário.
- Usa processamento de imagem e OCR local do Windows. Pode reconhecer palavras de magia, mudanças na vida, mensagens do Server Log, avisos de conquistas e atualizações do Bestiário. Estima efeitos a partir de animações, da lista de batalha e do minimapa. O jogador também pode fornecer recortes locais de equipamentos e do mapa para associar sons e músicas.
- O histórico opcional, desligado por padrão, sinaliza o primeiro saque observado de uma espécie por personagem. Salva apenas identificadores derivados localmente. As capturas podem incluir conversas e nomes. O programa não grava imagens ou transcrições e não envia dados.
- Os áudios vêm da instalação do Tibia do próprio jogador. Desde a versão 2.0.1, o app mantém um cache dos efeitos decodificados em `%LOCALAPPDATA%\SpellAudio\cache-v1`, inclusive depois de fechar. Confere o conteúdo de cada arquivo de origem antes de reutilizar o efeito. As músicas ficam fora desse cache e nenhum áudio acompanha o projeto.
- O Spell Audio não modifica o RTC, não abre o processo do jogo, não lê sua memória, não intercepta tráfego, não automatiza ações e não envia comandos.

Os testes foram feitos offline. O [guia técnico](https://github.com/Kikoskia/Spell-Audio/blob/v2.0.1/docs/REVISAO.md) detalha as áreas lidas, os intervalos, os dados locais e os testes. O [código da versão](https://github.com/Kikoskia/Spell-Audio/tree/v2.0.1) está disponível para revisão.

Há alguma restrição do RubinOT à leitura visual ou ao uso desse cache local? Entendo que a autorização de vocês para uso no servidor não substitui eventuais permissões dos titulares dos áudios.

Se algum recurso for incompatível com as regras, poderiam indicar o que precisa ser removido ou ajustado? Há um ambiente de teste autorizado ou um procedimento específico para validar a versão antes de qualquer uso em servidor público?

**O RTC já oferece uma interface oficial de eventos de áudio?** Caso ainda não exista, vocês considerariam oferecer um canal local, opcional e somente de leitura? O próprio cliente poderia decidir quais sons expor e informar quando iniciar ou parar a reprodução, quais IDs de efeito tocar juntos e quando mudar a música ou o ambiente. Isso permitiria sincronizar ataques, acertos, erros, bloqueios, criaturas e avisos do Bestiário sem depender de interpretação visual. Não seria necessário expor nomes, conversas, dados de conta, coordenadas ou informações ocultas.

Se preferirem implementar o recurso diretamente no RTC, fiquem à vontade para usar, adaptar e distribuir o código, inclusive em uma versão fechada. A [licença 0BSD](https://github.com/Kikoskia/Spell-Audio/blob/v2.0.1/LICENSE) cobre o código do Spell Audio. Os direitos sobre os áudios de terceiros continuam com os respectivos titulares.

Obrigado pela atenção!
