# Mapeamento do Modelo de Domínio

**Persistência:** MongoDB (banco de documentos)
**Stack:** .NET / ASP.NET Core Identity para autenticação
**Natureza do projeto:** portfólio (estudo de técnicas de DDD)

---

## 1. Classificação de Domínios

| Domínio | Classificação | Decisão |
|---|---|---|
| **Core** | — | Não existe. O projeto é de portfólio: o objetivo é exercitar técnicas, não competir num mercado. Não há diferencial sobre um e-commerce padrão. |
| Identity / Acesso | Generic | Resolvido pelo ASP.NET Core Identity. Não entra no mapa de domínio. |
| Payment | Generic | Resolvido pelo gateway Stripe. A fonte de verdade do status é externa. |
| Catalog | Supporting | Necessário e específico, mas commodity. Modelagem simples. |
| Order | Supporting | Agregado mais complexo do sistema. Recebe o investimento técnico principal (DDD tático completo). |
| Stock | Supporting | Modelagem enxuta, isolada atrás de métodos de domínio. |

> **Nota sobre o foco técnico:** na ausência de core domain, o investimento em DDD tático se concentra em `Order` — não por ser "o principal do negócio", mas por concentrar máquina de estados, invariantes de valor, imutabilidade pós-confirmação e coordenação assíncrona com `Payment` e `Inventory`. Os demais contextos ficam deliberadamente simples. **Essa assimetria é intencional e é o sinal técnico do projeto.**

---

## 2. Bounded Contexts

| Contexto | Agregados |
|---|---|
| **Catalog** | `Product`, `Category` |
| **Stock** | `Inventory` |
| **Sales** | `Order`, `Payment`, `Customer` |

**Mudança em relação ao esboço:** `Customer` deixou de ser contexto próprio. Uma entidade isolada, sem linguagem ubíqua nem invariantes próprias, não sustenta um bounded context — contexto não é pasta. `Customer` faz sentido em **Sales**, onde ele de fato importa (quem comprou, para onde entrega).

O contexto de **Identity** aparece apenas no mapa de infraestrutura, como contexto genérico upstream. `Sales` consome dele exclusivamente um identificador opaco (`UserId`), sem foreign key e sem navegação.

