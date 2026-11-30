# Orbe Teste 2.1.0 — prévia local

APK Android 2.1.0, build 20101, pacote br.com.agendafinanceira.app.teste. Mantém a assinatura do Orbe Teste. O servidor de prévia usa somente loopback e banco PostgreSQL sintético. No telefone, o APK precisa de USB/ADB com redirecionamento da porta 5188; no emulador de QA o redirecionamento foi configurado. O app oficial e os canais de distribuição permaneceram em 2.0.13.

## Implementado na prévia

- Comparação dos três planos e início do teste gratuito de 30 dias. Sem checkout, webhook ou cobrança. O servidor controla vencimento e limite de agendas das empresas de teste.
- Disponibilidade individual para novas reservas, sem fechar a agenda existente. Visibilidade separada da empresa na busca, com link direto preservado.
- Lista global de empresas, atualização da visibilidade e edição de nome/endereço no site. O aplicativo permite listar e alterar visibilidade.
- Fichas com contato, local de trabalho, observações, histórico e arquivamento. Criação no atendimento online e seleção em novo agendamento manual no app/site.
- Ícone de notificação empacotado no Android.

## Validado

- 113 verificações HTTP/PostgreSQL, incluindo isolamento, ficha e agenda, disponibilidade pública, fim de teste e limites iniciais. Dados exclusivamente sintéticos.
- Android: assinatura igual à do APK Orbe Teste anterior, instalação, abertura no emulador e presença dos recursos do Firebase e do ícone verificadas.
- Windows x64: instalador Orbe-Teste-Setup-2.1.0.exe gerado. Instalação temporária separada, abertura da janela na versão 2.1.0.20101 e desinstalação verificadas. Conecta à API local de teste neste PC.
- Site de teste: rotas da página de planos e do cadastro responderam HTTP 200. O navegador integrado não concluiu a abertura da aba; a inspeção visual completa permanece pendente.

## Pendente

- Completar concessões profissionais gratuitas globais, administração visual de registros, ações de saída e transferência de atendimentos, verificação para vincular fichas manuais a contas e revisão visual de Windows/Android/site.
- Validar todos os cenários de expiração, disponibilidade e limite de equipe em cada interface; conferir notificações no celular.
- Kiwify, webhooks, recuperação de compras e publicação da versão oficial serão etapas separadas.

SHA-256 do APK: 6e109723c28d1390a4786a11ce9e517c0bfdd33bd72a0e2cca6bc829a3c28600

SHA-256 do instalador Windows: 00b8358e9f343f7f5ca3231605a58e014648a6990e43deb021f30f82d10d4821

## Continuidade no código oficial em 25/11/2026

O código compartilhado entre o Orbe oficial e o Orbe Teste agora inclui concessões profissionais sem prazo, convites de ativação, revogação, reativação e vínculo de fichas por confirmação da cliente. A agenda também permite remover o vínculo com a empresa, transferir e remarcar atendimentos, e registrar avisos às clientes quando aplicável.

O painel global lista empresas e permite consultar contas, profissionais, serviços, fichas, agendamentos e o histórico das operações auditadas, com busca e paginação. O painel edita nome e estado da conta. Abre o espaço da empresa para as demais operações. O histórico central cobre empresas, contas, concessões, alterações manuais de fichas, saída de integrantes, transferências e remarcações.

128 verificações HTTP/PostgreSQL passaram com dados sintéticos. Elas incluem migrações, limite de cinco agendas, reaproveitamento de vaga, acesso administrativo sem agenda ativa e isolamento do painel global. Compilação da versão de trabalho 2.1.0/20102 confirmada no Windows e no Android ARM64. O Android emitiu avisos do SDK Firebase. No navegador headless, a página de planos e a tela de ativação abriram na prévia local.

Os instaladores Orbe Teste identificados acima correspondem ao checkpoint anterior. Faltam a revisão visual completa, a conferência dos avisos no dispositivo físico e a conclusão dos formulários e da auditoria do painel global. A configuração da Kiwify e a publicação seguem pendentes.

## Revisão local em 29/11/2026

