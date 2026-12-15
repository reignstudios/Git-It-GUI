using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace GitItGUI.Core;

// Git operations share repository state, so execute them in submission order.
public sealed class RepositoryWorker : IDisposable
{
	private readonly BlockingCollection<Action> queue = new();
	private readonly Thread thread;
	public event Action<Exception> Failed;
	internal event Action Starting;

	internal RepositoryWorker()
	{
		thread = new Thread(Run) { IsBackground = true, Name = "Git repository" };
		thread.Start();
	}

	public void InvokeAsync(Action operation) => queue.Add(operation);

	public Task RunAsync(Action operation) => RunAsync(() => { operation(); return true; });

	public Task<T> RunAsync<T>(Func<T> operation)
	{
		var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		InvokeAsync(() =>
		{
			try { completion.SetResult(operation()); }
			catch (Exception ex) { completion.SetException(ex); }
		});
		return completion.Task;
	}

	private void Run()
	{
		foreach (var operation in queue.GetConsumingEnumerable())
		{
			try
			{
				Starting?.Invoke();
				operation();
			}
			catch (Exception ex)
			{
				DebugLog.LogError(ex);
				Failed?.Invoke(ex);
			}
		}
	}

	public void Dispose()
	{
		queue.CompleteAdding();
		thread.Join();
		queue.Dispose();
	}
}
