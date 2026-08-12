# Mapeamento do Modelo de Domínio

**Persistência:** MongoDB (banco de documentos) **Stack:** .NET / ASP.NET Core Identity para autenticação

------

## 1. Classificação de Domínios

| Domínio           | Classificação | Decisão                                                      |
| ----------------- | ------------- | ------------------------------------------------------------ |
| **Core**          | —             | Não existe. O projeto é de portfólio: o objetivo é exercitar técnicas, não competir num mercado. Não há diferencial sobre um e-commerce padrão. |
| Identity / Acesso | Generic       | Resolvido pelo ASP.NET Core Identity. Não entra no mapa de domínio. |
| Payment           | Generic       | Resolvido pelo gateway Stripe. A fonte de verdade do status é externa. |
| Catalog           | Supporting    | Necessário e específico, mas commodity. Modelagem simples.   |
| Order             | Supporting    | Agregado mais complexo do sistema. Recebe o investimento técnico principal (DDD tático completo). |
| Stock             | Supporting    | Modelagem enxuta, isolada atrás de métodos de domínio.       |

> **Nota sobre o foco técnico:** na ausência de core domain, o investimento em DDD tático se concentra em `Order` — não por ser "o principal do negócio", mas por concentrar máquina de estados, invariantes de valor, imutabilidade pós-confirmação e coordenação assíncrona com `Payment` e `Inventory`. Os demais contextos ficam deliberadamente simples. **Essa assimetria é intencional e é o sinal técnico do projeto.**

------

## 2. Bounded Contexts

| Contexto    | Agregados                      |
| ----------- | ------------------------------ |
| **Catalog** | `Product`, `Category`          |
| **Stock**   | `Inventory`                    |
| **Sales**   | `Order`, `Payment`, `Customer` |

O contexto de **Identity** aparece apenas no mapa de infraestrutura, como contexto genérico. `Sales` consome dele exclusivamente um identificador opaco (`UserId`), sem foreign key e sem navegação.

**Snapshot de preço:** `product_name`, `sku` e `unit_amount_in_cents` são cópias do estado do produto no instante da compra. Nunca resolvidos por lookup. Se o catálogo mudar amanhã, o pedido de ontem continua exibindo o que foi efetivamente cobrado.

**Imutabilidade:** após `Paid`, os campos `items`, `total_amount` e `shipping_address` não admitem alteração.

**Ciclo de reserva:**

| Momento                     | Operação                                                     |
| --------------------------- | ------------------------------------------------------------ |
| Checkout iniciado           | `Reserve(qty)` — valida contra `available`, incrementa `reserved` |
| Pagamento aprovado          | `ConfirmShipment(qty)` — decrementa `on_hand` e `reserved`   |
| Pagamento expirado/recusado | `ReleaseReservation(qty)` — decrementa `reserved`            |

O estoque não é reservado no carrinho — apenas no checkout, com TTL. Reservar antes permitiria derrubar a loja apenas enchendo carrinhos.

## 3. Agregados

Regra aplicada em todo o modelo: **dentro do agregado, referência por objeto (subdocumento embutido); entre agregados, referência por ID.**

### 3.1 `Order` — agregado raiz

Contexto: Sales

```jsonc
{
  "_id": "UUID",
  "customer_id": "UUID",              // ref. entre agregados
  "status": "Pending | AwaitingPayment | Paid | Shipped | Delivered | Canceled",
  "created_at": "ISODate",
  "idempotency_key": "string",        
  "items": [                          // EMBUTIDO
    {
      "product_id": "UUID",
      "product_name": "string",       
      "unit_amount_in_cents": "long", // snapshot — preço congelado
      "quantity": "int"
    }
  ],
  "shipping_address": {               // EMBUTIDO — Value Object
    "zip_code": "string",
    "street": "string",
    "district": "string",
    "city": "string",
    "state": "string",
    "number": "string"
  },
  "total_amount_in_cents": "long"
}
```

**Snapshot de preço:** `product_name`, `sku` e `unit_amount_in_cents` são cópias do estado do produto no instante da compra. Se o catálogo mudar amanhã, o pedido de ontem continua exibindo o que foi efetivamente cobrado.

**Imutabilidade:** após `Paid`, os campos `items`, `total_amount` e `shipping_address` não admitem alteração.

------

### 3.2 `Payment` — agregado raiz