- O vencimento mantém a remarcação administrativa, o cancelamento e o recebimento de atendimentos existentes. Novas reservas, novos agendamentos manuais e lançamentos avulsos continuam bloqueados quando o acesso vence.
- O Orbe Empresas pode ser vinculado a uma empresa já administrada pela conta, após a confirmação do pagamento. A equipe e os dados do espaço são preservados. O site apresenta o download na confirmação e informa ao titular o prazo de tolerância quando uma renovação fica em atraso.
- A busca interna de clientes mostra nome e final do telefone. O contato vindo da conta pode preencher a ficha por ação explícita, sujeita a salvar. Os agendamentos manuais permitem escolher um serviço e manter suas observações separadas das da ficha.
- O painel web ganhou consulta paginada de registros e edição de contas. Site e aplicativo mostram o impacto antes da exclusão de agendamentos e pedem nova confirmação se um vínculo mudar. A auditoria inclui operações de agenda, catálogo, equipe e convites.
- A versão em trabalho usa o título enviado pelo servidor nas notificações recebidas com o Android em primeiro plano. A confirmação em um aparelho físico continua pendente.
- Validação local desta revisão: 167 verificações HTTP/PostgreSQL com dados sintéticos. O Chrome confirmou as telas atualizadas e acessos de administrador e profissional com a API e um banco isolados. A compilação Windows da candidata passou e a abertura ainda está pendente. A cópia Windows já instalada abriu na compilação anterior 20101.
- APK local do Orbe Teste 2.1.0/20103 gerado com ABIs ARM64 e x86_64. Pacote e assinatura verificados. SHA-256 `c5e7e10fbc3be07ff1dc62bd54f40ffa467f99de68beb12958d68fd64b29e039`. O APK depende do ambiente de QA. A instalação e as notificações da candidata em aparelho físico continuam por conferir.

## Agendamento manual em 30/11/2026

- O Orbe Teste e a prévia web permitem selecionar um serviço ativo do catálogo do profissional ou digitar um serviço avulso. O catálogo preenche título, duração e preço, com opção de alterar o preenchimento. O app preserva o horário escolhido na grade e sugere um horário livre quando o início ainda está em aberto.
- Uma ficha selecionada mantém o vínculo com o atendimento. No modo avulso, nome e telefone opcional ficam no próprio agendamento, inclusive quando já existe uma ficha com o mesmo nome. O servidor preserva o telefone nas edições feitas por versões antigas.
- Um agendamento confirmado ocupa todo o intervalo na agenda do profissional. A reserva online rejeita qualquer sobreposição. O cancelamento disponibiliza novamente o intervalo.
- Passaram 174 verificações HTTP/PostgreSQL com dados sintéticos. O Edge conferiu o formulário em 390 e 1440 px contra a API local. O teste passou por seleção de ficha, retorno ao modo avulso, sugestão de horário, preenchimento do catálogo e salvamento.
- A instalação em diretório isolado e a abertura da compilação 2.1.0.20104 no Windows passaram. O APK Android 2.1.0/20104 inclui ARM64 e x86_64 e mantém a assinatura do Orbe Teste. A instalação e a entrega de notificações no aparelho físico continuam pendentes. A distribuição oficial permanece em 2.0.13.

Instaladores locais em `artifacts/qa/resume-tools`: `Orbe-Teste-Setup-2.1.0-20104-QA.exe` e `android-20104/br.com.agendafinanceira.app.teste-Signed.apk`.

SHA-256 do APK 20104: `9226bd4bd8180f9173976b353cab954e1f98937abf9a79fd0015452bcf561fb1`

SHA-256 do instalador Windows 20104: `100c47537b67644cae605e6ecada71a201d9663128f6d56b988e0caccd39c589`

## Pacotes de teste 20106 — 30/11/2026

Esta compilação reúne o resumo da agenda por dia, mês e ano, o recebimento informado após agendamentos manuais, a escolha de serviços e fichas em séries e a nova tela Conta. Em Reservas online, cada profissional pode configurar a pausa entre atendimentos e os prazos de cancelamento e remarcação.

Os dois arquivos verificados estão na pasta Downloads do PC de testes. A compilação Windows 2.1.0.20106 abriu a tela de login. O instalador usa o mesmo identificador da instalação anterior do Orbe Teste. O APK 2.1.0/20106 inclui ARM64 e x86_64 e mantém a assinatura do Orbe Teste 20104. O Android usa a API local do PC mediante redirecionamento USB/ADB. A execução no aparelho físico segue pendente.

A API local foi atualizada para a revisão `orbe-teste-20106`. Ela conserva o banco sintético de QA e foi conferida em loopback com o login de teste e a consulta das regras de agenda do profissional.

- `Orbe-Teste-Instalador-Windows-2.1.0-20106.exe` · SHA-256 `ecdef9ab7b5694f95924632a170ce84a284b679a95c8a2ab33a78f18c9b1e0a6`
- `Orbe-Teste-Android-2.1.0-20106.apk` · SHA-256 `6b8cb99e2c1b0f8458657edf2d0ca395d4186a3a9838934fae9f516676c33cdb`
