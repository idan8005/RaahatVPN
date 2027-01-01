using System.Collections.Concurrent;
using RaahatVPN.Application.Abstractions;
namespace RaahatVPN.Application.Events;
public sealed class EventBus : IEventBus
{
    private readonly ConcurrentDictionary<Type,ConcurrentDictionary<long,Delegate>> _handlers = new();
    private long _nextId;
    public IDisposable Subscribe<TEvent>(Action<TEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var id = Interlocked.Increment(ref _nextId);
        _handlers.GetOrAdd(typeof(TEvent), static _ => new()).TryAdd(id,handler);
        return new Subscription(() =>
        {
            if (_handlers.TryGetValue(typeof(TEvent),out var bucket))
            {
                bucket.TryRemove(id,out _);
                if (bucket.IsEmpty) _handlers.TryRemove(typeof(TEvent),out _);
            }
        });
    }
    public void Publish<TEvent>(TEvent message)
    {
        if (!_handlers.TryGetValue(typeof(TEvent),out var bucket)) return;
        List<Exception>? errors = null;
        foreach (var callback in bucket.Values)
        {
            try { ((Action<TEvent>)callback)(message); }
            catch (Exception ex) { (errors ??= new()).Add(ex); }
        }
        if (errors is { Count: > 0 }) throw new AggregateException("One or more event handlers failed.",errors);
    }
    private sealed class Subscription(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;
        public void Dispose() => Interlocked.Exchange(ref _dispose,null)?.Invoke();
    }
}