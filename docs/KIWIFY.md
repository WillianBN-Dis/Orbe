# Integração Kiwify

Em 29/11/2026, a integração foi ativada no site oficial na revisão `d308bcc-kiwify`. Os dois tokens foram aceitos em sondas HTTPS separadas, sem cobrança, e requisições sem assinatura receberam HTTP 401. Os dois botões de contratação e o fluxo Já paguei estão disponíveis no site. A compra real Profissional foi validada anteriormente na instância de teste. O primeiro pagamento real vinculado em produção ainda não foi observado.

Os produtos informados pelo proprietário são **Orbe Profissional** (`543b0650-e78f-11f1-91ec-f1d79f89e4a7`) e **Orbe Empresas** (`798aded0-ebb8-11f1-adcf-23a632811098`). O Orbe usa `Product.product_id` da aprovação para distinguir os produtos.

Os checkouts confirmados são `https://pay.kiwify.com.br/pqk6uUu` para **Orbe Profissional** e `https://pay.kiwify.com.br/XD21yJg` para **Orbe Empresas**. Os IDs e links estão em `src/Orbe.Server/appsettings.json`, com a integração desativada por padrão no repositório e habilitada pela configuração privada de produção.

O Orbe tem um receptor desativado por padrão em `POST /api/v1/webhooks/kiwify`. O receptor valida a assinatura da Kiwify sobre os bytes originais, limita o tamanho do corpo e grava os eventos de assinatura normalizados. Reenvios do mesmo pedido e tipo de evento são aceitos sem duplicar o registro. O corpo integral e os dados do comprador ficam fora da tabela.

Em produção, configure um webhook da Kiwify por produto, ambos com a URL `https://agendaorbe.com.br/api/v1/webhooks/kiwify`. Use `Kiwify__Plans__professional__WebhookToken` e `Kiwify__Plans__business__WebhookToken` para os tokens diferentes. A assinatura da requisição identifica o produto do webhook e o receptor confere o produto informado no corpo. O ambiente de validação também aceita uma chave compartilhada em `Kiwify__WebhookToken`. Mantenha os tokens no gerenciador de segredos. A integração é ativada por `Kiwify__Enabled`.

Na validação com o painel, conferir os dois produtos e o retorno de uma referência opaca em `TrackingParameters.s1`. A Kiwify documenta o parâmetro no checkout, enquanto o teste do painel usa pedidos fictícios. A validação com o painel depende de um ambiente HTTPS isolado autorizado.

O site cria um checkout para o titular do espaço de avaliação. A referência é aleatória, expira em sete dias e é vinculada a uma assinatura após uma aprovação com o mesmo produto e e-mail confirmado. O servidor calcula o acesso a partir dos períodos pagos e invalida apenas os pedidos reembolsados ou com chargeback. Cancelamento preserva o período já pago. Atraso identificado estende esse período em até cinco dias, sujeito ao cancelamento. O mesmo acesso é consultado pelo site e pelas operações da agenda dos aplicativos.

A página de planos também oferece contratação direta para contas confirmadas. O checkout gera uma referência própria antes de criar o espaço. Após a aprovação, o Profissional recebe uma agenda pessoal ou conserva o espaço Profissional que já criou. O Empresas usa o espaço Empresas que o titular já criou ou solicita o nome da empresa depois da aprovação. Acompanhe o pagamento voltando ao botão Assinar do mesmo plano.

Para substituir os produtos ou checkouts no ambiente de validação, use `Kiwify__Plans__professional__ProductId`, `Kiwify__Plans__professional__Checkout`, `Kiwify__Plans__business__ProductId` e `Kiwify__Plans__business__Checkout`. O checkout iniciado pelo site usa o espaço de avaliação já criado.

Em Minha conta → Já paguei, a pessoa informa o plano e o e-mail do pagamento. Uma compra vigente e ainda sem vínculo pode ser confirmada por um link de 30 minutos enviado para esse e-mail. O link só funciona na conta do Orbe que solicitou o vínculo. A confirmação reutiliza o espaço daquele plano ou cria um novo após verificar a compra. Um vínculo já concluído permanece protegido. Endereços de pagamento incorretos ou inacessíveis precisam de atendimento pela Kiwify, e vínculos já concluídos precisam de verificação de suporte.

Configure `Kiwify__RecoveryKey` com um segredo aleatório estável de pelo menos 32 caracteres e SMTP funcional para liberar esse fluxo. O banco armazena apenas uma chave de busca derivada do e-mail usado no checkout. Eventos anteriores à configuração da chave ficam fora dessa busca. A recuperação com e-mail real foi validada na instância de teste com uma compra Empresas simulada.

## Revisão local do ciclo de acesso

O checkout direto e o vínculo de uma compra recuperada aceitam uma empresa já administrada pelo titular. O site pré-seleciona a única opção, pede escolha quando há várias e oferece o cadastro de uma nova empresa se a conta ainda não administra nenhuma. Um espaço de avaliação existente do próprio plano é reaproveitado. A empresa escolhida passa a aplicar o limite de cinco agendas na próxima ativação e preserva seus vínculos e histórico.

O portal e a tela Conta dos aplicativos mostram ao titular quando o acesso está nos cinco dias de tolerância de uma renovação em atraso. O portal confirma a compra com acesso à página de downloads. Após o vencimento, continuam disponíveis os ajustes dos atendimentos já marcados e o lançamento ou correção do recebimento de atendimentos concluídos. As mudanças desta revisão estão no código local.

- [Contrato de recebimento e assinatura](https://docs.kiwify.com.br/api-reference/webhooks/receiving)
- [Eventos de assinatura](https://docs.kiwify.com.br/api-reference/webhooks/subscription-events)
- [Parâmetros do checkout](https://ajuda.kiwify.com.br/pt-br/article/como-passar-parametros-de-rastreamento-na-url-do-checkout-src-utm-tags-entre-outros-1spiptc/)
