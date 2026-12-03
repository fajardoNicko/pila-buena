<p align="center"><img src="src/PilaBuena/wwwroot/img/logo.svg" alt="Pila Buena logo" width="96" height="96" /></p>

# Pila Buena

*Fair line, full table.*

Pila Buena is the Noche Buena ordering system of **Handaan Suite**. Stock of Christmas Ham, Queso de Bola, Spaghetti and the rest is limited and many customers want the same item, so **every product has its own waiting line**. The first customer in a line gets the item first. Each line is a hand-written, node-based FIFO queue (`OrderQueue`) that really decides who is served; SQLite keeps every queue entry so the lines survive a restart.

## Features per frame

| Frame | What you see | What you can do |
|---|---|---|
| **A. Cashier / Customer** (`/`) | Customer name, contact number, address, product rows with price, quantity and subtotal, live total sale, Peek panel with the next customer for every product | Add/remove product rows, adjust quantities, save the order. The system generates the T.N. (`TN-261203-0001`) and shows “You are #N in line for X” per product |
| **B. N.B. Items** (`/queues`) | One card per product line: waiting T.N.s in order with their positions, number waiting, stock, gold **Last stock!** ribbon or cranberry **Stock out** ribbon, “Waiting for restock” note | **Serve next** (dequeue the front order if stock allows), **Peek** (next customer without removing). Enqueue and auto-serve happen on save and restock |
| **C. On Process / Done** (`/tracker`) | Two chronological columns with T.N., customer, products, serving progress (e.g. 2/3 served) and claim status | **Claim** a Done order, print the **claim slip** (`/tracker/{tn}/slip`), **Cancel** an On Process order, search history by T.N., name or contact |
| Position lookup (`/track`) | “You are #3 in line for Christmas Ham” by T.N. | Customer-facing lookup |
| **D. Admin** (`/admin`, login) | Dashboard cards (sales today, On Process, Done, low stock / stock out), all products with remaining inventory and indicators, view-only order statuses, total sales, stock log | Restock (auto-serves the line), add a product, filter inventory and orders |

## The data structure in brief

`OrderQueue` (`src/PilaBuena/Structures/OrderQueue.cs`) is a singly linked list of `QueueNode`s with `front` and `rear` references and a `count`. `QueueBoard` keeps **one `OrderQueue` per product id** (`Dictionary<int, OrderQueue>`); the dictionary is only the index of lines, the lines themselves are hand-written. `Queue<T>` and `LinkedList<T>` are never used.

```csharp
public void Enqueue(QueueTicket ticket)
{
    var node = new QueueNode(ticket);
    if (_rear == null) { _front = node; _rear = node; }
    else { _rear.Next = node; _rear = node; }
    _count++;
}

public QueueTicket Dequeue()
{
    if (_front == null) throw new InvalidOperationException("The line is empty. Walang nakapila.");
    var node = _front;
    _front = node.Next;
    if (_front == null) _rear = null;
    _count--;
    return node.Ticket;
}
```

Operations: `Enqueue`, `Dequeue`, `Peek`, `IsEmpty`, `Count`, plus `PositionOf(orderId)` for “You are #N in line” and `Remove(orderId)` (relinks around the node at the head, middle or tail) for cancellations. `PilaService` serves orders only by calling `Dequeue` on the product’s queue. See [docs/DATA_STRUCTURE.md](docs/DATA_STRUCTURE.md).

## Tech stack

C# / .NET 8, ASP.NET Core MVC with Razor views, plain CSS and JavaScript (shared Handaan design tokens in `wwwroot/css/handaan.css`, app styles in `wwwroot/css/pila.css`), SQLite via `Microsoft.Data.Sqlite`, `BCrypt.Net-Next` for admin passwords, Lucide icons, xUnit tests.

## How to run

```bash
dotnet run --project src/PilaBuena
```

Open <http://localhost:5101>. The database is created and seeded on first run.

- **Admin:** `/admin` — username `admin`, password `Handaan@2026` (change via `Admin:Username` / `Admin:DefaultPassword` in `appsettings.json` before the first run).
- **Database:** `src/PilaBuena/App_Data/pila_buena.db` (override with `Database:Path` or the `Database__Path` environment variable).
- **Seed:** eight Noche Buena products shared with Bodega Buena — Spaghetti ₱120, Christmas Ham ₱850, Queso de Bola ₱400, Fruit Salad ₱180, Leche Flan ₱200, Lechon Belly ₱1,200, Embutido ₱250, Bibingka ₱150 — with small stocks (3 to 10) so lines form quickly.

