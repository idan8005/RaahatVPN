using System.Collections.Concurrent;
using RaahatVPN.Application.Abstractions;
namespace RaahatVPN.Application.Orchestration;
public sealed class OperationCoordinator : IOperationCoordinator
{
    private readonly ConcurrentDictionary<string,SemaphoreSlim> _gates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string,CancellationTokenSource> _active = new(StringComparer.Ordinal);
    public async Task<TResult> ExecuteAsync<TResult>(string operation,Func<CancellationToken,Task<TResult>> action,int maximumRetries=0,
        IProgress<OperationProgress>? progress=null,CancellationToken cancellationToken=default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(action);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumRetries);
        var gate=_gates.GetOrAdd(operation,static _=>new SemaphoreSlim(1,1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if(!_active.TryAdd(operation,linked)){gate.Release();throw new InvalidOperationException("Operation is already active.");}
        try
        {
            var attempts=maximumRetries+1;
            for(var attempt=1;attempt<=attempts;attempt++)
            {
                linked.Token.ThrowIfCancellationRequested();
                progress?.Report(new OperationProgress(operation,attempt,attempts,"running"));
                try{return await action(linked.Token).ConfigureAwait(false);}
                catch(Exception ex) when(attempt<attempts&&ex is not OperationCanceledException&&!linked.IsCancellationRequested)
                {
                    progress?.Report(new OperationProgress(operation,attempt,attempts,"retrying"));
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(8000,250*Math.Pow(2,attempt-1))),linked.Token).ConfigureAwait(false);
                }
            }
            throw new InvalidOperationException("Operation exhausted its retry budget.");
        }
        finally{_active.TryRemove(operation,out _);gate.Release();}
    }
    public void Cancel(string operation){if(_active.TryGetValue(operation,out var cts))try{cts.Cancel();}catch(ObjectDisposedException){}}
}