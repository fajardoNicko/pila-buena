using PilaBuena.Domain;

namespace PilaBuena.Structures;

public sealed class QueueNode
{
    public QueueTicket Ticket { get; }
    public QueueNode? Next { get; internal set; }

    public QueueNode(QueueTicket ticket) => Ticket = ticket;
}

public sealed class OrderQueue
{
    private QueueNode? _front;
    private QueueNode? _rear;
    private int _count;

    public OrderQueue(int productId) => ProductId = productId;

    public int ProductId { get; }
    public int Count => _count;
    public QueueNode? Front => _front;
    public QueueNode? Rear => _rear;

    public bool IsEmpty() => _front == null;

    public void Enqueue(QueueTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        if (ticket.ProductId != ProductId)
            throw new ArgumentException($"Ticket for product {ticket.ProductId} cannot join the line of product {ProductId}.");
        if (PositionOf(ticket.OrderId) > 0)
            throw new InvalidOperationException($"{ticket.TransactionNo} is already in this line.");

        var node = new QueueNode(ticket);
        if (_rear == null)
        {
            _front = node;
            _rear = node;
        }
        else
        {
            _rear.Next = node;
            _rear = node;
        }
        _count++;
    }

    public QueueTicket Dequeue()
    {
        if (_front == null) throw new InvalidOperationException("The line is empty. Walang nakapila.");
        var node = _front;
        _front = node.Next;
        if (_front == null) _rear = null;
        node.Next = null;
        _count--;
        return node.Ticket;
    }

    public QueueTicket Peek()
    {
        if (_front == null) throw new InvalidOperationException("The line is empty. Walang nakapila.");
        return _front.Ticket;
    }

    public QueueTicket? TryPeek() => _front?.Ticket;

    public int PositionOf(int orderId)
    {
        int position = 1;
        for (var node = _front; node != null; node = node.Next, position++)
            if (node.Ticket.OrderId == orderId) return position;
        return 0;
    }

    public QueueTicket? Find(int orderId)
    {
        for (var node = _front; node != null; node = node.Next)
            if (node.Ticket.OrderId == orderId) return node.Ticket;
        return null;
    }

    public bool Remove(int orderId)
    {
        QueueNode? previous = null;
        for (var node = _front; node != null; previous = node, node = node.Next)
        {
            if (node.Ticket.OrderId != orderId) continue;
            if (previous == null) _front = node.Next;
            else previous.Next = node.Next;
            if (node == _rear) _rear = previous;
            node.Next = null;
            _count--;
            return true;
        }
        return false;
    }

    public QueueTicket[] ToArray()
    {
        var result = new QueueTicket[_count];
        int i = 0;
        for (var node = _front; node != null; node = node.Next) result[i++] = node.Ticket;
        return result;
    }

    public void Clear()
    {
        var node = _front;
        while (node != null)
        {
            var next = node.Next;
            node.Next = null;
            node = next;
        }
        _front = null;
        _rear = null;
        _count = 0;
    }
}
