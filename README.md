# ECommerceSystem - Plataforma de Microsserviços Reativos
<img width="1600" height="1140" alt="ecommerce_architecture_diagram" src="https://github.com/user-attachments/assets/45c0106e-500e-45b9-978c-7c6f64f2f501" />

Este repositório contém a implementação de uma arquitetura de e-commerce baseada em microsserviços distribuídos, utilizando .NET 10, Apache Kafka como barramento de mensageria assíncrona, PostgreSQL (via EF Core) como banco de dados transacional e YARP (Yet Another Reverse Proxy) como API Gateway de borda.

O objetivo central deste projeto foi testar na prática os conteúdos que consumi sobre System Design e microsserviços, simulando um sistema de e-commerce focado na parte de checkout. O projeto ainda está em desenvolvimento e, nas próximas etapas, irei implementar mais requisitos de negócio, testes e uma integração verdadeira com a API do Stripe.

## Componentes Implementados e Decisões de Engenharia

### 1. Borda, Roteamento e Proteção (YARP Gateway)
* **O que foi feito:** Centralização de todas as portas internas atrás do YARP rodando na porta 5000. Implementação de política customizada de controle de vazão (RateLimiterPolicy) com janela fixa em memória. O contador hoje é global e por instância — particioná-lo por cliente e distribuí-lo no Redis está planejado para a fase de autenticação.
* **Motivação de Negócio:** Proteger as APIs transacionais internas contra ataques de negação de serviço (DDoS) ou scripts maliciosos de scraping de preços. O Gateway gerencia o tráfego de forma transparente, distribuindo as requisições para os clusters corretos.

