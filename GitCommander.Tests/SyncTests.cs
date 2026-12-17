using GitItGUI.Core;
using System.Net;
using System.Net.Sockets;
using Xunit;

namespace GitCommander.Tests;

public class SyncTests
{
	private static (TestRepo Source, TestRepo Local) Diverged(string remoteText, string localText)
	{
		var source = new TestRepo();
		var local = new TestRepo();
		File.WriteAllText(Path.Combine(source.Path, "shared.txt"), "base\n");
		source.Git("add", "shared.txt");
		source.Git("commit", "-m", "base");
		local.Git("remote", "add", "origin", source.Path);
		local.Git("fetch", "origin");
		local.Git("checkout", "-B", "main", "--track", "origin/main");

		File.WriteAllText(Path.Combine(source.Path, remoteText == null ? "remote.txt" : "shared.txt"), remoteText ?? "remote\n");
		source.Git("add", "-A");
		source.Git("commit", "-m", "remote change");
		File.WriteAllText(Path.Combine(local.Path, localText == null ? "local.txt" : "shared.txt"), localText ?? "local\n");
		local.Git("add", "-A");
		local.Git("commit", "-m", "local change");
		return (source, local);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("true")]
	public void PullMergesDivergedBranchesWhateverTheConfiguredStrategy(string rebase)
	{
		var (source, local) = Diverged(null, null);
		using (source)
		using (local)
		{
			// Git refuses to choose between merge and rebase when nothing is configured.
			if (rebase != null) local.Git("config", "pull.rebase", rebase);
			var repo = local.Open();
			Assert.True(repo.Pull(), repo.lastError);
			Assert.Equal(3, local.Git("rev-list", "--parents", "-1", "HEAD").Split(' ').Length);
			Assert.True(File.Exists(Path.Combine(local.Path, "remote.txt")));
			Assert.Equal("main", local.Git("branch", "--show-current"));
		}
	}

	[Fact]
	public void ConflictingPullLeavesAMergeToCommitInsteadOfARebase()
	{
		var (source, local) = Diverged("theirs\n", "ours\n");
		using (source)
		using (local)
		{
			local.Git("config", "pull.rebase", "true");
			var repo = local.Open();
			Assert.False(repo.Pull());
			Assert.True(repo.ConflitedExist(out bool conflicts), repo.lastError);
			Assert.True(conflicts);
			Assert.True(File.Exists(Path.Combine(repo.gitDirectory, "MERGE_HEAD")));
			Assert.False(Directory.Exists(Path.Combine(repo.gitDirectory, "rebase-merge")));

			// The resolve workflow stages the file and commits. That must finish the pull.
			File.WriteAllText(Path.Combine(local.Path, "shared.txt"), "resolved\n");
			Assert.True(repo.Stage("shared.txt"), repo.lastError);
			Assert.True(repo.Commit("merge"), repo.lastError);
			Assert.Equal("main", local.Git("branch", "--show-current"));
			Assert.False(File.Exists(Path.Combine(repo.gitDirectory, "MERGE_HEAD")));
			Assert.Equal(source.Git("rev-parse", "HEAD"), local.Git("rev-parse", "HEAD^2"));
		}
	}

	[Fact]
	public void FailedPullQuotesGitsReasonWithoutTransferCounters()
	{
		var (source, local) = Diverged("theirs\n", null);
		using (source)
		using (local)
		{
			string path = Path.Combine(local.Path, "shared.txt");
			File.WriteAllText(path, "unsaved work\n");
			var repo = local.Open();
			var progress = new List<string>();
			repo.StdCallback += line => { lock (progress) progress.Add(line); };
			Assert.False(repo.Pull());
			Assert.Contains(progress, line => line.Contains("% ("));
			Assert.Contains("would be overwritten by merge", repo.lastError);
			Assert.Contains("shared.txt", repo.lastError);
			Assert.DoesNotContain("%", repo.lastError);
			Assert.Equal("unsaved work\n", File.ReadAllText(path));
			Assert.False(File.Exists(Path.Combine(repo.gitDirectory, "MERGE_HEAD")));
		}
	}

	[Fact]
	public void StatusCountsCommitsAgainstTheTrackingRefWithoutContactingTheRemote()
	{
		var (source, local) = Diverged(null, null);
		using (source)
		using (local)
		{
			var repo = local.Open();
			Assert.True(repo.GetFileStates(out var files, out var head, false), repo.lastError);
			Assert.Empty(files);
			Assert.Equal(new HeadStatus(local.Git("rev-parse", "HEAD"), "main", "origin/main", 1, 0), head);

			local.Git("fetch", "origin");
			Assert.True(repo.GetFileStates(out _, out head, false), repo.lastError);
			Assert.Equal((1, 1), (head.Ahead, head.Behind));

			local.Git("checkout", "--detach");
			Assert.True(repo.GetFileStates(out _, out head, false), repo.lastError);
			Assert.Equal(new HeadStatus(local.Git("rev-parse", "HEAD"), null, null, null, null), head);
		}

		using var empty = new TestRepo();
		Assert.True(empty.Open().GetFileStates(out _, out var unborn, false));
		Assert.Equal(new HeadStatus(null, "main", null, null, null), unborn);
	}

	private static string Snapshot(string directory) => string.Join('\n',
		new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories).OrderBy(file => file.FullName, StringComparer.Ordinal)
			.Select(file => $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}"));

