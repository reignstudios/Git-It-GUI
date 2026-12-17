using GitItGUI.Core;
using Xunit;

namespace GitCommander.Tests;

public class RepositoryWatcherTests : IDisposable
{
	private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("GitItGUI watcher ");
	private string WorkTree => Path.Combine(root.FullName, "work");
	private string GitDirectory => Path.Combine(WorkTree, ".git");

	public RepositoryWatcherTests() => Directory.CreateDirectory(WorkTree);
	public void Dispose() => root.Delete(true);

	private static void ExpectChange(RepositoryWatcher watcher) =>
		Assert.True(SpinWait.SpinUntil(() => watcher.HasChanges, TimeSpan.FromSeconds(5)));

	[Fact]
	public async Task NestedWritesCoalesceUntilResetAndLaterEditsAreDetected()
	{
		Directory.CreateDirectory(GitDirectory);
		string folder = Directory.CreateDirectory(Path.Combine(WorkTree, "src", "nested")).FullName;
		using var watcher = new RepositoryWatcher(WorkTree, GitDirectory);
		Assert.False(watcher.HasChanges);
		for (int i = 0; i < 20; i++) File.WriteAllText(Path.Combine(folder, $"{i}.txt"), "new");
		ExpectChange(watcher);
		await Task.Delay(500); // Allow duplicate filesystem notifications to drain.
		Assert.True(watcher.HasChanges);
		watcher.Reset();
		Assert.False(watcher.HasChanges);
		File.AppendAllText(Path.Combine(folder, "0.txt"), "edit");
		ExpectChange(watcher);
	}

	[Theory]
	[InlineData("package.lock", "renamed.lock")]
	[InlineData(".git/index.lock", ".git/index")]
	[InlineData(".git/index", ".git/index.lock")]
	[InlineData("removed.txt", null)]
	public void RenamesCheckBothNamesAndDeletesAreDetected(string before, string after)
	{
		Directory.CreateDirectory(GitDirectory);
		string path = Path.Combine(WorkTree, before);
		File.WriteAllText(path, "before");
		using var watcher = new RepositoryWatcher(WorkTree, GitDirectory);
		if (after == null) File.Delete(path);
		else File.Move(path, Path.Combine(WorkTree, after));
		ExpectChange(watcher);
	}

	[Fact]
	public void CoalescedDirectoryEventsDoNotMaskRealGitChanges()
	{
		string heads = Directory.CreateDirectory(Path.Combine(GitDirectory, "refs", "heads")).FullName;
		string branch = Path.Combine(heads, "main");
		string index = Path.Combine(GitDirectory, "index");
		File.WriteAllText(branch, "tip");
		File.WriteAllText(index, "index");
		using var watcher = new RepositoryWatcher(WorkTree, GitDirectory);

		// Replay both notifications from one macOS event, even on Windows and Linux.
		foreach (var change in new[] { WatcherChangeTypes.Changed, WatcherChangeTypes.Created })
		{
			Assert.False(watcher.Relevant(GitDirectory, change));
			Assert.False(watcher.Relevant(heads, change));
			Assert.False(watcher.Relevant(branch + ".lock", change));
			Assert.True(watcher.Relevant(branch, change));
			Assert.True(watcher.Relevant(index, change));
		}
		Assert.True(watcher.Relevant(branch, WatcherChangeTypes.Renamed));
		Assert.True(watcher.Relevant(heads, WatcherChangeTypes.Renamed));
		Assert.True(watcher.Relevant(GitDirectory, WatcherChangeTypes.Deleted));
	}

	[Fact]
	public async Task GitNoiseAndDirectoryTimestampsDoNotInvalidateStatus()
	{
		Directory.CreateDirectory(Path.Combine(GitDirectory, "refs", "heads"));
		using var watcher = new RepositoryWatcher(WorkTree, GitDirectory);
		foreach (string name in new[] { "index.lock", "refs/heads/main.lock", "GITGUI_MSG", "objects/ab/cd", "logs/HEAD" })
		{
			string path = Path.Combine(GitDirectory, name);
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			File.WriteAllText(path, "noise");
			File.Delete(path);
		}
		Directory.SetLastWriteTimeUtc(GitDirectory, DateTime.UtcNow.AddMinutes(-1));
		await Task.Delay(500);
		Assert.False(watcher.HasChanges);
		File.WriteAllText(Path.Combine(WorkTree, ".gitignore"), "output/");
		ExpectChange(watcher);
	}

	[Theory]
	[InlineData("worktrees/linked/index")]
	[InlineData("worktrees/linked/HEAD")]
	[InlineData("worktrees/linked/MERGE_HEAD")]
	[InlineData("refs/heads/main")]
	[InlineData("packed-refs")]
	[InlineData("info/exclude")]
	public void LinkedWorktreeObservesPrivateAndSharedMetadata(string name)
	{
		string common = Path.Combine(root.FullName, "work.git");
		string git = Directory.CreateDirectory(Path.Combine(common, "worktrees", "linked")).FullName;
		File.WriteAllText(Path.Combine(WorkTree, ".git"), $"gitdir: {git}\n");
		File.WriteAllText(Path.Combine(git, "commondir"), "../..\n");
		string path = Path.Combine(common, name);
		Directory.CreateDirectory(Path.GetDirectoryName(path));
		using var watcher = new RepositoryWatcher(WorkTree, git);
		File.WriteAllText(path, "changed");
		ExpectChange(watcher);
	}

	[Fact]
	public void WorktreeInsideBareRepositoryStillObservesOrdinaryFiles()
	{
		string git = root.CreateSubdirectory("worktrees/linked").FullName;
		File.WriteAllText(Path.Combine(git, "commondir"), "../..\n");
		using var watcher = new RepositoryWatcher(WorkTree, git);
		File.WriteAllText(Path.Combine(WorkTree, "new.txt"), "new");
		ExpectChange(watcher);
	}

	[Fact]
	public async Task DisposeStopsBothWorktreeAndExternalGitWatches()
	{
		string external = Directory.CreateDirectory(Path.Combine(root.FullName, "external")).FullName;
		using var watcher = new RepositoryWatcher(WorkTree, external);
		watcher.Dispose();
		File.WriteAllText(Path.Combine(WorkTree, "new"), "new");
		File.WriteAllText(Path.Combine(external, "HEAD"), "new");
		await Task.Delay(500);
		Assert.False(watcher.HasChanges);
	}
}
