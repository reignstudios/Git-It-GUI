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
