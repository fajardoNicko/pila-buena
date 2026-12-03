# Pila Buena — the queue (FIFO)

## 1. Why a queue

A Noche Buena counter has limited stock and many customers wanting the same Christmas Ham. Fairness means **first in, first out**: whoever ordered first is served first. Each product gets its own line, so a shortage of ham never blocks people waiting only for spaghetti.

## 2. Layout

Each line is an `OrderQueue` — a singly linked list of nodes with a `front` (served next), a `rear` (newest) and a `count`. Every node holds one `QueueTicket`: the queue entry id from SQLite, the product id, the order id, the T.N. and the quantity wanted.

```
Christmas Ham line (OrderQueue, productId = 2, count = 3)

 front                                              rear
   |                                                  |
   v                                                  v
 +-------------------+    +-------------------+    +-------------------+
 | TN-261203-0004 x2 | -> | TN-261203-0005 x1 | -> | TN-261203-0007 x1 | -> null
 +-------------------+    +-------------------+    +-------------------+
   position #1              position #2              position #3
```

All lines live in a `QueueBoard`, which keeps one `OrderQueue` per product id:

```
QueueBoard
  1 Spaghetti      -> OrderQueue (empty)
  2 Christmas Ham  -> OrderQueue  [0004] -> [0005] -> [0007]
  3 Queso de Bola  -> OrderQueue  [0007]
  6 Lechon Belly   -> OrderQueue  [0004] -> [0006]
```

Order `TN-261203-0004` is in **two** lines at once (Ham and Lechon). It becomes Done only when it has been served in both.

`QueueBoard` uses a `Dictionary<int, OrderQueue>` only as the index from product id to its line. The lines themselves are the hand-written `OrderQueue`; `Queue<T>`, `LinkedList<T>` and `Stack<T>` are not used anywhere.

## 3. Operations

| Operation | What it does in Pila Buena | Complexity | Implemented in |
|---|---|---|---|
| `Enqueue(ticket)` | Add an order to the back of a product line (on save) | O(n)* | `Structures/OrderQueue.cs` → `OrderQueue.Enqueue` |
| `Dequeue()` | Serve the front order and remove it from the line | O(1) | `OrderQueue.Dequeue` |
| `Peek()` / `TryPeek()` | Next customer without removing (Peek panel, Peek button) | O(1) | `OrderQueue.Peek`, `OrderQueue.TryPeek` |
| `IsEmpty()` | Nobody waiting (“Walang nakapila”) | O(1) | `OrderQueue.IsEmpty` |
| `Count` | How many are waiting | O(1) | `OrderQueue.Count` |
| `PositionOf(orderId)` | “You are #3 in line” (1-based, 0 = not in line) | O(n) | `OrderQueue.PositionOf` |
| `Remove(orderId)` | Cancel: unlink a node from the head, middle or tail | O(n) | `OrderQueue.Remove` |
| `ToArray()` | Walk front→rear to display the waiting T.N.s | O(n) | `OrderQueue.ToArray` |
| `For(productId)` | Get (or create) the line of a product | O(1) | `Structures/QueueBoard.cs` → `QueueBoard.For` |
| `EnqueueOrder(tickets)` | Put one order in the line of every product it contains | O(k·n) | `QueueBoard.EnqueueOrder` |
| `RemoveOrderEverywhere(orderId)` | Cancel: remove from every line | O(total waiting) | `QueueBoard.RemoveOrderEverywhere` |

\* Linking the new node at the rear is O(1); `Enqueue` additionally scans the line once to refuse the same order twice in one product line.

### Remove from the middle (cancellation)

```
before:  front -> [A] -> [B] -> [C] <- rear        Remove(B)
walk with "previous": previous = A, node = B
A.Next = B.Next      => front -> [A] -> [C] <- rear
if node was rear     => rear = previous
if node was front    => front = node.Next
count--
```

## 4. How the queue drives serving

`Services/PilaService.cs` is the only place that changes the lines.

1. **Plan** (`PlanServing`): for each affected product, walk the line from the front. While stock ≥ the front ticket’s quantity, that ticket will be served and the stock goes down. At the first ticket that needs more than what is left, stop — strict FIFO, nobody behind it jumps the line. Orders whose every item would now be served are marked to become Done.
2. **Write** (`WritePlan`) inside one SQLite transaction: set `queue_entries.served_at`, `order_items.served = 1`, subtract `products.stock_qty` (guarded with `stock_qty >= qty`), add a `stock_log` row, set `orders.status = 'Done'` where complete.
3. **Commit**, then **apply** (`ApplyPlan`): call `Dequeue()` on each product line exactly as many times as planned (checking the dequeued entry id matches the plan), update stock, mark items served and orders Done. If applying ever fails, the whole state is rebuilt from SQLite (`Load`).

Triggers:

| Action | Queue effect |
|---|---|
| Save order (`PlaceOrder`) | Insert order, items and one `queue_entries` row per product; enqueue into each line; serve those lines |
| Serve next (`ServeNext`) | Dequeue at most one ticket if the front fits the stock, otherwise explain “Waiting for restock” |
| Restock (`Restock`) | Add stock, then serve the line until the stock runs out again |
| Cancel (`Cancel`) | Mark waiting entries cancelled, return stock of items already served, `RemoveOrderEverywhere`, then re-serve the affected lines |
| Claim (`Claim`) | Done → Claimed (no queue change) |

## 5. Interaction with SQLite

- **Load at start** (`PilaService.Load`): products, orders and items are read, then every waiting entry
  `SELECT … FROM queue_entries WHERE served_at IS NULL AND cancelled_at IS NULL ORDER BY queued_at, entry_id`
  is enqueued into its product line. Same SQL order ⇒ identical line order after a restart (tested by `Restart_rebuilds_every_product_queue_in_identical_order`).
- **Write-through on change**: every change is written to SQLite first in one transaction; the in-memory queues change only after a successful commit, so the queue, stock and order status can never disagree.
- `PRAGMA foreign_keys = ON` on every connection, parameterized SQL only, `UNIQUE (product_id, order_id)` on `queue_entries`.

## 6. Walkthrough

Christmas Ham starts with **4** in stock.

1. Maria orders Ham ×2 → enqueued `[0001]`, served at once (stock 2). Her other items are also in stock → **Done**.
2. Andres orders Ham ×2 → `[0003]` served (stock 0). Ham now shows **Stock out**.
3. Gabriela orders Ham ×2 and Lechon ×2 → Ham line `[0004]`, she is **#1** and waits (stock 0). Lechon has 1 left, she needs 2 → also waits there.
4. Juan orders Ham ×1 → Ham line `[0004] -> [0005]`, Juan is **#2**.
5. Admin restocks Ham +2 → plan: front `0004` needs 2, stock 2 → serve (stock 0); next `0005` needs 1, stock 0 → stop. Gabriela is still **On Process** (1 of 2 served, Lechon waiting). Juan becomes #1.
6. Gabriela cancels → removed from the Lechon line, the 2 Ham she received go back to stock (stock 2), and the Ham line is re-served: Juan (`0005`) gets 1 ham and his order becomes **Done**.
7. Restart the app → each line is rebuilt from `queue_entries` in the same order.
