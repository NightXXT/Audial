---
titulo: "Política de privacidade"
descricao: "Como o Audial trata seus dados: o que acessa, onde guarda e com quem conversa."
atualizada: "Atualizada em 29 de novembro de 2026"
---

O Audial é um aplicativo gratuito para Windows que toca músicas do YouTube Music e arquivos de música do seu próprio PC. Ele não exige conta no Audial, não exibe anúncios e não usa ferramentas de rastreamento ou de análise. O Audial **não tem servidor próprio nem banco de dados**: o que o aplicativo guarda fica no seu computador, e o que ele envia vai direto para os serviços listados abaixo, só quando você usa o recurso. Esta página explica o que o aplicativo acessa, onde guarda e com quais serviços ele conversa.

## Login com Google

Se você escolher entrar com sua conta Google, o Audial pede somente a permissão **youtube.readonly**, que permite ler, sem alterar nada:

- suas playlists e os itens delas;
- seus vídeos e músicas curtidos;
- o identificador do seu canal, usado para achar a lista de curtidos;
- detalhes públicos dos vídeos, como título e duração.

Esses dados são usados apenas para mostrar sua biblioteca dentro do aplicativo. O Audial não cria, edita nem apaga nada na sua conta, não envia esses dados a terceiros e não os usa para publicidade.

Os tokens de acesso ficam **somente no seu computador**, na pasta `%LOCALAPPDATA%\YtMusicDesktop`, cifrados pelo próprio Windows (DPAPI), de modo que só a sua conta de usuário do Windows consegue lê-los.