### 2. Escala Horizontal do Checkout (Evitando Conflito de Concorrência)
* **O que foi feito:** Clonagem lógica da Checkout.API em duas instâncias em tempo de execução (Instancia 1 na porta 5056 e Instancia 2 na porta 5057). O tráfego do Gateway foi configurado para usar a política de balanceamento de carga RoundRobin, com **active health check** sondando os destinos a cada 10s.
* **Por que active health check:** sem ele o RoundRobin distribui tráfego para instâncias mortas e quem descobre é o cliente, com metade das requisições falhando. Com `ConsecutiveFailures` e threshold 3, uma instância que não responde a 3 sondagens seguidas sai do balanceamento e volta sozinha quando se recupera — um blip isolado não tira ninguém do ar.
* **Solução de Compilação:** Os dois `.csproj` dividem a mesma pasta, então sem isolamento eles disputam `bin/`, `obj/` e o mesmo `launchSettings.json` — o que causava tanto o travamento de arquivos do compilador (`UnauthorizedAccessException` no `apphost.exe`) quanto colisão de porta no startup. O `ECommerce.Checkout.API.Instancia2.csproj` usa imports explícitos do SDK para conseguir definir `BaseIntermediateOutputPath` antes do import (`obj\Instancia2\`), mais `BaseOutputPath` (`bin\Instancia2\`) e `AppDesignerFolder` apontando para uma pasta `Properties2/` com o seu próprio perfil de execução na porta 5057.

### 3. Comunicação Reversa Baseada em Eventos (Stripe Webhook)
* **O que foi feito:** Criação de um endpoint dedicado em Payment.API para receber o retorno assíncrono de operadoras de cartão.
* **Por que usar Webhook em vez de APIs normais?** Evita o antipadrão de Polling (onde o sistema fica perguntando de 5 em 5 minutos se o pagamento foi aprovado). O sistema processa o pedido, libera a thread HTTP, e aguarda de forma reativa o Stripe bater de volta na nossa porta confirmando a transação. O endpoint foi criado nesta V1 para simular perfeitamente o recebimento de payloads reais de produção.

### 4. Resiliência no Pipeline de Mensageria (MassTransit & Kafka)
Durante a integração do MassTransit com o Kafka apareceram race conditions: o barramento tentava consumir de um tópico cujos metadados o Kafka ainda não havia propagado localmente. As decisões atuais:
* **`CreateIfMissing`:** configurado em todos os `TopicEndpoint`, com partições e replication factor explícitos. É o que resolve a race condition de fato: sem ele, um consumer que sobe antes do primeiro produce falha com `Unknown topic or partition`, e o `KafkaConnectionException` derruba o barramento inteiro — a API continua respondendo HTTP, mas o `ITopicProducer` deixa de resolver e todo request vira 500. O `KAFKA_AUTO_CREATE_TOPICS_ENABLE` do `docker-compose.yml` não cobre esse caso, porque só age no produce.
* **`AutoOffsetReset.Earliest`** em todos os `TopicEndpoint`: um consumer novo (ou um restart com o grupo sem offset salvo) lê o tópico desde o início, o que garante que nenhum evento se perca durante uma subida fora de ordem. Efeito colateral esperado em dev: eventos de testes anteriores reaparecem nos logs a cada restart.
* **MassTransit 8.x:** a v9 passou a exigir licença comercial e se recusa a inicializar o barramento sem ela. O projeto está fixado na 8.5.10 (Apache 2.0), cuja API para o uso aqui (`AddRider`, `UsingKafka`, `TopicEndpoint`, `AddProducer`) é idêntica.

### 5. Health Checks Reais e Balanceamento Consciente

Antes, o único health check era um `MapGet` que devolvia `200 OK` sem olhar dependência nenhuma — e o YARP balanceava sem sondar nada. Isso escondeu uma falha real: quando o rider Kafka faultou, os serviços seguiram respondendo `200` enquanto **todo `POST` retornava 500**, porque o `ITopicProducer` deixou de resolver.

São três perguntas diferentes, e juntá-las num endpoint só é o que produz decisão errada:

| Endpoint | Responde | Quem consome |
|---|---|---|
| `/health/live` | O processo está de pé? | o active health check do YARP |
| `/health/ready` | Consigo atender um request? | um orquestrador, no futuro |
| `/health/dependencies` | Tem alguma dependência quebrada? | monitoração — não tira ninguém do ar |

**O critério que decide em qual endpoint cada check entra:** `ready` só recebe o que impede atender uma requisição HTTP. Todo o resto vai para `dependencies`, que devolve `503` para sinalizar sem gate nenhum. Aplicado serviço a serviço:

| Serviço | `/health/ready` | `/health/dependencies` |
|---|---|---|
| Checkout ×2 | `postgres`, `kafka` | `masstransit` |
| Payment | `kafka` | `redis`, `masstransit` |
| Inventory / Notification | — vazio, responde `200` sempre | `kafka`, `masstransit` |

O Redis do Payment é o caso que explica a regra. Ele não está no caminho de request nenhum: o `WebhookController` injeta só o `ITopicProducer`, e o Redis aparece no `OrderCreatedConsumer` como chave de idempotência. Se o Redis cair, o webhook continua sendo atendido normalmente — o que quebra é o consumo assíncrono. Colocá-lo em `ready` diria "não me mande tráfego", tirando de serviço uma API que está funcionando; e contradiria o `AbortOnConnectFail = false` do multiplexer, que existe justamente para a aplicação não parar por causa do cache. Ele fica em `dependencies`, com `Unhealthy` — porque é falha real e precisa de alarme, só não é falha de atendimento. O Kafka do Payment é o oposto: o webhook produz o evento dentro do `POST`, então sem broker ele não atende, e por isso gate a readiness.

* **Por que o YARP sonda `/health/live` e não `/health/ready`:** sondar readiness parece mais rigoroso, mas com Kafka ou Postgres fora as duas instâncias do Checkout reprovariam juntas, o cluster ficaria sem destino saudável e o Gateway passaria a devolver `503` para *todo* o tráfego — transformando uma degradação parcial em queda total. Sondando liveness, uma instância morta sai do balanceamento e uma instância viva com dependência degradada continua servindo o que consegue.
* **Efeito colateral bom:** como `/health/live` não roda check nenhum, as sondagens do YARP **não produzem nenhuma mensagem Kafka** — verificado com o offset do `healthchecks-topic` parado durante as sondagens.
* **Kafka é checado por duas vias:** o `AspNetCore.HealthChecks.Kafka` valida a escrita no broker produzindo uma mensagem num tópico dedicado; o `masstransit` — registrado automaticamente pelo `AddMassTransit` — reporta o estado de cada endpoint do barramento e pega o caso do *consumer* faultado, que o produce isolado não detecta. Foi exatamente esse o modo de falha real, e é por isso que o bus não leva `MinimalFailureStatus`: limitar a severidade o impediria de reportar `Unhealthy` justo no cenário que interessa. Quem o mantém fora do gate é a tag `dependencies`, não um teto de severidade.
* **Janela de detecção:** `ConsecutiveFailures` com threshold 3 e intervalo de 10s significa até 30s até uma instância morta sair do balanceamento. Requisições nessa janela ainda podem falhar; diminuir o intervalo reduz a janela ao custo de mais sondagens.

Os endpoints não são expostos pelo Gateway — o YARP sonda os destinos diretamente, e não publicar o estado da infra evita vazar qual dependência está fora. Para inspecionar, consulte direto a porta do serviço:

```bash
curl http://localhost:5056/health/ready          # Checkout: postgres, kafka
curl http://localhost:5095/health/ready          # Payment:  kafka
curl http://localhost:5031/health/dependencies   # Inventory: kafka, masstransit
```

`/health/ready` e `/health/dependencies` retornam `200` com `status: Healthy` ou `503` com o detalhe de qual check reprovou e por quê. `/health/live` responde `OK` em texto puro. Note que o `/health/ready` do Inventory e do Notification não tem check nenhum hoje e responde `200` sempre — são consumidores puros, sem dependência de atendimento; ganha conteúdo quando entrar um banco de estoque.

### 6. Padrão Fan-Out de Consumo
* **O que foi feito:** O evento PaymentApprovedEvent publicado pela API de pagamento é consumido simultaneamente por múltiplos serviços independentes.
    * Duas instâncias do Checkout dividem a carga via Consumer Group único (checkout-service-group) para marcar o pedido como `Paid` no PostgreSQL.
    * A Notification.API (Background Worker) captura o evento para simular o disparo de e-mails/alertas ao cliente.
    * A Inventory.API (Background Worker) captura o mesmo evento de forma isolada para computar a baixa de mercadorias.

### 7. Modelagem de Domínio do Checkout (DDD Tático)
* **O que foi feito:** O pedido deixou de ser um record anêmico que servia ao mesmo tempo de corpo da requisição, entidade do EF e resposta. Agora `Order` é um agregado com regras próprias, e a API recebe e devolve DTOs separados (`CreateOrderRequest`, `OrderResponse`). O mapeamento completo está em [`docs/mapeamento-dominio.md`](docs/mapeamento-dominio.md).
    * **Agregado `Order`:** só nasce pelo `Order.Create`, que exige ao menos um item. O total (`TotalAmountInCents`) é **calculado a partir dos itens**, nunca informado pelo cliente. Mudanças de status passam por métodos de negócio (`MarkAsPaid`), que recusam transições inválidas com `409`.
    * **Value Objects:** `ShippingAddress` (normaliza CEP e UF, valida campos obrigatórios) e `OrderItem` (snapshot de produto, preço em centavos e quantidade). Como são `record`, a igualdade é por valor.
    * **Building blocks compartilhados:** `Ecommerce.BuildingBlocks.Domain` reúne só abstrações técnicas — `EntityBase`, `AggregateRootBase`, `Specification` e `Guard` — sem nenhuma dependência externa. Conceitos de negócio ficam em cada serviço.
    * **Erros de domínio:** o domínio lança `DomainValidationException` sem saber de HTTP; quem traduz para `422` é o `GlobalExceptionHandler` do `SharedKernel`.
* **Persistência:** o EF Core mapeia o agregado diretamente, sem modelo de persistência intermediário. O endereço vira colunas da própria `orders` (`ComplexProperty`); os itens, por serem uma coleção, vão para `order_items` (`OwnsMany`), com uma chave que existe só no banco. Os tamanhos de coluna vêm das mesmas constantes que o domínio valida, para os dois nunca divergirem.
* **Idempotência do `POST`:** o cliente envia o header `Idempotency-Key`. Um índice único em `(customer_id, idempotency_key)` garante que um retry devolva o pedido original em vez de criar outro — inclusive quando duas requisições iguais chegam ao mesmo tempo e uma delas é barrada pelo índice.
* **Concorrência:** o `PaymentApprovedConsumer` carrega o agregado e chama `MarkAsPaid`, em vez de um `UPDATE` direto que passaria por cima das regras. A coluna de sistema `xmin` do Postgres funciona como token de concorrência otimista, então duas atualizações simultâneas do mesmo pedido não se sobrescrevem.

---

## Stack Tecnológica Utilizada

* **Runtime:** .NET 10
* **Mensageria:** Apache Kafka com abstração MassTransit 8.5.10
* **Banco de Dados Transacional:** PostgreSQL 17 com Entity Framework Core 10 (Npgsql)
* **Cache & Idempotência:** Redis (no Payment)
* **Reverse Proxy / Load Balancer:** YARP (Yet Another Reverse Proxy)
* **Arquitetura:** Event-Driven Architecture (EDA) / Microservices

## Como Executar e Validar o Fluxo Ponta a Ponta

**Pré-requisitos:** .NET SDK 10 e Docker.

### 1. Subir a Infraestrutura de Containers
Certifique-se de que o Docker está rodando e execute o comando abaixo para subir o Kafka, PostgreSQL e Redis:
```bash
docker compose up -d
```

Em seguida, aplique as migrations do Checkout (requer `dotnet tool install -g dotnet-ef`):
```bash
dotnet ef database update --project ECommerce.Checkout.API/ECommerce.Checkout.API.csproj
```

As migrations **não** rodam no startup de propósito: as duas instâncias do Checkout subiriam ao mesmo tempo e disputariam a mesma migração. Aplicar o schema é um passo separado do deploy.

> **Banco criado antes da modelagem de domínio:** a `InitialCreate` foi recriada junto com o agregado `Order`. Se o seu `checkoutdb` já tinha a versão anterior, apague o banco antes do `update` (`dotnet ef database drop --project ECommerce.Checkout.API/ECommerce.Checkout.API.csproj --force`); caso contrário o EF tenta criar tabelas que já existem.

> **Atenção se você tiver PostgreSQL instalado nativamente:** um serviço nativo escutando na 5432 ganha das conexões a `localhost`, e as APIs passam a gravar nele em vez do container. Pare o serviço nativo ou remapeie a porta no `docker-compose.yml` e ajuste a connection string.

### 2. Iniciar a Solution
No Visual Studio, configure *Multiple Startup Projects* com os 6 projetos. Pela linha de comando, um terminal por serviço:

```bash
dotnet run --project ECommerce.Gateway
dotnet run --project ECommerce.Checkout.API/ECommerce.Checkout.API.csproj
dotnet run --project ECommerce.Checkout.API/ECommerce.Checkout.API.Instancia2.csproj
dotnet run --project ECommerce.Payment.API
dotnet run --project ECommerce.Inventory.API
dotnet run --project Ecommerce.Notification.API
```

| Serviço | Porta |
|---|---|
| Gateway | 5000 |
| Checkout — instância 1 | 5056 |
| Checkout — instância 2 | 5057 |
| Payment | 5095 |
| Inventory | 5031 |
| Notification | 5080 |
| Kafka UI | 8081 |

Todos os serviços rodam no perfil `http`. O Payment tem `UseHttpsRedirection` ativo: subindo-o no perfil `https`, o webhook proxiado pelo Gateway toma um 307 para a porta HTTPS que o YARP não segue.

### 3. Simular a Criação de um Pedido (Escrita)
Dispare uma requisição `POST` para o Gateway criar o pedido (o Gateway jogará a requisição em Round-Robin para uma das instâncias do Checkout, salvando no PostgreSQL com status `Pending`). Os mesmos exemplos estão prontos em [`ECommerce.Checkout.API.http`](ECommerce.Checkout.API/ECommerce.Checkout.API.http).

* **URL:** `http://localhost:5000/api/checkout/orders`
* **Header obrigatório:** `Idempotency-Key: <qualquer texto único, até 64 caracteres>` — sem ele a API responde `400`.
* **JSON** (`Id`, status e total **não** são enviados: o domínio gera o `Id` e calcula o total a partir dos itens; valores em centavos):
```json
{
  "customerId": "3f9a2c1e-7b4d-4e8a-9c2f-1a2b3c4d5e6f",
  "shippingAddress": {
    "zipCode": "01310-100",
    "street": "Avenida Paulista",
    "number": "1000",
    "district": "Bela Vista",
    "city": "São Paulo",
    "state": "SP"
  },
  "items": [
    { "productId": "b1c2d3e4-f5a6-4b7c-8d9e-0f1a2b3c4d5e", "productName": "Teclado mecânico", "unitAmountInCents": 25000, "quantity": 1 },
    { "productId": "c2d3e4f5-a6b7-4c8d-9e0f-1a2b3c4d5e6f", "productName": "Mouse sem fio", "unitAmountInCents": 5000, "quantity": 2 }
  ]
}
```

A resposta é `202 Accepted` com o pedido criado — `id` gerado, `status: "Pending"`, `totalAmountInCents: 35000` e o CEP normalizado (`01310100`). **Guarde o `id`** para o passo 4.

* **Reenviar a mesma requisição com a mesma `Idempotency-Key`** devolve o mesmo pedido, sem criar outro nem publicar um novo evento.
* **Dados inválidos** (CEP sem 8 dígitos, UF inexistente, pedido sem itens, quantidade zero) retornam `422` com o campo que falhou.

### 4. Disparar o Webhook de Confirmação (Simulação Stripe)
Ao consumir o `OrderCreatedEvent`, o Payment já simula a cobrança e publica o `PaymentApprovedEvent` — então, depois do passo 3, o pedido passa a `Paid` sozinho. O webhook simula o caminho alternativo, em que a confirmação chega do Stripe. Use o `id` devolvido no passo 3 como `orderId`:

URL: http://localhost:5000/api/payments/webhooks/stripe
```json
{
  "eventType": "payment_intent.succeeded",
  "data": {
    "orderId": "<id devolvido no passo 3>",
    "customerId": "3f9a2c1e-7b4d-4e8a-9c2f-1a2b3c4d5e6f",
    "amount": 350.00,
    "status": "succeeded"
  }
}
```
Como o pedido já foi pago pelo fluxo automático, o Checkout recebe a segunda aprovação e a ignora — é a idempotência do consumer em ação.

### 5. Resultado nos Consoles

Você verá todas as engrenagens rodando ao mesmo tempo: o Checkout publica o pedido criado, o Payment processa a cobrança e publica a aprovação no Kafka, os consumers do Checkout marcam o pedido como `Paid` no PostgreSQL, enquanto os Workers de Notificação e Estoque processam suas respectivas regras de negócio em paralelo de forma totalmente desacoplada.

O que confere que o fluxo fechou:

* **Checkout:** `Pedido <id> atualizado para o status: Paid.` e, após o webhook, `Pedido <id> ja estava pago. Evento ignorado.` Um `LogWarning` de "não foi encontrado" significa que o `orderId` do webhook não bate com o `id` de nenhum pedido.
* **Inventory** e **Notification:** cada um logando o consumo do mesmo evento, em paralelo.
* **PostgreSQL:** a linha em `checkoutdb.orders` com `status = 'Paid'` e os itens em `checkoutdb.order_items` (`docker exec ecommerce-postgres psql -U checkout -d checkoutdb -c "select * from orders"`).
* **Kafka UI** (`http://localhost:8081`): os tópicos `order-created-topic` e `payment-approved-topic` com mensagens, e os 4 consumer groups registrados.

> Todos os `TopicEndpoint` usam `AutoOffsetReset.Earliest`, então a cada restart os consumers releem o tópico desde o início. Eventos de testes anteriores reaparecem nos logs — é esperado. O `PaymentApprovedConsumer` é idempotente: se o pedido já está `Paid`, ele loga `ja estava pago` e segue, sem tentar a transição de novo. Eventos antigos com `orderId` que não é um GUID (de antes da modelagem de domínio) são logados como inválidos e descartados.
