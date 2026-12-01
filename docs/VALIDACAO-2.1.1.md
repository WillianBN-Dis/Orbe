# Validação do Orbe 2.1.1 — 30/11/2026

## O que mudou

- As observações da ficha preenchem o campo editável do agendamento manual e fixo no Windows e no Android. O site também preenche esse campo no agendamento manual.
- O texto editado fica no atendimento ou na série. A ficha mantém suas observações e a cliente continua sem acesso às anotações da equipe.

## Instalação

Feche o Orbe antes de rodar o instalador Windows. O APK tem código interno **20108** e mantém a assinatura do Android 2.1.0.

## Validação

- Windows 2.1.1.20108 iniciou com a tela de login. Os formulários manual e fixo foram exercitados com fichas sintéticas.
- APK oficial com pacote, versão e assinatura verificados. O fluxo Android em aparelho físico ainda precisa ser conferido.
- Navegador a 390 px confirmou preenchimento da ficha, troca de cliente e persistência da edição apenas no agendamento. Passaram 182 verificações HTTP/PostgreSQL com dados sintéticos, incluindo a privacidade na remarcação.
- Site oficial 2.1.1 conferido com o JavaScript publicado, página de planos e rotas de assinatura.

## SHA-256

- Orbe-Setup-2.1.1.exe — 149ef9d5133c1acf6c8742a0c23806b3d66ef55bef4feeb7ea14f542bdc6de7f
- Orbe-2.1.1.apk — b3c2ada2b08e555064668c6d2baa933ee6613f6d8110ffe760ce9ad98c656ba7