---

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
  "idempotency_key": "string",        // índice único — evita duplo checkout
  "items": [                          // EMBUTIDO
    {
      "product_id": "UUID",
      "product_name": "string",       // snapshot
      "sku": "string",                // snapshot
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

**Correções aplicadas ao esboço original:**

- `productId` / `quantidade` / `price` estavam soltos na raiz, o que limitava o pedido a **um único produto**. Viraram a coleção `items`.
- Adicionados `customer_id`, `status`, `created_at` e `total_amount`, todos ausentes.
- `items` é subdocumento embutido: sempre lido junto do pedido, nunca consultado isoladamente, cardinalidade limitada. É o caso canônico de embedding no MongoDB.

**Snapshot de preço:** `product_name`, `sku` e `unit_amount_in_cents` são cópias do estado do produto no instante da compra. Nunca resolvidos por lookup. Se o catálogo mudar amanhã, o pedido de ontem continua exibindo o que foi efetivamente cobrado.

**Imutabilidade:** após `Paid`, os campos `items`, `total_amount` e `shipping_address` não admitem alteração.

---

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

**Correção principal:** o esboço rotulava `Order` como raiz de `Payment`, mas o próprio desenho (com `PaymentId` próprio e `order_id` como referência) já descrevia dois agregados independentes. `Payment` **é agregado raiz próprio**.

**Justificativa da separação:**

1. Ciclos de vida distintos — um pedido admite N tentativas de pagamento (cartão recusado, nova tentativa, Pix), e o estorno ocorre muito depois da entrega.
2. A fonte de verdade do status é o Stripe, não o domínio. O estado chega por webhook assíncrono.
3. Consistência forte entre os dois é impossível na prática — o gateway já é eventualmente consistente. Embutir `Payment` em `Order` forçaria carregar o pedido inteiro a cada webhook, gerando contenção sem ganho.

**Sobre valores monetários:** `amount_in_cents` é `long`, não `decimal`. O Stripe opera exclusivamente em inteiros de centavos, e manter `decimal` no campo com "centavos" no comentário é um convite a bug de arredondamento. A conversão fica encapsulada no VO `Money`.

**Idempotência:** `stripe_event_id` com índice único. Webhooks chegam duplicados e fora de ordem; sem essa garantia, o pedido é marcado como pago mais de uma vez.

---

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

**Sobre a duplicação de `email`:** o e-mail existe também no Identity, e isso está correto. São conceitos distintos que coincidem: no Identity é **credencial de login**; em Sales é **canal de contato do cliente** — podendo inclusive divergir de propósito. Tratá-los como o mesmo campo é justamente o erro que o bounded context evita.

**`user_id`** é um VO opaco. O domínio de Sales sabe apenas que existe um identificador de usuário externo. Não há foreign key entre os contextos, e nenhuma referência a `Microsoft.AspNetCore.Identity` no projeto de domínio.

---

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

---

### 3.5 `Category` — agregado raiz

Contexto: Catalog

```jsonc
{
  "_id": "UUID",
  "name": "string",
  "description": "string",
  "parent_category_id": "UUID | null" // hierarquia por referência
}
```

**Por que não é filha de `Product`:** a categoria existe antes de qualquer produto e sobrevive à remoção dele. Além disso, é compartilhada por N produtos — e entidade filha pertence a exatamente um pai. Estar no mesmo bounded context não implica pertencimento: um contexto contém vários agregados, conversando por ID.

**Hierarquia:** a árvore não forma um único agregado. Cada `Category` referencia o pai por ID; a árvore é montada na consulta, não no domínio. Carregar toda a descendência para renomear um nó seria caro e geraria contenção desnecessária.

---

### 3.6 `Inventory` — agregado raiz

Contexto: Stock

```jsonc
{
  "_id": "UUID",
  "product_id": "UUID",               // índice único
  "on_hand": "int",
  "reserved": "int"
  // available = on_hand - reserved (calculado, não persistido)
}
```

**Correções aplicadas ao esboço original:**

- `available` era `boolean`. Não pode ser: é uma **quantidade** (`on_hand - reserved`), e é calculada, não armazenada.
- Faltava `on_hand` — a quantidade física, que é o dado mais importante do agregado.
- Faltava `product_id`, sem o qual não há como ligar o estoque ao catálogo.

**Ciclo de reserva:**

| Momento | Operação |
|---|---|
| Checkout iniciado | `Reserve(qty)` — valida contra `available`, incrementa `reserved` |
| Pagamento aprovado | `ConfirmShipment(qty)` — decrementa `on_hand` e `reserved` |
| Pagamento expirado/recusado | `ReleaseReservation(qty)` — decrementa `reserved` |

O estoque **não** é reservado no carrinho — apenas no checkout, com TTL. Reservar antes permitiria derrubar a loja apenas enchendo carrinhos.

---

## 4. Value Objects

| VO | Onde aparece | Regra encapsulada |
|---|---|---|
| `Email` | `Customer` | Normalização (trim + lowercase), validação de formato |
| `Address` | `Customer`, `Order` (shipping) | CEP, UF válida, campos obrigatórios |
| `Money` | `Order`, `Payment`, `Product` | Inteiro em centavos, moeda, aritmética sem arredondamento |
| `UserId` | `Customer` | Identificador opaco do contexto de Identity |
| `OrderItem` | `Order` | Snapshot imutável de produto + preço + quantidade |

No MongoDB, todos mapeiam naturalmente para **subdocumentos** — o que torna a modelagem como VO ainda mais direta do que em um relacional.

---

## 5. Decisões Registradas

### 5.1 Identity fora do mapa de domínio

Autenticação é infraestrutura, não domínio. Nenhum especialista de negócio de e-commerce fala em "security stamp" ou "lockout". O critério: se o conceito pode ser substituído (Identity → Keycloak) sem o negócio perceber, ele não pertence ao domínio.

Consequência prática: contexto de persistência próprio, sem foreign key para `Sales`, e nenhuma navegação de objeto entre eles.

### 5.2 Estoque como agregado separado, não `int` em `Product`

Um `int StockQuantity` bastaria se a única regra fosse "não vender mais do que tem". Não é o caso: reserva com TTL exige distinguir quantidade física de quantidade comprometida, e reserva tem ciclo de vida próprio — o sinal clássico de agregado separado. Além disso, estoque pertence à linguagem de logística, não à de catálogo.

### 5.3 Concorrência no estoque

Guard de domínio **não é suficiente**. Dois processos podem ler `available = 1` simultaneamente e ambos passarem na validação. É necessário controle no nível da persistência — no MongoDB, um `findOneAndUpdate` atômico com a condição no filtro:

```js
db.inventory.findOneAndUpdate(
  { product_id: pid, $expr: { $gte: [{ $subtract: ["$on_hand", "$reserved"] }, qty] } },
  { $inc: { reserved: qty } }
)
```

Retorno `null` significa estoque insuficiente. Este é o ponto de maior contenção do sistema.

### 5.4 Comunicação entre agregados por eventos

`Payment` aprovado não altera `Order` na mesma transação. O fluxo é:

```
PaymentApproved (webhook) → evento de domínio → handler → Order.MarkAsPaid()
                                                        → Inventory.ConfirmShipment()
```

Publicação via **outbox pattern**: o evento é gravado na mesma operação do agregado e publicado depois por um worker. Sem isso, uma falha no handler deixa `Order` dessincronizado de `Payment`.

### 5.5 Leitura versus escrita

A regra "referência apenas por ID" vale para o lado de **escrita**, onde vivem as invariantes. A vitrine precisa de produto com nome de categoria, breadcrumb e disponibilidade — isso é read model: projeção ou agregação, sem passar pelos agregados. Aplicar a disciplina de escrita nas consultas é o que faz DDD parecer impraticável.

### 5.6 Padronização

Nomenclatura em inglês, consistente entre domínio e persistência. O esboço original misturava `quantidade`, `endereco_*` e `shipping_*` no mesmo modelo.

---

## 6. Pontos Deliberadamente Fora de Escopo

Registrados para deixar claro que são omissões conscientes, não desconhecimento:

- **Multi-armazém** — `Inventory` assume depósito único.
- **Variações de produto (SKU)** — não há tamanho/cor. Quando houver, a unidade de estoque deixa de ser o produto e passa a ser a variante, e `Inventory` passa a ser chaveado por SKU.
- **Histórico de movimentação de estoque** — o agregado tem lugar óbvio para recebê-lo depois.
- **Carrinho persistido** — carrinho é rascunho sem valor fiscal; fica no cliente ou em cache com TTL. Só justificaria tabela própria para remarketing de carrinho abandonado ou sincronização entre dispositivos.
- **Event Sourcing e microserviços** — complexidade sem contrapartida nesta escala.
