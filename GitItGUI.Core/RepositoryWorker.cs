using System;
using System.Collections.Concurrent;
using System.Threading;

namespace GitItGUI.Core;

// Git operations share repository state, so execute them in submission order.
public sealed class RepositoryWorker : IDisposable
{
	private readonly BlockingCollection<Action> queue = new();
	private readonly Thread thread;
	public event Action<Exception> Failed;

	internal RepositoryWorker()
	{
		thread = new Thread(Run) { IsBackground = true, Name = "Git repository" };
		thread.Start();
	}

	public void InvokeAsync(Action operation) => queue.Add(operation);

	private void Run()
	{
		foreach (var operation in queue.GetConsumingEnumerable())
		{
			try { operation(); }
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
