# ECommerceSystemm - Plataforma de Microsserviços Reativos
<img width="1600" height="1140" alt="ecommerce_architecture_diagram" src="https://github.com/user-attachments/assets/45c0106e-500e-45b9-978c-7c6f64f2f501" />

Este repositório contém a implementação de uma arquitetura de e-commerce baseada em microsserviços distribuídos, utilizando .NET 9, Apache Kafka como barramento de mensageria assíncrona, MongoDB como banco de dados transacional NoSQL e YARP (Yet Another Reverse Proxy) como API Gateway de borda.

O objetivo central deste projeto foi testar na prática os conteúdos que consumi sobre System Design e microsserviços, simulando um sistema de e-commerce focado na parte de checkout. O projeto ainda está em desenvolvimento e, nas próximas etapas, irei implementar mais requisitos de negócio, testes e uma integração verdadeira com a API do Stripe.

## Componentes Implementados e Decisões de Engenharia

### 1. Borda, Roteamento e Proteção (YARP Gateway & Redis)
* **O que foi feito:** Centralização de todas as portas internas atrás do YARP rodando na porta 5000. Implementação de política customizada de controle de vazão (RateLimiterPolicy) integrada ao Redis.
* **Motivação de Negócio:** Proteger as APIs transacionais internas contra ataques de negação de serviço (DDoS) ou scripts maliciosos de scraping de preços. O Gateway gerencia o tráfego de forma transparente, distribuindo as requisições para os clusters corretos.