Contexto: Sales

```jsonc
{
  "_id": "UUID",
  "order_id": "UUID",                 // ref. entre agregados
  "status": "Pending | Approved | Canceled | Refunded",
  "amount_in_cents": "long",
  "method": "Card | Pix | Boleto",    // enum
  "gateway_transaction_id": "string",
  "stripe_event_id": "string",        // índice único — idempotência de webhook
  "created_at": "ISODate"
}
```

**Idempotência:** `stripe_event_id` com índice único. Webhooks chegam duplicados e fora de ordem; sem essa garantia, o pedido é marcado como pago mais de uma vez.

------

### 3.3 `Customer` — agregado raiz

Contexto: Sales

```jsonc
{
  "_id": "UUID",
  "user_id": "UUID",                  // ref. ao Identity (contexto externo)
  "name": "string",
  "email": "string",                  // VO Email
  "address": {                        // EMBUTIDO — Value Object
    "zip_code": "string",
    "street": "string",
    "district": "string",
    "city": "string",
    "state": "string",
    "number": "string"
  }
}
```

**`user_id`** é um VO opaco. O domínio de Sales sabe apenas que existe um identificador de usuário externo. Não há foreign key entre os contextos, e nenhuma referência a `Microsoft.AspNetCore.Identity` no projeto de domínio.

------

### 3.4 `Product` — agregado raiz

Contexto: Catalog

```jsonc
{
  "_id": "UUID",
  "name": "string",
  "description": "string",
  "price_in_cents": "long",
  "category_id": "UUID"               // ref. entre agregados
}
```

------

### 3.5 `Category` — agregado raiz

Contexto: Catalog

```jsonc
{
  "_id": "UUID",
  "name": "string",
  "description": "string",
  "parent_category_id": "UUID | null" 
}
```

------

### 3.6 `Inventory` — agregado raiz

Contexto: Stock

```jsonc
{
  "_id": "UUID",
  "product_id": "UUID",     
  "on_hand": "int",
  "reserved": "int"
}
```

**Ciclo de reserva:**

| Momento                     | Operação                                                     |
| --------------------------- | ------------------------------------------------------------ |
| Checkout iniciado           | `Reserve(qty)` — valida contra `available`, incrementa `reserved` |
| Pagamento aprovado          | `ConfirmShipment(qty)` — decrementa `on_hand` e `reserved`   |
| Pagamento expirado/recusado | `ReleaseReservation(qty)` — decrementa `reserved`            |

O estoque **não** é reservado no carrinho — apenas no checkout, com TTL

------

## 4. Value Objects

| VO          | Onde aparece                   | Regra encapsulada                                         |
| ----------- | ------------------------------ | --------------------------------------------------------- |
| `Email`     | `Customer`                     | Normalização (trim + lowercase), validação de formato     |
| `Address`   | `Customer`, `Order` (shipping) | CEP, UF válida, campos obrigatórios                       |
| `Money`     | `Order`, `Payment`, `Product`  | Inteiro em centavos, moeda, aritmética sem arredondamento |
| `UserId`    | `Customer`                     | Identificador opaco do contexto de Identity               |
| `OrderItem` | `Order`                        | Snapshot imutável de produto + preço + quantidade         |

## 5. Decisões Registradas

### 5.1 Identity fora do mapa de domínio

Autenticação é infraestrutura, não domínio. Nenhum especialista de negócio de e-commerce fala em "security stamp" ou "lockout".

Consequência prática: contexto de persistência próprio, sem foreign key para `Sales`, e nenhuma navegação de objeto entre eles.

### 5.2 Estoque como agregado separado, não `int` em `Product`

Um `int StockQuantity` bastaria se a única regra fosse "não vender mais do que tem". Não é o caso: reserva com TTL exige distinguir quantidade física de quantidade comprometida, e reserva tem ciclo de vida próprio — o sinal clássico de agregado separado. Além disso, estoque pertence à linguagem de logística, não à de catálogo.

------

## Pontos Fora de Escopo

- **Multi-armazém** — `Inventory` assume depósito único.
- **Variações de produto (SKU)** — não há tamanho/cor. Quando houver, a unidade de estoque deixa de ser o produto e passa a ser a variante, e `Inventory` passa a ser chaveado por SKU.
- **Carrinho persistido** — carrinho não é persistido, fica no cliente ou em cache com TTL