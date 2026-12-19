using System.Diagnostics;

namespace OasisManager.Infrastructure;

internal static class Tasks
{
    public static async Task WithTimeout(Task task, int seconds, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        var delay = Task.Delay(TimeSpan.FromSeconds(seconds), timeout.Token);
        if (await Task.WhenAny(task, delay).ConfigureAwait(false) != task)
            throw new TimeoutException("The Bridge did not respond in time.");
        timeout.Cancel();
        await task.ConfigureAwait(false);
    }

    public static async Task<T> WithTimeout<T>(Task<T> task, int seconds, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        var delay = Task.Delay(TimeSpan.FromSeconds(seconds), timeout.Token);
        if (await Task.WhenAny(task, delay).ConfigureAwait(false) != task)
            throw new TimeoutException("The Bridge did not respond in time.");
        timeout.Cancel();
        return await task.ConfigureAwait(false);
    }
}