### 2. Escala Horizontal do Checkout (Evitando Conflito de Concorrência)
* **O que foi feito:** Clonagem lógica da Checkout.API em duas instâncias em tempo de execução (Instancia 1 na porta 5056 e Instancia 2 na porta 5057). O tráfego do Gateway foi configurado para usar a política de balanceamento de carga RoundRobin.
* **Solução de Compilação:** Os dois `.csproj` dividem a mesma pasta, então sem isolamento eles disputam `bin/`, `obj/` e o mesmo `launchSettings.json` — o que causava tanto o travamento de arquivos do compilador (`UnauthorizedAccessException` no `apphost.exe`) quanto colisão de porta no startup. O `ECommerce.Checkout.API.Instancia2.csproj` usa imports explícitos do SDK para conseguir definir `BaseIntermediateOutputPath` antes do import (`obj\Instancia2\`), mais `BaseOutputPath` (`bin\Instancia2\`) e `AppDesignerFolder` apontando para uma pasta `Properties2/` com o seu próprio perfil de execução na porta 5057.

### 3. Comunicação Reversa Baseada em Eventos (Stripe Webhook)
* **O que foi feito:** Criação de um endpoint dedicado em Payment.API para receber o retorno assíncrono de operadoras de cartão.
* **Por que usar Webhook em vez de APIs normais?** Evita o antipadrão de Polling (onde o sistema fica perguntando de 5 em 5 minutos se o pagamento foi aprovado). O sistema processa o pedido, libera a thread HTTP, e aguarda de forma reativa o Stripe bater de volta na nossa porta confirmando a transação. O endpoint foi criado nesta V1 para simular perfeitamente o recebimento de payloads reais de produção.

### 4. Resiliência no Pipeline de Mensageria (MassTransit & Kafka)
Durante a integração do MassTransit com o Kafka apareceram race conditions: o barramento tentava consumir de um tópico cujos metadados o Kafka ainda não havia propagado localmente. As decisões atuais:
* **`CreateIfMissing`:** configurado em todos os `TopicEndpoint`, com partições e replication factor explícitos. É o que resolve a race condition de fato: sem ele, um consumer que sobe antes do primeiro produce falha com `Unknown topic or partition`, e o `KafkaConnectionException` derruba o barramento inteiro — a API continua respondendo HTTP, mas o `ITopicProducer` deixa de resolver e todo request vira 500. O `KAFKA_AUTO_CREATE_TOPICS_ENABLE` do `docker-compose.yml` não cobre esse caso, porque só age no produce.
* **`AutoOffsetReset.Earliest`** em todos os `TopicEndpoint`: um consumer novo (ou um restart com o grupo sem offset salvo) lê o tópico desde o início, o que garante que nenhum evento se perca durante uma subida fora de ordem. Efeito colateral esperado em dev: eventos de testes anteriores reaparecem nos logs a cada restart.
* **MassTransit 8.x:** a v9 passou a exigir licença comercial e se recusa a inicializar o barramento sem ela. O projeto está fixado na 8.5.10 (Apache 2.0), cuja API para o uso aqui (`AddRider`, `UsingKafka`, `TopicEndpoint`, `AddProducer`) é idêntica.

### 5. Padrão Fan-Out de Consumo
* **O que foi feito:** O evento PaymentApprovedEvent publicado pela API de pagamento é consumido simultaneamente por múltiplos serviços independentes.
    * Duas instâncias do Checkout dividem a carga via Consumer Group único (checkout-service-group) para atualizar o status do pedido no MongoDB para APPROVED.
    * A Notification.API (Background Worker) captura o evento para simular o disparo de e-mails/alertas ao cliente.
    * A Inventory.API (Background Worker) captura o mesmo evento de forma isolada para computar a baixa de mercadorias.

---

## Stack Tecnológica Utilizada

* **Runtime:** .NET 10
* **Mensageria:** Apache Kafka com abstração MassTransit 8.5.10
* **Banco de Dados Transacional:** MongoDB (Driver oficial assíncrono para C#)
* **Cache & Rate Limit:** Redis
* **Reverse Proxy / Load Balancer:** YARP (Yet Another Reverse Proxy)
* **Arquitetura:** Event-Driven Architecture (EDA) / Microservices

## Como Executar e Validar o Fluxo Ponta a Ponta

**Pré-requisitos:** .NET SDK 10 e Docker.

### 1. Subir a Infraestrutura de Containers
Certifique-se de que o Docker está rodando e execute o comando abaixo para subir o Kafka, MongoDB e Redis:
```bash
docker compose up -d
```

> **Atenção se você tiver MongoDB instalado nativamente:** o serviço nativo do Windows também escuta na 27017 e ganha das conexões a `localhost`, então as APIs gravam nele e o container fica ofuscado (o volume `mongo-data` nunca recebe nada). Para usar o container, pare o serviço nativo (`Stop-Service MongoDB`) ou remapeie a porta no `docker-compose.yml` e ajuste a connection string.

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
| Kafka UI | 8080 |

Todos os serviços rodam no perfil `http`. O Payment tem `UseHttpsRedirection` ativo: subindo-o no perfil `https`, o webhook proxiado pelo Gateway toma um 307 para a porta HTTPS que o YARP não segue.

### 3. Simular a Criação de um Pedido (Escrita)
Dispare uma requisição `POST` para o Gateway criar o pedido inicial (o Gateway jogará a requisição em Round-Robin para uma das instâncias do Checkout, salvando no MongoDB com status `Pending`):

* **URL:** `http://localhost:5000/api/checkout/orders`
* **JSON** (os campos batem com o record `Order`: `Id`, `CustomerId`, `TotalAmount`):
```json
{
  "id": "PEDIDO-ESTUDO-SYSTEM-DESIGN",
  "customerId": "leonardo_mendes",
  "totalAmount": 350.00
}
```
### 4. Disparar o Webhook de Confirmação (Simulação Stripe)
Simule o sinal reativo enviado pelo servidor do Stripe confirmando que o pagamento deu certo em background:

URL: http://localhost:5000/api/payments/webhooks/stripe
```json
{
  "eventType": "payment_intent.succeeded",
  "data": {
    "orderId": "PEDIDO-ESTUDO-SYSTEM-DESIGN",
    "customerId": "leonardo_mendes",
    "amount": 350.00,
    "status": "succeeded"
  }
}
```
### 5. Resultado nos Consoles

Você verá todas as engrenagens rodando ao mesmo tempo: A API de pagamento processa o payload, publica no Kafka, os consumers do Checkout interceptam o evento e atualizam o status no MongoDB para APPROVED, enquanto os Workers de Notificação e Estoque processam suas respectivas regras de negócio em paralelo de forma totalmente desacoplada.

O que confere que o fluxo fechou:

* **Checkout:** `Pedido PEDIDO-ESTUDO-SYSTEM-DESIGN atualizado para o status: APPROVED.` Um `LogWarning` de "não foi encontrado" significa que o `Id` do pedido não bate com o `orderId` do webhook.
* **Inventory** e **Notification:** cada um logando o consumo do mesmo evento, em paralelo.
* **MongoDB:** o documento em `checkoutdb.orders` com `Status: "Approved"`.
* **Kafka UI** (`http://localhost:8080`): os tópicos `order-created-topic` e `payment-approved-topic` com mensagens, e os 4 consumer groups registrados.

> Todos os `TopicEndpoint` usam `AutoOffsetReset.Earliest`, então a cada restart os consumers releem o tópico desde o início. Eventos de testes anteriores reaparecem nos logs — é esperado. Note que o `PaymentApprovedConsumer` não é idempotente: no replay o update não encontra mudança a fazer e cai no `LogWarning`.
