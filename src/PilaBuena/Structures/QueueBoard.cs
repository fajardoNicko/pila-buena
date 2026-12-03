using PilaBuena.Domain;

namespace PilaBuena.Structures;

public sealed class QueueBoard
{
    private readonly Dictionary<int, OrderQueue> _queues = new();

    public int QueueCount => _queues.Count;

    public OrderQueue For(int productId)
    {
        if (!_queues.TryGetValue(productId, out var queue))
        {
            queue = new OrderQueue(productId);
            _queues[productId] = queue;
        }
        return queue;
    }

    public bool Has(int productId) => _queues.ContainsKey(productId);

    public void EnqueueOrder(IEnumerable<QueueTicket> tickets)
    {
        foreach (var t in tickets) For(t.ProductId).Enqueue(t);
    }

    public int[] RemoveOrderEverywhere(int orderId)
    {
        var affected = new List<int>();
        foreach (var (productId, queue) in _queues)
            if (queue.Remove(orderId)) affected.Add(productId);
        return affected.ToArray();
    }

    public (int ProductId, int Position)[] PositionsOf(int orderId)
    {
        var result = new List<(int, int)>();
        foreach (var (productId, queue) in _queues)
        {
            int p = queue.PositionOf(orderId);
            if (p > 0) result.Add((productId, p));
        }
        return result.ToArray();
    }

    public int TotalWaiting
    {
        get { int n = 0; foreach (var q in _queues.Values) n += q.Count; return n; }
    }

    public void Clear()
    {
        foreach (var q in _queues.Values) q.Clear();
        _queues.Clear();
    }
}