Você pode sair a qualquer momento em Configurações. Ao apagar a sessão, o Audial revoga o acesso junto ao Google. Também é possível revogar em [myaccount.google.com/permissions](https://myaccount.google.com/permissions).

O uso de informações recebidas das APIs do Google segue a [Política de Dados do Usuário dos Serviços de API do Google](https://developers.google.com/terms/api-services-user-data-policy), incluindo os requisitos de Uso Limitado.

## Músicas do PC

Você pode escolher pastas do seu computador para o Audial tocar os arquivos de música que estão nelas (mp3, flac, m4a, ogg e wav). Os arquivos nunca saem do seu PC:

- o Audial só lê os arquivos, sem mudar nada neles, e toca direto do disco;
- o arquivo, a capa, o álbum e o caminho da pasta não são enviados a nenhum serviço. A busca, as capas e as recomendações dessas músicas acontecem no próprio PC;
- no Discord, no overlay para lives e na busca de letras, se forem usados, vão só o título e o artista da música (e, para a letra, a duração);
- essas músicas não são enviadas às salas do Ouvir junto, porque os outros computadores não têm o arquivo: enquanto uma delas toca, a sala avisa e espera a próxima.

O Audial guarda no seu computador a lista das pastas escolhidas, as informações lidas dos arquivos e as capas tiradas deles, para abrir a lista mais rápido. Tirar uma pasta em “Músicas do PC” apaga essa lista e essas capas, e os seus arquivos continuam onde estavam.

## Dados guardados no seu computador

- Preferências do aplicativo (volume, aparência, equalizador, integrações ligadas).
- Histórico recente do que você ouviu, usado na tela Início.
- As pastas escolhidas em “Músicas do PC”, as informações lidas dos arquivos e as capas tiradas deles.
- Os tokens de login, cifrados como descrito acima.
- O resultado do teste de audição, se você fizer: ele é feito e guardado só no PC.
- Se você testou o beta fechado: o código do convite antigo e a última licença, que não servem para mais nada.

Desinstalar o aplicativo e apagar a pasta `%LOCALAPPDATA%\YtMusicDesktop` remove tudo.

## Serviços com que o aplicativo conversa

- **YouTube e YouTube Music:** busca, recomendações, capas e o próprio áudio vêm direto deles para o seu PC, sujeitos à [política de privacidade do Google](https://policies.google.com/privacy).
- **Letras** (quando você abre a letra de uma música): o título, o artista e a duração da música são enviados ao [LRCLIB](https://lrclib.net), um acervo público de letras, para buscar a letra sincronizada.
- **Correção para o seu fone** (só quando você escolhe um modelo): o Audial baixa do GitHub a curva de correção daquele modelo, do projeto público AutoEq. O pedido mostra só o nome do modelo escolhido.
- **Discord** (opcional, desligável em Configurações): o aplicativo do Discord aberto no seu PC recebe a música, o artista e a capa que você está ouvindo (de uma música do seu PC, só o título e o artista), e o Discord mostra isso no seu perfil. Quando você cria uma sala do Ouvir junto, o status mostra também quantas pessoas estão nela e o botão “Juntar-se”, com o código da sala, para quem vê o seu perfil. Quem chega por ele pede para entrar e só entra se você aceitar.
- **Ouvir junto** (só quando você cria ou entra numa sala): o convite e o início da conexão passam pelo [ntfy.sh](https://ntfy.sh), criptografados. Servidores STUN da Cloudflare e do Google ajudam a descobrir o endereço para a conexão direta. Depois disso, os computadores conversam direto, criptografados, e trocam o nome que aparece na sala, a música e a posição. As músicas do seu PC não são enviadas à sala. As pessoas da sala podem ver o seu endereço IP.
- **Overlay para lives** (opcional, desligado por padrão): enquanto estiver ligado, a música atual (título, artista e capa; de uma música do seu PC, só o título e o artista) é publicada num canal aleatório do ntfy.sh, que qualquer pessoa com o link do overlay pode ver. Em Configurações, “Gerar novo link” troca o canal, e o link antigo para de funcionar.
- **Controle pelo celular** (só quando você vincula): usa o serviço de pareamento por código de TV do YouTube.
- **GitHub:** o aplicativo consulta a página de versões do projeto no GitHub para saber se há versão nova e baixa a atualização de lá. Ele só instala uma atualização com a assinatura digital do projeto.

Quem testou o beta fechado pode ter uma versão que ainda tenta conferir o convite antigo em `audial.com.br`. Esse endereço não tem mais servidor: o pedido não é respondido nem guardado pelo Audial, e o aplicativo continua funcionando normalmente.

## Este site

O site é estático e hospedado pelo GitHub Pages, que registra dados técnicos de acesso, como endereço IP e navegador, segundo a [política de privacidade do GitHub](https://docs.github.com/pt/site-policy/privacy-policies/github-general-privacy-statement). O botão de baixar leva ao instalador nas versões do projeto no GitHub. Para mostrar a versão, o tamanho e o código de verificação do instalador, a página inicial e a página de download consultam a API pública do GitHub, sem login e sem cookie. As fontes vêm do Google Fonts. A página de apoio mostra uma chave Pix e um link para o Ko-fi: o Pix acontece no app do seu banco e o café é pago no site do Ko-fi, sujeito à política dele; este site não recebe nem guarda dados de pagamento. A página `/juntar`, aberta pelo botão “Juntar-se” do Discord, lê o código da sala no próprio endereço e só o repassa ao Audial do seu PC. A página `/overlay` mostra a música que o seu Audial publica no ntfy.sh. O site guarda no seu navegador, só durante a visita, um aviso de que a tela de abertura já apareceu. O site não usa cookies, contadores de visita nem ferramentas de análise.

## Por que usamos cada dado

A Lei Geral de Proteção de Dados (LGPD) pede um motivo legal para cada uso. No Audial, tudo o que sai do seu PC acontece **com a sua escolha** (consentimento, art. 7º, I) ou para fazer o que você pediu (art. 7º, V): o login com Google, a busca de letras, a correção do fone, o status no Discord, o Ouvir junto, o overlay para lives e o controle pelo celular. Cada um só acontece quando você usa, e você pode desligar quando quiser, sem perder o resto do Audial.

## Por quanto tempo guardamos

O Audial não guarda dados seus fora do seu computador. No seu PC, tudo fica até você apagar (veja “Dados guardados no seu computador”). Os serviços de fora seguem os prazos deles: o ntfy.sh, por exemplo, guarda as mensagens do Ouvir junto e do overlay por até 12 horas.

## Dados fora do Brasil

Os serviços usados pelo Audial ficam, em boa parte, fora do Brasil, como nos Estados Unidos: o GitHub, que hospeda o site e as atualizações, o Google, o Discord, o ntfy.sh, a Cloudflare, o LRCLIB e o Ko-fi. Os dados só vão para esses serviços para fazer o que esta página descreve, porque você escolheu usar o recurso, e cada um segue a sua própria política de privacidade e segurança (art. 33 da LGPD).

## Segurança e incidentes

As conexões são criptografadas, o login fica cifrado no seu PC e o aplicativo só instala atualizações com a assinatura digital do projeto. Nenhum sistema é infalível: se acontecer um incidente de segurança que possa trazer risco a você, as pessoas afetadas e a Autoridade Nacional de Proteção de Dados (ANPD) serão avisadas, como pede a LGPD (art. 48).

## Idade mínima

O Audial é para quem tem **13 anos ou mais**, a mesma idade mínima do YouTube. Quem tem entre 13 e 17 anos precisa da autorização dos pais ou responsáveis para usar o Audial.

## Seus direitos

Pela LGPD (art. 18), você pode, a qualquer momento:

- confirmar se tratamos dados seus e pedir uma cópia deles;
- corrigir dados errados ou desatualizados;
- pedir que dados desnecessários sejam apagados, bloqueados ou anonimizados;
- levar seus dados para outro serviço (portabilidade);
- saber com quais serviços seus dados são compartilhados;
- retirar um consentimento e pedir que os dados ligados a ele sejam apagados;
- reclamar na [ANPD](https://www.gov.br/anpd).

Como o Audial não guarda nada seu num servidor, quase tudo você mesmo faz dentro do app: em Configurações dá para sair da conta Google, desligar o Discord e o overlay, trocar o link do overlay e tirar pastas das Músicas do PC. Para qualquer outra coisa, fale com o responsável pelo Audial pelo **canal de contato**: uma mensagem direta para o criador do Audial no [servidor do Discord](https://discord.gg/v6RtzaeP7). Não use uma issue do GitHub para pedidos sobre os seus dados, porque ela é pública. Os pedidos são respondidos em até 15 dias.

## Quem cuida dos seus dados

O responsável pelo tratamento dos dados (o controlador, na LGPD) é **NightX**, criador do Audial, pessoa física que desenvolve o projeto de forma independente, no Brasil. Ele também é quem atende os pedidos sobre dados, pelo canal de contato acima. Se uma autoridade precisar, a identificação completa do responsável é informada a ela.

## Mudanças

Se esta política mudar, a data no topo será atualizada e as mudanças ficam registradas no [repositório do projeto](https://github.com/NightXXT/Audial). Dúvidas gerais, que não envolvam seus dados, também podem ir por uma [issue no GitHub](https://github.com/NightXXT/Audial/issues).
