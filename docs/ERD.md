# Pila Buena — database (pila_buena.db)

```mermaid
erDiagram
    customers ||--o{ orders : places
    orders ||--|{ order_items : contains
    products ||--o{ order_items : "ordered as"
    products ||--o{ queue_entries : "has a line of"
    orders ||--o{ queue_entries : "waits in"
    products ||--o{ stock_log : "stock moves"
    orders |o--o{ stock_log : "caused by"

    customers {
        INTEGER customer_id PK
        TEXT name
        TEXT contact_no UK
        TEXT address
        TEXT created_at
        TEXT updated_at
    }
    products {
        INTEGER product_id PK
        TEXT name UK
        REAL price
        INTEGER stock_qty
        INTEGER low_stock_level
        TEXT icon
        TEXT created_at
        TEXT updated_at
    }
    orders {
        INTEGER order_id PK
        TEXT transaction_no UK
        INTEGER customer_id FK
        TEXT customer_name
        TEXT contact_no
        TEXT address
        REAL total_sale
        TEXT status
        TEXT order_date
        TEXT done_at
        TEXT claimed_at
        TEXT cancelled_at
        TEXT created_at
        TEXT updated_at
    }
    order_items {
        INTEGER order_item_id PK
        INTEGER order_id FK
        INTEGER product_id FK
        TEXT product_name
        INTEGER qty
        REAL unit_price
        INTEGER served
        TEXT served_at
        TEXT created_at
        TEXT updated_at
    }
    queue_entries {
        INTEGER entry_id PK
        INTEGER product_id FK
        INTEGER order_id FK
        INTEGER qty
        TEXT queued_at
        TEXT served_at
        TEXT cancelled_at
        TEXT created_at
        TEXT updated_at
    }
    stock_log {
        INTEGER log_id PK
        INTEGER product_id FK
        INTEGER order_id FK
        INTEGER change_qty
        TEXT reason
        TEXT logged_at
        TEXT created_at
        TEXT updated_at
    }
    admins {
        INTEGER admin_id PK
        TEXT username UK
        TEXT password_hash
        TEXT created_at
        TEXT updated_at
    }
```

## Tables

| Table | Purpose | Notes |
|---|---|---|
| `customers` | Who ordered | One row per contact number (digits only); name and address updated on the next order |
| `products` | Noche Buena items and remaining stock | `stock_qty >= 0` check; `low_stock_level` drives the “Last stock!” ribbon; seeded with 8 products |
| `orders` | One row per order | `transaction_no` like `TN-261203-0001`; `status` ∈ On Process, Done, Claimed, Cancelled; customer name/contact/address are snapshotted; `done_at`, `claimed_at`, `cancelled_at` timestamps |
| `order_items` | The product rows of each order | `UNIQUE (order_id, product_id)`; `unit_price` copied at save; `served` 0/1 with `served_at` |
| `queue_entries` | Persisted product lines | One row per (product, order); waiting = `served_at IS NULL AND cancelled_at IS NULL`; reloaded into the `OrderQueue`s ordered by `queued_at, entry_id`; index `ix_queue_waiting` |
| `stock_log` | History of stock movements | Opening stock, Restock (+), Served — T.N. (−), Returned — T.N. cancelled (+) |
| `admins` | Admin login | BCrypt `password_hash` (work factor 11), seeded from configuration |

All dates are ISO text `yyyy-MM-dd HH:mm:ss`. Every connection runs `PRAGMA foreign_keys = ON`. Indexes: `ix_orders_customer`, `ix_orders_status_date`, `ix_order_items_product`, `ix_queue_waiting`, `ix_queue_order`, `ix_stock_log_product`.
