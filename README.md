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
* **Solução de Compilação:** Para evitar o erro crítico de travamento de arquivos do compilador .NET (UnauthorizedAccessException no apphost.exe), os arquivos .csproj foram isolados configurando tags explícitas de caminhos de saída (BaseBaseIntermediateOutputPath e BaseOutputPath), permitindo builds em paralelo sem concorrência de disco.

### 3. Comunicação Reversa Baseada em Eventos (Stripe Webhook)
* **O que foi feito:** Criação de um endpoint dedicado em Payment.API para receber o retorno assíncrono de operadoras de cartão.
* **Por que usar Webhook em vez de APIs normais?** Evita o antipadrão de Polling (onde o sistema fica perguntando de 5 em 5 minutos se o pagamento foi aprovado). O sistema processa o pedido, libera a thread HTTP, e aguarda de forma reativa o Stripe bater de volta na nossa porta confirmando a transação. O endpoint foi criado nesta V1 para simular perfeitamente o recebimento de payloads reais de produção.

### 4. Resiliência no Pipeline de Mensageria (MassTransit & Kafka)
Durante a integração síncrona do MassTransit com o Kafka, enfrentamos problemas de race conditions (quando o barramento tentava consumir de um tópico que o Kafka ainda não havia propagado os metadados locais). A arquitetura foi corrigida e estabilizada usando:
* **MassTransitHostOptions:** Configurado com WaitUntilStarted = true para travar a inicialização do Kestrel. A API só abre as portas HTTP para receber requisições do Gateway após o driver garantir que a conexão com o broker está de pé.
* **CreateIfMissing:** Configuração explícita nas especificações do TopicEndpoint, forçando o MassTransit a registrar a criação de partições e replication factors do payment-approved-topic em tempo de execução se o broker estiver limpo.

### 5. Padrão Fan-Out de Consumo
* **O que foi feito:** O evento PaymentApprovedEvent publicado pela API de pagamento é consumido simultaneamente por múltiplos serviços independentes.
    * Duas instâncias do Checkout dividem a carga via Consumer Group único (checkout-service-group) para atualizar o status do pedido no MongoDB para APPROVED.
    * A Notification.API (Background Worker) captura o evento para simular o disparo de e-mails/alertas ao cliente.
    * A Inventory.API (Background Worker) captura o mesmo evento de forma isolada para computar a baixa de mercadorias.

---

## Stack Tecnológica Utilizada

* **Runtime:** .NET 9 (C# 12)
* **Mensageria:** Apache Kafka com abstração MassTransit
* **Banco de Dados Transacional:** MongoDB (Driver oficial assíncrono para C#)
* **Cache & Rate Limit:** Redis
* **Reverse Proxy / Load Balancer:** YARP (Yet Another Reverse Proxy)
* **Arquitetura:** Event-Driven Architecture (EDA) / Microservices

## Como Executar e Validar o Fluxo Ponta a Ponta

### 1. Subir a Infraestrutura de Containers
Certifique-se de que o Docker está rodando e execute o comando abaixo para subir o Kafka, MongoDB e Redis:
```json
docker compose up -d
```
### 2. Iniciar a Solution
Configure o Visual Studio para rodar múltiplos projetos simultaneamente (*Multiple Startup Projects*):

* ECommerce.Gateway
* ECommerce.Checkout.API
* ECommerce.Checkout.API.Instancia2
* ECommerce.Payment.API
* ECommerce.Notification.API
* ECommerce.Inventory.API

### 3. Simular a Criação de um Pedido (Escrita)
Dispare uma requisição `POST` para o Gateway criar o pedido inicial (o Gateway jogará a requisição em Round-Robin para uma das instâncias do Checkout, salvando no MongoDB com status `Pending`):

* **URL:** `http://localhost:5000/api/checkout/orders`
* **JSON:**
```json
{
  "orderId": "PEDIDO-ESTUDO-SYSTEM-DESIGN",
  "customerId": "leonardo_mendes",
  "amount": 350.00,
  "items": ["Teclado Mecânico", "Mouse Gamer"]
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
