# Orbe

**Tempo e finanças em sintonia.** Agenda e calendário financeiro em C#/.NET MAUI para Windows/Android, com site e API ASP.NET Core/PostgreSQL na nuvem.

<p align="center"><img src="assets/orbe-icon.png" width="128" alt="Ícone Orbe" /></p>

## Ajuste 2.1.1.1202

O administrador tem acesso direto à lista Clientes da empresa na tela Conta. A lista permite criar, abrir, editar e arquivar fichas. Os profissionais consultam a lista da empresa e gerenciam as fichas da própria agenda. O espaço individual oferece somente a lista profissional.

[Instalador Windows e APK Android](https://github.com/WillianBN-Dis/Orbe/releases/tag/v2.1.1.1202) · [Validação do ajuste](docs/VALIDACAO-2.1.1.1202.md)

## Ajuste 2.1.1.1201

Na tela Clientes, o botão Buscar fica ao lado do campo de pesquisa. O filtro de fichas arquivadas atualiza os resultados ao ser acionado, as ações ficam lado a lado e as fichas ocupam menos espaço. A seleção de fichas nos agendamentos também usa a busca compacta.

[Instalador Windows e APK Android](https://github.com/WillianBN-Dis/Orbe/releases/tag/v2.1.1.1201) · [Validação do ajuste](docs/VALIDACAO-2.1.1.1201.md)

## Versão 2.1.1

A ficha da cliente tem um campo Observações. Ao selecionar a ficha em um novo agendamento manual ou fixo no aplicativo, o Orbe preenche as observações do atendimento e permite editar a cópia. O site também preenche o campo no agendamento manual.

[Instalador Windows e APK Android](https://github.com/WillianBN-Dis/Orbe/releases/tag/v2.1.1) · [Validação da versão](docs/VALIDACAO-2.1.1.md)


## Versão 2.1.0

O Orbe reúne agenda profissional individual, equipe e financeiro. O site mostra os planos Cliente, Orbe Profissional e Orbe Empresas e permite iniciar uma assinatura ou vincular uma compra feita na Kiwify.

Os aplicativos Windows e Android incluem a nova tela Conta, fichas de clientes, agendamentos manuais e em série com serviço do catálogo ou avulso e indicadores do calendário por dia, mês e ano. Cada profissional pode definir a pausa entre atendimentos e os prazos para cancelar ou remarcar.

[Instalador Windows e APK Android](https://github.com/WillianBN-Dis/Orbe/releases/tag/v2.1.0) · [Validação da versão](docs/VALIDACAO-2.1.0.md)

## Versão 2.0.13

O aplicativo Android oficial passa a incluir notificações via Firebase Cloud Messaging para contas profissionais e administrativas. Permita as notificações ao entrar no app. O APK preserva a assinatura da 2.0.12 e tem código Android 20029. O Orbe Teste continua como um aplicativo separado para validar mudanças de ícone e texto antes de lançá-las. [Validação e hashes](docs/VALIDACAO-2.0.13.md).

## Versão 2.0.12

Confirmações de serviços A partir de para a cliente incluem aviso sobre o valor final e contato do profissional no WhatsApp. O aviso de informar o valor recebido para o profissional permanece.

Durações de serviços em horas e minutos no app e no site, com seletores separados para criar/editar sem conversão manual.

A grade diária mantém a rolagem dentro dos horários, inclusive nas extremidades; a página rola quando o gesto começa fora da grade.

Agende diretamente na visualização Dia pelo botão fixo do bloco ou tocando em um horário livre. Data, horário e profissional são preenchidos a partir da agenda. Formulários de disponibilidade, folgas e compromissos com ações fixas, resumo e campos alinhados; navegação sem animação e feedback imediato. O site usa etapas de reserva com resumo editável e calendário/horários distribuídos conforme a largura da tela.

Visualização diária com grade de horários e eventos proporcionais à duração, incluindo colunas para sobreposições. Seleção múltipla de datas especiais com células quadradas e realce visível em PC e celular.

Recebimento único por atendimento, com edição do lançamento registrado. Valores fixos são lançados automaticamente após o término para atendimentos encerrados a partir da ativação desta versão; valores A partir de geram um aviso para informar o valor recebido. A rotina funciona no servidor e identifica a origem automática. Aniversários usam o nascimento já cadastrado na conta, com vínculo persistente à empresa e ao profissional, sem ocupar horários ou gerar valores.

Notificações individuais para cada profissional, inclusive administradores. Datas especiais, folgas e compromissos podem ser aplicados a dias separados ou a um intervalo com filtro de dias da semana, com conferência antes de salvar. Datas especiais passam a aceitar ampliações mesmo quando existem atendimentos manuais fora da jornada.

Calendários de domingo a sábado, com Dia/Mês/Ano no app e Mês/Ano no site. O ingresso de profissionais por convite depende da aprovação do administrador da empresa. Somente a administração global do Orbe troca o código de convite. Cada profissional gerencia suas categorias e serviços. Ocorrências fixas usam intervalos configuráveis em dias e podem ficar pendentes de remarcação em todos os tipos de evento.

A versão 2 centraliza contas, agenda e financeiro na Discloud e funciona com o computador principal desligado. O aplicativo usa login; a demonstração foi removida. O Nexus permanece independente e o histórico antigo é importado uma única vez, com backup e conferência.

**E-mail ativado em 08/11/2026:** clientes confirmam o cadastro pelo link enviado por e-mail. A recuperação de senha e o reenvio da confirmação estão disponíveis no site. Cadastros anteriores ainda não confirmados precisam solicitar a confirmação no login. As reservas continuam sujeitas às jornadas e regras configuradas pela administração.

- [Site do Orbe](https://agendaorbe.com.br) · [Administração](https://agendaorbe.com.br/equipe)
- [Versões e downloads](https://github.com/WillianBN-Dis/Orbe/releases)
- Ajuste 2.1.1.1202 · [Windows](https://github.com/WillianBN-Dis/Orbe/releases/download/v2.1.1.1202/Orbe-Setup-2.1.1.1202.exe) · [Android](https://github.com/WillianBN-Dis/Orbe/releases/download/v2.1.1.1202/Orbe-2.1.1.1202.apk). Código interno Android 20110. A administração global configura o endereço compartilhado do servidor em Conta.
- [Primeiros passos](docs/PRIMEIROS-PASSOS.md) · [Operação e backups](deploy/discloud/README.md)
- A opção **Atualizar aplicativo** aponta para o canal oficial. [Como atualizar e publicar ajustes](docs/ATUALIZACOES-ANDROID.md).

## Agenda, equipe e financeiro

WillianBN cria/desativa funcionários e gerencia todos os serviços. Cada profissional cria, edita e exclui os próprios serviços; o proprietário também pode preparar o catálogo de profissionais desativados, sem torná-los disponíveis publicamente. Cada profissional configura a própria jornada, com períodos separados por dia, exceções, folgas e compromissos parciais ou integrais. O proprietário consulta todos, inclusive o histórico dos profissionais desativados. A autorização é verificada no servidor.

Desktop usa a área disponível ao lado da navegação, com login em duas colunas; no celular o site usa menu recolhível. Agenda e financeiro atualizam a cada 15 segundos enquanto a tela está ativa, sem interromper formulários.

No aplicativo: calendário mensal e agenda do dia, criar/editar/excluir eventos, cancelar atendimentos, conta pessoal e gráficos financeiros animados por dia/mês/ano. Funcionários veem apenas a própria agenda e financeiro; o proprietário tem visão geral.

**Agendar não gera receita imediatamente.** Ao terminar, atendimentos de preço fixo passam a ser considerados recebidos automaticamente, salvo quando já existe um recebimento ou ele foi excluído. Valores flexíveis exigem confirmação. O histórico encerrado antes da ativação é preservado. Lucro é receita menos despesa registrada. Cancelar libera o horário e mantém histórico/financeiro. Excluir o evento também exclui seus lançamentos vinculados em uma transação; avulsos são mantidos. Confirmações repetidas usam IDs estáveis para evitar duplicar lançamentos.

O fluxo público preparado é profissional → serviço → dia → horário → confirmação automática. A duração inteira precisa caber no intervalo livre. O servidor impede reservas sobrepostas/duplicadas, oculta detalhes de bloqueios privados e valida o prazo de cancelamento/remarcação, por padrão 24 horas. Preço/duração ficam congelados na reserva. Defaults: intervalos de 15 min, antecedência de 2 h, horizonte de 60 dias, fuso America/Sao_Paulo.

## Importação e primeiro acesso

A ferramenta de migração aceita somente o banco dedicado do Orbe, cria snapshot SQLite consistente incluindo WAL e preserva IDs, datas, centavos e vínculos. Não importa credenciais nem cria contas a partir de nomes antigos. WillianBN atribui os registros aos profissionais antes de abrir reservas. Nenhum banco pessoal é importado automaticamente; registros sem atribuição ficam privados ao proprietário.

O usuário inicial é WillianBN. A senha aleatória está protegida no PC de configuração e pode ser consultada pelo assistente local `deploy/discloud/Show-OwnerAccess.ps1`. Não há senha padrão no código. Troque-a após entrar. O botão Entrar como cliente abre o site.

## Infraestrutura e proteção dos dados

Discloud: site ASP.NET Core 512 MB, PostgreSQL 17 gerenciado 512 MB separado. Um launcher Node sem dependências inicia o servidor self-contained e os backups. HTTPS, senhas ASP.NET Identity, sessão opaca revogável, cookies HttpOnly/CSRF, tokens no SecureStorage e limites de requisições. Segredos ficam fora do Git e de wwwroot.

Backups diários cifrados no servidor, retenção de 7 dias e restauração comprovada em banco isolado; uma cópia privada também foi guardada no PC. Consulte o manual operacional para preservar o certificado, obter cópias externas e restaurar com segurança. A conta Discloud e o certificado de recuperação não devem ser tratados como substitutos dessas cópias.

## Compilar e verificar

Requer .NET 10, workload MAUI e os SDKs da plataforma. O projeto fixa MAUI 10.0.110, incluindo a correção do Voltar no Android 16. No Windows, `./release.ps1` gera instalador autocontido; `./release-android.ps1` gera APK assinado com assemblies embutidos. Chaves de assinatura ficam no perfil privado do desenvolvedor, fora do repositório. O instalador Windows não possui assinatura Authenticode.

As suítes e os testes de instalação estão em [tests/README.md](tests/README.md). O PostgreSQL de testes usa endereço/nome exclusivos e os dados são sintéticos. A implantação e as dependências nativas verificadas por SHA-256 estão documentadas em [deploy/discloud](deploy/discloud/README.md).

Decisões e checkpoints: [docs/PLANO-NUVEM.md](docs/PLANO-NUVEM.md), com cópia organizada no Obsidian do proprietário. As instruções de conexão direta ao Nexus pertencem à linha 1.x e podem ser consultadas no [histórico 1.0.2](https://github.com/WillianBN-Dis/Orbe/tree/v1.0.2).

## Ajustes 2.0.1

Jornadas com seletores de dia e hora, manhã/tarde e desativação por período; folgas e compromissos com atalhos. Aba Notificações preparada no aplicativo e site, ainda sem envio. [Validação e hashes](docs/VALIDACAO-2.0.1.md).

## Ajustes 2.0.2

A caixa de notificações reúne novas reservas e lembretes de 24 horas e 1 hora, com contador de não lidas e ações de leitura e exclusão por conta. O calendário do app mostra uma bolinha por tipo de evento presente no dia. Serviços podem ter preço fixo ou valor inicial **A partir de**.

A publicação segue a [numeração das releases](docs/ATUALIZACOES-ANDROID.md#numeração-das-releases).
