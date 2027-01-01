using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HOAManagementCompany.Tests.Fixtures;

/// <summary>
/// Just before an advisory lock is taken: runs <see cref="Once"/> if armed, and after
/// <see cref="WaitForBoth"/> holds the first request until a second one arrives.
/// </summary>
public sealed class BeforeTakingTheLock : DbCommandInterceptor
{
    private Func<Task>? _once;
    private int _arrivals;
    private volatile TaskCompletionSource? _both;

    public Func<Task>? Once { get => Volatile.Read(ref _once); set => Volatile.Write(ref _once, value); }

    public bool BothArrived => _both is { Task.IsCompletedSuccessfully: true };

    public void WaitForBoth()
    {
        _arrivals = 0;
        _both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("pg_advisory_xact_lock"))
        {
            if (Interlocked.Exchange(ref _once, null) is { } run) await run();
            if (_both is { } both)
            {
                if (Interlocked.Increment(ref _arrivals) >= 2) both.TrySetResult();
                await both.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }
        }
        return await base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}