	[Fact]
	public void RemoteProbeNeitherWritesToTheRepositoryNorWaitsForItsLocks()
	{
		var (source, local) = Diverged(null, null);
		using (source)
		using (local)
		{
			// Another Git command is in the middle of writing the index.
			string gitDirectory = Path.Combine(local.Path, ".git");
			File.WriteAllText(Path.Combine(gitDirectory, "index.lock"), "");
			string before = Snapshot(gitDirectory);
			Assert.Equal(source.Git("rev-parse", "HEAD"), RemoteProbe.ReadTip(local.Path, "origin", "main"));
			Assert.Empty(RemoteProbe.ReadTip(local.Path, "origin", "no/such/branch"));
			Assert.Equal(before, Snapshot(gitDirectory));
			Assert.NotEqual(source.Git("rev-parse", "HEAD"), local.Git("rev-parse", "origin/main"));
		}
	}

	[Fact]
	public async Task RemoteProbeStopsItsOwnProcessWhenCanceled()
	{
		using var test = new TestRepo();
		using var server = new TcpListener(IPAddress.Loopback, 0);
		server.Start();
		using var cancel = new CancellationTokenSource();
		var timeout = TimeSpan.FromSeconds(15);
		var probe = Task.Run(() => RemoteProbe.ReadTip(test.Path, $"git://{server.LocalEndpoint}/test", "main", cancel.Token));
		try
		{
			// The local test server accepts Git's connection but sends no response.
			using var client = await server.AcceptTcpClientAsync().WaitAsync(timeout);
			cancel.Cancel();
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => probe.WaitAsync(timeout));
		}
		finally
		{
			cancel.Cancel();
			server.Stop();
		}
	}

	[Theory]
	[InlineData(false, 0, 0, RemoteCheck.Current, "Up to date", true)]
	[InlineData(false, 0, 0, RemoteCheck.Checking, "Checking remote…", false)]
	[InlineData(false, 2, 1, RemoteCheck.Current, "2 ahead, 1 behind", false)]
	[InlineData(true, 0, 0, RemoteCheck.Current, "Local changes", false)]
	[InlineData(true, 0, 3, RemoteCheck.Changed, "Local changes · 3 behind · Remote has new commits", false)]
	[InlineData(false, 0, 0, RemoteCheck.Missing, "Remote branch not found", false)]
	[InlineData(false, 1, 0, RemoteCheck.Unavailable, "1 ahead · Remote unavailable", false)]
	public void HeaderDescribesLocalCountsAndTheLastRemoteAnswer(bool changes, int ahead, int behind, RemoteCheck remote,
		string expected, bool synced)
	{
		var branch = new BranchState { name = "main", isActive = true, isTracking = true };
		var head = new HeadStatus("abc", "main", "origin/main", ahead, behind);
		Assert.Equal(expected, SyncStatus.Describe(changes, branch, head, remote, out bool actual));
		Assert.Equal(synced, actual);
	}

	[Fact]
	public void BranchesWithoutAnUpstreamHaveNothingToPushOrPull()
	{
		var head = new HeadStatus("abc", "main", null, null, null);
		Assert.Equal("No upstream branch", SyncStatus.Describe(false, new BranchState { name = "main" }, head, RemoteCheck.None, out bool synced));
		Assert.True(synced);
		Assert.Equal("Local changes · Detached HEAD",
			SyncStatus.Describe(true, new BranchState { isHeadDetached = true }, head, RemoteCheck.None, out synced));
		Assert.False(synced);
		// A local upstream has counts but no server to ask.
		var local = new BranchState { name = "topic", isTracking = true };
		Assert.Equal("Up to date", SyncStatus.Describe(false, local, head with { Ahead = 0, Behind = 0 }, RemoteCheck.None, out synced));
		Assert.True(synced);
	}

	[Fact]
	public void OpeningDownloadsMissingSubmodulesWithoutRewindingExistingOnes()
	{
		using var library = new TestRepo();
		using var super = new TestRepo();
		using var target = new TestRepo();
		File.WriteAllText(Path.Combine(library.Path, "code.txt"), "one\n");
		library.Git("add", "code.txt");
		library.Git("commit", "-m", "library");
		super.Git("submodule", "add", library.Path, "lib one");
		super.Git("submodule", "add", library.Path, "lib2");
		super.Git("commit", "-m", "add libraries");

		target.Git("clone", super.Path, "copy");
		string copy = Path.Combine(target.Path, "copy");
		target.Git("-C", "copy", "submodule", "update", "--init", "--", "lib2");
		target.Git("-C", "copy/lib2", "checkout", "-b", "work");
		target.Git("-C", "copy/lib2", "-c", "user.name=Git Test", "-c", "user.email=test@example.invalid",
			"commit", "--allow-empty", "-m", "work in progress");
		string work = target.Git("-C", "copy/lib2", "rev-parse", "HEAD");

		var repo = new Repository();
		Assert.True(repo.Open(copy), repo.lastError);
		Assert.True(repo.hasSubmodules);
		Assert.Equal("lib one", Assert.Single(repo.missingSubmodules));
		var operations = new List<string>();
		repo.OperationChanged += operation => { if (operation != null) operations.Add(operation.Name); };
		Assert.True(repo.InitMissingSubmodules(), repo.lastError);
		Assert.Equal("submodule update", Assert.Single(operations));

		Assert.Equal("one", File.ReadAllText(Path.Combine(copy, "lib one", "code.txt")).Trim());
		Assert.Equal(work, target.Git("-C", "copy/lib2", "rev-parse", "HEAD"));
		Assert.Equal("work", target.Git("-C", "copy/lib2", "branch", "--show-current"));
		Assert.True(repo.GetFileStates(out var files, false), repo.lastError);
		var changed = Assert.Single(files);
		Assert.Equal("lib2", changed.filename);
		Assert.True(changed.isSubmodule);

		Assert.True(repo.Open(copy), repo.lastError);
		Assert.Empty(repo.missingSubmodules);
		Assert.True(repo.InitMissingSubmodules(), repo.lastError);
	}
}
