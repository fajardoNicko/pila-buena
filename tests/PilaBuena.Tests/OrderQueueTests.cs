using PilaBuena.Domain;
using PilaBuena.Structures;

namespace PilaBuena.Tests;

public class OrderQueueTests
{
    private const int Ham = 2;
    private const int Spaghetti = 1;
    private const int Queso = 3;

    private static QueueTicket T(int orderId, int productId = Ham, int qty = 1) => new()
    {
        EntryId = orderId * 10 + productId, ProductId = productId, OrderId = orderId,
        TransactionNo = $"TN-261203-{orderId:0000}", Qty = qty, QueuedAt = new DateTime(2026, 12, 3, 9, 0, 0).AddMinutes(orderId),
    };

    private static int[] Ids(OrderQueue q) => q.ToArray().Select(t => t.OrderId).ToArray();

    [Fact]
    public void New_queue_is_empty()
    {
        var q = new OrderQueue(Ham);
        Assert.True(q.IsEmpty());
        Assert.Equal(0, q.Count);
        Assert.Null(q.TryPeek());
        Assert.Null(q.Front);
        Assert.Null(q.Rear);
        Assert.Throws<InvalidOperationException>(() => q.Peek());
        Assert.Throws<InvalidOperationException>(() => q.Dequeue());
    }

