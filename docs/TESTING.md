# Pila Buena — testing results (2026-12-03)

## Automated tests (`dotnet test`)

**31 passed, 0 failed.**

### OrderQueueTests (13) — the hand-written queue
- New_queue_is_empty
- Enqueue_multiple_orders_counts_and_links_front_to_rear
- Dequeue_follows_first_in_first_out
- Peek_shows_front_without_removing
- Queue_rejects_wrong_product_and_duplicate_order
- PositionOf_reports_one_based_place_in_line
- Remove_from_head_relinks_front
- Remove_from_middle_links_neighbours
- Remove_from_tail_moves_rear_back_and_enqueue_still_works
- Remove_only_node_and_missing_node
- Clear_empties_the_line
- Board_keeps_an_independent_queue_per_product
- One_order_can_wait_in_several_queues_and_be_removed_from_all

### PersistenceTests (16) — service + SQLite (temp database; “restart” = new `PilaService` over the same file)
- Seed_creates_eight_products_with_small_stock_and_empty_lines
- Saving_an_order_generates_tn_computes_total_and_serves_when_stock_allows
- Duplicate_rows_are_merged_and_client_prices_are_ignored
- Strict_fifo_front_waits_at_stock_out_and_nobody_behind_jumps_the_line
- Stock_depletes_to_zero_and_later_orders_wait_instead_of_being_refused
- Restock_auto_serves_waiting_orders_in_fifo_until_stock_runs_out_again
- Independent_queues_a_blocked_product_does_not_hold_other_lines
- Order_in_several_queues_is_done_only_after_every_item_is_served
- Cancelling_removes_the_order_from_every_queue_and_returns_served_stock
- Cancelling_a_blocked_front_order_lets_the_next_in_line_be_served
- Claim_moves_done_orders_to_claimed_only
- Restart_rebuilds_every_product_queue_in_identical_order
- Serve_next_on_an_empty_line_explains_itself
- Invalid_orders_are_rejected_without_touching_queues_or_stock
- Transaction_numbers_restart_each_day_and_search_finds_tn_name_and_contact
- Add_product_creates_a_new_empty_line_and_stats_count_sales_at_save

### AdminAuthTests (2)
- Admin_password_is_stored_as_bcrypt_hash_and_verifies
- Ensure_created_is_idempotent_and_keeps_one_admin_and_seed

## HTTP smoke test (real app on port 5101, fresh database)

Python scripts drove the running app over HTTP with cookies and antiforgery tokens. All passed:

1. **Cashier/queues/tracker** — `PILA CASHIER/QUEUE/TRACKER SMOKE OK`
   - Validation errors for empty name, short contact, no products.
   - Order 1 (Ham ×3, Spaghetti ×2) served at once, Done; server total ₱2,790.00 although bogus client prices were posted.
   - Orders 2–4 queue for Ham: “You are #1 / #2 / #3 in line for Christmas Ham”; order 3 waits behind order 2 even though one ham is left (strict FIFO).
   - N.B. Items shows positions, Last stock / Stock out ribbons, “Waiting for restock”; Peek; Serve next refused while the front waits; Serve next on an empty line.
   - Tracker columns in arrival order with 1/2 and 2/2 progress; position page by T.N. (case-insensitive); unknown T.N. → 404 empty state; slip refused while On Process.
   - Claim slip → Claim → Claimed; second claim refused.
   - Cancel order 2 → removed from every line, order 3 auto-served and Done, order 4 moves to #1.
   - Search by name, contact digits and T.N.; POST without antiforgery token → 400; unknown page → 404.
2. **Restart #1** (same database, app restarted) — `PILA RESTART SMOKE OK after tracker`: Ham line rebuilt with order 4 at #1, cancelled and claimed statuses kept.
3. **Admin** — `PILA ADMIN SMOKE OK`
   - Anonymous admin POST redirected to login; wrong password rejected (401); login works.
   - Dashboard: sales today ₱8,090 (cancelled order excluded), inventory with indicators.
   - Inventory filter “Stock out”; restock Ham +3 auto-served order 4 and moved it to Done; invalid restock quantity rejected.
   - Duplicate product rejected; new product “Buko Pandan” gets its own line; an order waits in it and a restock serves it.
   - View-only orders list with status filter and search; stock log shows Restock, Served and Returned rows; sign out.
4. **Restart #2** — `PILA RESTART SMOKE OK after admin`: all lines empty as expected, new product and Done status persisted.

## Visual checks

Screenshots in `docs/screenshots/` were captured with headless Edge from a demo database (six orders with lines forming on Christmas Ham and Lechon Belly). Admin pages were captured from the signed-in HTML. The customer position page was also checked at 360 px width.