## Tests

```bash
dotnet test
```

31 xUnit tests: queue operations and edge cases, FIFO serving, independent lines, one order in several lines, stock depletion, waiting at stock-out, restock auto-serve, the Done rule, cancellation from every line, and queue restoration after a restart (a new service instance over the same database file). Results in [docs/TESTING.md](docs/TESTING.md).

## Project structure

```
PilaBuena.sln
src/PilaBuena/
  Structures/   OrderQueue (nodes), QueueBoard (one queue per product)
  Domain/       Product, Order, OrderItem, QueueTicket, statuses
  Data/         PilaDb (schema, connection, helpers), Seed
  Services/     PilaService (serving, restock, cancel, claim, rebuild from SQLite), AdminAuth
  Controllers/  Cashier, Queues, Tracker, Admin, Error
  Views/        Razor views per frame + shared layout
  wwwroot/      handaan.css, pila.css, site.js, logo
tests/PilaBuena.Tests/  OrderQueueTests, PersistenceTests, AdminAuthTests
docs/           DATA_STRUCTURE.md, ERD.md, TESTING.md, screenshots/
```

## Assumptions

1. **Strict FIFO per product.** A line is served from the front while stock ≥ the front order’s quantity for that product. If the front order needs more than what is left, it waits and nobody behind it skips ahead (the card shows “Waiting for restock”).
2. **Orders are never refused for low stock.** When a product is out, new orders still join its line and wait; the cashier sees Last stock / Stock out notes on each row and in the Peek panel.
3. **Saving enqueues and auto-serves.** Saving an order enqueues it into the line of every product it contains and immediately serves those lines. A restock adds stock and auto-serves waiting orders until stock runs out again. “Serve next” is a manual one-ticket serve that explains why it cannot serve when the front order is waiting.
4. **Done and Claimed.** An order moves from On Process to Done automatically only when every one of its items has been served. Done becomes Claimed only through the Claim action (the “claim boxes” on the slip).
5. **Cancellation.** Only On Process orders can be cancelled. The order is removed from every line it is still waiting in (remove-from-middle), stock **is returned for items that were already served** to it (they were set aside but never released), nothing is returned for unserved items, and the affected lines are served again so the next customers move up.
6. **Sales are counted when the order is saved** (the cashier collects payment at the counter). Cancelled orders are excluded from all sales totals. “Sales today” uses the order date.
7. **Prices are server-side.** The live total on the cashier screen is display-only; the server recomputes the total from product prices. Duplicate rows for the same product are merged.
8. **Transaction numbers** are `TN-yyMMdd-NNNN`, numbered per day.
9. **One transaction per change.** Queue entries, order items, stock, stock log and order status change in one SQLite transaction; the in-memory queues are mutated only after commit (and rebuilt from SQLite if applying the change ever fails). On startup each product queue is rebuilt from `queue_entries` where `served_at` and `cancelled_at` are null, ordered by `queued_at`, then entry id.
10. **“N.B. Items”** is read as “Noche Buena Items”. The unclear “?” box from the sketch is treated as “other products” — admins can add new products, each getting its own line.
11. Admin orders are **view-only**; claiming and cancelling happen at the tracker counter, which is open to cashier staff (no separate cashier login was specified).
12. Contact numbers are stored as digits only and one customer record is kept per contact number (name and address are updated on the next order).

## Screenshots

| | |
|---|---|
| ![Cashier](docs/screenshots/01-cashier.png) Cashier / Customer | ![Saved order](docs/screenshots/02-order-saved.png) Saved order with positions |
| ![N.B. Items](docs/screenshots/03-nb-items-queues.png) N.B. Items lines with Peek | ![Tracker](docs/screenshots/04-on-process-done.png) On Process / Done |
| ![Position](docs/screenshots/05-position-in-line.png) “You are #N in line” | ![Claim slip](docs/screenshots/06-claim-slip.png) Claim slip |
| ![Admin login](docs/screenshots/07-admin-login.png) Admin sign in | ![Admin dashboard](docs/screenshots/08-admin-dashboard.png) Admin dashboard |
| ![Admin inventory](docs/screenshots/09-admin-inventory.png) Inventory & restock | |

Part of **Handaan Suite** — Pila Buena, Fiestack, Kadena Fiesta and Bodega Buena.