    [Fact]
    public void Enqueue_multiple_orders_counts_and_links_front_to_rear()
    {
        var q = new OrderQueue(Ham);
        for (int i = 1; i <= 5; i++) q.Enqueue(T(i));
        Assert.False(q.IsEmpty());
        Assert.Equal(5, q.Count);
        Assert.Equal(1, q.Front!.Ticket.OrderId);
        Assert.Equal(5, q.Rear!.Ticket.OrderId);
        Assert.Null(q.Rear.Next);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, Ids(q));
    }

    [Fact]
    public void Dequeue_follows_first_in_first_out()
    {
        var q = new OrderQueue(Ham);
        q.Enqueue(T(7)); q.Enqueue(T(3)); q.Enqueue(T(9));
        Assert.Equal(7, q.Dequeue().OrderId);
        Assert.Equal(3, q.Dequeue().OrderId);
        q.Enqueue(T(1));
        Assert.Equal(9, q.Dequeue().OrderId);
        Assert.Equal(1, q.Dequeue().OrderId);
        Assert.True(q.IsEmpty());
        Assert.Null(q.Front);
        Assert.Null(q.Rear);
        Assert.Equal(0, q.Count);
    }

    [Fact]
    public void Peek_shows_front_without_removing()
    {
        var q = new OrderQueue(Ham);
        q.Enqueue(T(4)); q.Enqueue(T(5));
        Assert.Equal(4, q.Peek().OrderId);
        Assert.Equal(4, q.Peek().OrderId);
        Assert.Equal(2, q.Count);
    }

    [Fact]
    public void Queue_rejects_wrong_product_and_duplicate_order()
    {
        var q = new OrderQueue(Ham);
        q.Enqueue(T(1));
        Assert.Throws<ArgumentException>(() => q.Enqueue(T(2, Spaghetti)));
        Assert.Throws<InvalidOperationException>(() => q.Enqueue(T(1)));
        Assert.Throws<ArgumentNullException>(() => q.Enqueue(null!));
        Assert.Equal(1, q.Count);
    }

    [Fact]
    public void PositionOf_reports_one_based_place_in_line()
    {
        var q = new OrderQueue(Ham);
        q.Enqueue(T(10)); q.Enqueue(T(11)); q.Enqueue(T(12));
        Assert.Equal(1, q.PositionOf(10));
        Assert.Equal(3, q.PositionOf(12));
        Assert.Equal(0, q.PositionOf(99));
        q.Dequeue();
        Assert.Equal(2, q.PositionOf(12));
        Assert.Equal(11, q.Find(11)!.OrderId);
        Assert.Null(q.Find(10));
    }

    [Fact]
    public void Remove_from_head_relinks_front()
    {
        var q = new OrderQueue(Ham);
        q.Enqueue(T(1)); q.Enqueue(T(2)); q.Enqueue(T(3));
        Assert.True(q.Remove(1));
        Assert.Equal(new[] { 2, 3 }, Ids(q));
        Assert.Equal(2, q.Front!.Ticket.OrderId);
        Assert.Equal(3, q.Rear!.Ticket.OrderId);
        Assert.Equal(2, q.Count);
    }

    [Fact]
    public void Remove_from_middle_links_neighbours()
    {
        var q = new OrderQueue(Ham);
        q.Enqueue(T(1)); q.Enqueue(T(2)); q.Enqueue(T(3));
        Assert.True(q.Remove(2));
        Assert.Equal(new[] { 1, 3 }, Ids(q));
        Assert.Same(q.Rear, q.Front!.Next);
        Assert.Equal(2, q.PositionOf(3));
    }

    [Fact]
    public void Remove_from_tail_moves_rear_back_and_enqueue_still_works()
    {
        var q = new OrderQueue(Ham);
        q.Enqueue(T(1)); q.Enqueue(T(2)); q.Enqueue(T(3));
        Assert.True(q.Remove(3));
        Assert.Equal(2, q.Rear!.Ticket.OrderId);
        Assert.Null(q.Rear.Next);
        q.Enqueue(T(4));
        Assert.Equal(new[] { 1, 2, 4 }, Ids(q));
    }

    [Fact]
    public void Remove_only_node_and_missing_node()
    {
        var q = new OrderQueue(Ham);
        q.Enqueue(T(1));
        Assert.False(q.Remove(5));
        Assert.True(q.Remove(1));
        Assert.True(q.IsEmpty());
        Assert.Null(q.Rear);
        Assert.False(q.Remove(1));
        q.Enqueue(T(2));
        Assert.Equal(2, q.Peek().OrderId);
    }

    [Fact]
    public void Clear_empties_the_line()
    {
        var q = new OrderQueue(Ham);
        q.Enqueue(T(1)); q.Enqueue(T(2));
        q.Clear();
        Assert.True(q.IsEmpty());
        Assert.Empty(q.ToArray());
    }

    [Fact]
    public void Board_keeps_an_independent_queue_per_product()
    {
        var board = new QueueBoard();
        board.For(Ham).Enqueue(T(1, Ham));
        board.For(Ham).Enqueue(T(2, Ham));
        board.For(Spaghetti).Enqueue(T(3, Spaghetti));
        Assert.Equal(2, board.QueueCount);
        Assert.Same(board.For(Ham), board.For(Ham));
        Assert.Equal(1, board.For(Ham).Dequeue().OrderId);
        Assert.Equal(3, board.For(Spaghetti).Peek().OrderId);
        Assert.Equal(1, board.For(Spaghetti).Count);
        Assert.Equal(1, board.For(Ham).Count);
        Assert.True(board.For(Queso).IsEmpty());
    }

    [Fact]
    public void One_order_can_wait_in_several_queues_and_be_removed_from_all()
    {
        var board = new QueueBoard();
        board.EnqueueOrder(new[] { T(1, Ham), T(1, Spaghetti) });
        board.EnqueueOrder(new[] { T(2, Spaghetti), T(2, Ham), T(2, Queso) });
        board.EnqueueOrder(new[] { T(3, Ham) });

        var positions = board.PositionsOf(2).OrderBy(p => p.ProductId).ToArray();
        Assert.Equal(new[] { (Spaghetti, 2), (Ham, 2), (Queso, 1) }, positions);
        Assert.Equal(6, board.TotalWaiting);

        var affected = board.RemoveOrderEverywhere(2).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { Spaghetti, Ham, Queso }, affected);
        Assert.Empty(board.PositionsOf(2));
        Assert.Equal(new[] { 1, 3 }, Ids(board.For(Ham)));
        Assert.Equal(new[] { 1 }, Ids(board.For(Spaghetti)));
        Assert.True(board.For(Queso).IsEmpty());
        Assert.Empty(board.RemoveOrderEverywhere(2));
    }
}
