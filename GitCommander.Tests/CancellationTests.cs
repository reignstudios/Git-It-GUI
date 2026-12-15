using System.Net;
using System.Net.Sockets;
using Xunit;

namespace GitCommander.Tests;

public class CancellationTests
{
	[Fact]
	public async Task StoppingABlockedFetchDoesNotCancelTheNextCommand()
	{
		using var test = new TestRepo();
		using var server = new TcpListener(IPAddress.Loopback, 0);
		server.Start();
		test.Git("remote", "add", "origin", $"git://{server.LocalEndpoint}/test");
		var repo = test.Open();
		string canceled = null;
		var started = new TaskCompletionSource<Repository.GitOperation>(TaskCreationOptions.RunContinuationsAsynchronously);
		repo.OperationChanged += operation => { if (operation != null) started.TrySetResult(operation); };
		repo.OperationCanceled += name => canceled = name;
		var timeout = TimeSpan.FromSeconds(15);
		var fetch = Task.Run(() => repo.Fetch());
		try
		{
			// The local test server accepts Git's connection but sends no response.
			using var client = await server.AcceptTcpClientAsync().WaitAsync(timeout);
			var operation = await started.Task.WaitAsync(timeout);
			Assert.Equal("fetch", operation.Name);
			await operation.CancelAsync().WaitAsync(timeout);
			Assert.False(await fetch.WaitAsync(timeout));
			Assert.Null(repo.CurrentOperation);
			Assert.Equal("fetch", canceled);
			Assert.Contains("canceled", repo.lastError);
			await operation.CancelAsync();
			Assert.True(repo.GetFileStates(out var files, false), repo.lastError);
			Assert.Empty(files);
			Assert.Null(repo.CurrentOperation);
		}
		finally
		{
			server.Stop();
			if (repo.CurrentOperation is { } operation) await operation.CancelAsync();
		}
	}

	[Fact]
	public void LocalIndexWritesNeverOfferForcedCancellation()
	{
		using var test = new TestRepo();
		File.WriteAllText(Path.Combine(test.Path, "file"), "content");
		var repo = test.Open();
		var operations = new List<Repository.GitOperation>();
		repo.OperationChanged += operations.Add;
		Assert.True(repo.Stage("file"), repo.lastError);
		Assert.Empty(operations);
	}
}
