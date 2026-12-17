using GitItGUI.Core;
using System.Text;
using Xunit;

namespace GitCommander.Tests;

public class StatusTests
{
	[Theory]
	[InlineData("UU", FileConflictTypes.Changes)]
	[InlineData("DD", FileConflictTypes.DeletedByBoth)]
	[InlineData("AA", FileConflictTypes.AddedByBoth)]
	[InlineData("AU", FileConflictTypes.AddedByUs)]
	[InlineData("UA", FileConflictTypes.AddedByThem)]
	[InlineData("UD", FileConflictTypes.DeletedByThem)]
	[InlineData("DU", FileConflictTypes.DeletedByUs)]
	public void UnmergedPathsAreNeverShownAsStaged(string code, FileConflictTypes expected)
	{
		const string name = " odd:name -> other\npart\t\"x\" ";
		var state = Assert.Single(Repository.ParseStatus($"u {code} N... 1 2 3 4 a b c {name}\0"));
		Assert.Equal(name, state.filename);
		Assert.Equal(expected, state.conflictType);
		Assert.True(state.IsUnstaged());
		Assert.False(state.IsStaged());
	}

	[Fact]
	public void CopiesAndSubmodulesKeepTheirOwnFields()
	{
		var files = Repository.ParseStatus("2 C. N... 1 2 3 a b C100 target\0? old\nname\0" +
			"1 .M S.MU 1 2 3 a b sub dir\0? manual (modified content)\0");
		Assert.Equal(3, files.Length);
		Assert.Equal("? old\nname", files[0].originalFilename);
		Assert.True(files[0].HasState(FileStates.Copied));
		Assert.True(files[0].IsStaged());
		Assert.True(files[1].isSubmodule);
		Assert.False(files[2].isSubmodule);
		Assert.Equal("manual (modified content)", files[2].filename);
	}

	[Fact]
	public void BranchHeadersAreNotFilesAndUnknownOnesAreIgnored()
	{
		var files = Repository.ParseStatus("# branch.oid abc\0# branch.head topic/one\0# branch.upstream origin/topic/one\0" +
			"# branch.ab +12 -3\0# stash 2\0? # branch.ab +9 -9\0", out var head);
		Assert.Equal("# branch.ab +9 -9", Assert.Single(files).filename);
		Assert.Equal(new HeadStatus("abc", "topic/one", "origin/topic/one", 12, 3), head);

		Assert.Empty(Repository.ParseStatus("# branch.oid (initial)\0# branch.head (detached)\0", out head));
		Assert.Equal(new HeadStatus(null, null, null, null, null), head);
		Assert.Throws<FormatException>(() => Repository.ParseStatus("# branch.ab 1 2\0"));
	}

	[Theory]
	[InlineData("2 R. N... 1 2 3 a b R100 target\0")]
	[InlineData("1 .M truncated\0")]
	[InlineData("? truncated")]
	[InlineData("u XX N... 1 2 3 4 a b c path\0")]
	public void MalformedStatusFailsInsteadOfReturningACleanTree(string data)
	{
		Assert.Throws<FormatException>(() => Repository.ParseStatus(data));
	}

	[Fact]
	public void LiteralPathsAndMultilineMessageSurviveRoundTrip()
	{
		using var test = new TestRepo();
		test.Git("config", "core.quotepath", "true");
		test.Git("config", "color.ui", "always");
		var repo = test.Open();
		const string path = "  café 東京 (draft) [x].txt";
		string[] names = [path, "-A", "HEAD", "other.txt"];
		foreach (string name in names) File.WriteAllText(Path.Combine(test.Path, name), "first\n");
		Assert.True(repo.GetFileStates(out var files, false), repo.lastError);
		Assert.Equal(names.Order(), files.Select(file => file.filename).Order());
		Assert.True(repo.Stage("-A"), repo.lastError);
		Assert.Equal("-A", test.Git("ls-files"));
		Assert.True(repo.Stage(path), repo.lastError);
		const string message = "Quoted \"text\" and 東京\n\nTwo lines ending in a backslash\\";
		Assert.True(repo.Commit(message), repo.lastError);
		Assert.Equal(message, test.Git("log", "-1", "--format=%B"));
		Assert.Equal("true", test.Git("config", "--local", "--get", "core.quotepath"));
		Assert.True(repo.Stage("HEAD"), repo.lastError);
		Assert.True(repo.Unstage("HEAD"), repo.lastError);
		Assert.True(repo.GetFileState("HEAD", out var state, false));
		Assert.True(state.isUntracked);
	}

	[Fact]
	public void RenameWithFurtherEditsCanBeUnstagedCompletely()
	{
		using var test = new TestRepo();
		var repo = test.Open();
		const string before = "before (old).txt", after = "after (new).txt";
		File.WriteAllText(Path.Combine(test.Path, before), "one\n");
		test.Git("add", before);
		test.Git("commit", "-m", "initial");
		test.Git("mv", before, after);
		File.AppendAllText(Path.Combine(test.Path, after), "two\n");
		Assert.True(repo.GetFileState(after, out var state, false), repo.lastError);
		Assert.Equal(before, state.originalFilename);
		Assert.Equal(FileStates.RenamedInIndex | FileStates.ModifiedInWorkdir, state.state);
		Assert.True(repo.Unstage(after, state.originalFilename), repo.lastError);
		Assert.Empty(test.Git("diff", "--cached", "--name-only"));
	}

	[Fact]
	public void PartiallyStagedChangesUseSeparateDiffsAndKeepTheIndexOnRevert()
	{
		using var test = new TestRepo();
		var repo = test.Open();
		const string file = "notes.txt";
		string path = Path.Combine(test.Path, file);
		File.WriteAllText(path, "base\n");
		test.Git("add", file);
		test.Git("commit", "-m", "initial");
		File.WriteAllText(path, "index\n");
		Assert.True(repo.Stage(file));
		File.WriteAllText(path, "worktree @@ -1 +1 @@\n");
		Assert.True(repo.GetFileState(file, out var state, false));
		Assert.True(state.IsStaged() && state.IsUnstaged());
		Assert.True(repo.GetDiff(file, out var staged, true));
		Assert.True(repo.GetDiff(file, out var unstaged, false));
		Assert.Contains("+index", staged);
		Assert.DoesNotContain("worktree", staged);
		Assert.Contains("+worktree @@ -1 +1 @@", RepoManager.FormatDiff(unstaged));
		Assert.True(repo.RevertFile(file));
		Assert.Equal("index", File.ReadAllText(path).Trim());
		Assert.Equal("index", test.Git("show", ":notes.txt"));
	}

	[Fact]
	public void InitialCommitDoesNotIncludeAlreadyStagedFiles()
	{
		using var test = new TestRepo();
		var repo = test.Open();
		File.WriteAllText(Path.Combine(test.Path, ".gitignore"), "");
		File.WriteAllText(Path.Combine(test.Path, "staged.txt"), "keep staged");
		test.Git("add", "-A");
		Assert.True(repo.Commit("initial", ".gitignore"), repo.lastError);
		Assert.Equal(".gitignore", test.Git("ls-tree", "--name-only", "HEAD"));
		Assert.Equal("staged.txt", test.Git("diff", "--cached", "--name-only"));
	}

	[Fact]
	public void LineEndingWarningsDoNotEnterCommandOutput()
	{
		using var test = new TestRepo();
		test.Git("config", "core.autocrlf", "true");
		test.Git("config", "core.safecrlf", "warn");
		File.WriteAllText(Path.Combine(test.Path, "lines.txt"), "one\ntwo\n");
		var repo = test.Open();
		Assert.True(repo.Stage("lines.txt"), repo.lastError);
		Assert.Empty(repo.lastResult);
		Assert.Empty(repo.lastError);
	}

	[Fact]
	public void IntentToAddIsNotAnUntrackedCleanupCandidate()
	{
		using var test = new TestRepo();
		File.WriteAllText(Path.Combine(test.Path, "intent.txt"), "new");
		test.Git("add", "-N", "intent.txt");
		Assert.True(test.Open().GetFileState("intent.txt", out var state, false));
		Assert.True(state.IsUnstaged());
		Assert.False(state.isUntracked);
	}

	[Fact]
	public void StagedDeletionAndRecreatedFileHaveBothStates()
	{
		using var test = new TestRepo();
		var repo = test.Open();
		File.WriteAllText(Path.Combine(test.Path, "file"), "old");
		test.Git("add", "file");
		test.Git("commit", "-m", "initial");
		test.Git("rm", "--cached", "file");
		Assert.True(repo.GetFileStates(out var states, false), repo.lastError);
		var file = Assert.Single(states);
		Assert.True(file.IsStaged());
		Assert.True(file.IsUnstaged());
		Assert.True(file.isUntracked);
	}

	[Fact]
	public void LfsPointersRequireACompleteObjectIdAndSize()
	{
		var pointer = $"version https://git-lfs.github.com/spec/v1\noid sha256:{new string('a', 64)}\nsize 120\n";
		Assert.True(GitItGUI.Core.Tools.IsGitLFSPtr(pointer));
		Assert.True(GitItGUI.Core.Tools.IsGitLFSPtr(pointer.ReplaceLineEndings("\r\n")));
		Assert.False(GitItGUI.Core.Tools.IsGitLFSPtr("example: " + pointer));
		Assert.False(GitItGUI.Core.Tools.IsGitLFSPtr(pointer.Replace("120", "not-a-number")));
	}

	[Fact]
	public void LfsUsesAttributesInsteadOfGuessingByExtension()
	{
		using var test = new TestRepo();
		var repo = test.Open();
		File.WriteAllText(Path.Combine(test.Path, ".gitattributes"), "*.bin filter=lfs\nsmall.bin -filter\n");
		File.WriteAllText(Path.Combine(test.Path, "large file.bin"), "data");
		File.WriteAllText(Path.Combine(test.Path, "small.bin"), "data");
		Assert.True(repo.GetFileStates(out var states, true), repo.lastError);
		Assert.Equal("large file.bin", Assert.Single(states, s => s.isLFS).filename);
	}

	[Fact]
	public void MergeConflictExitAndPendingCommitAreDetectedFromIndex()
	{
		using var test = new TestRepo();
		var repo = test.Open();
		test.Git("commit", "--allow-empty", "-m", "initial");
		string file = Path.Combine(test.Path, "both.txt");
		test.Git("checkout", "-b", "other");
		File.WriteAllText(file, "theirs\n");
		test.Git("add", "both.txt");
		test.Git("commit", "-m", "other change");
		test.Git("checkout", "main");
		File.WriteAllText(file, "ours\n");
		test.Git("add", "both.txt");
		test.Git("commit", "-m", "main change");
		Assert.False(repo.MergeBranchIntoActive("other"));
		Assert.NotEmpty(repo.lastError);
		Assert.True(repo.GetFileState("both.txt", out var state, false));
		Assert.Equal(FileConflictTypes.AddedByBoth, state.conflictType);
		Assert.True(repo.CompletedMergeCommitPending(out var pending));
		Assert.False(pending);
		using var data = new MemoryStream();
		Assert.True(repo.SaveConflictedFile("both.txt", FileConflictSources.Theirs, data), repo.lastError);
		Assert.Equal("theirs\n", Encoding.UTF8.GetString(data.ToArray()));
		Assert.True(repo.CheckoutConflictedFile("both.txt", FileConflictSources.Ours));
		Assert.True(repo.Stage("both.txt"));
		Assert.True(repo.CompletedMergeCommitPending(out pending));
		Assert.True(pending);
	}

	[Fact]
	public void CloneUsesAnExplicitFolderAndCanOpenFromASubfolder()
	{
		using var source = new TestRepo();
		using var target = new TestRepo();
		source.Git("commit", "--allow-empty", "-m", "initial");
		var repo = new Repository();
		Assert.True(repo.Clone(source.Path, target.Path, out var folder), repo.lastError);
		Assert.Equal(Path.GetFileName(source.Path), folder);
		string root = Path.Combine(target.Path, folder);
		var subfolder = Directory.CreateDirectory(Path.Combine(root, "nested"));
		Assert.True(repo.Open(subfolder.FullName), repo.lastError);
		// Git resolves symlinked ancestors such as /var -> /private/var on macOS.
		string parent = Path.GetFullPath(target.Git("rev-parse", "--show-toplevel"));
		Assert.Equal(Path.Combine(parent, folder), repo.repoPath);
		Assert.False(repo.Clone(source.Path, target.Path, out _));
		Assert.NotEmpty(repo.lastError);
	}

	[Theory]
	[InlineData("git version 2.50.1.windows.1", "git-lfs/3.8.1 (GitHub; windows amd64; go 9.0.0)", UpdateCheckResult.Success)]
	[InlineData("git version 2.41.0 (Apple Git-150)", "git-lfs/3.0.0", UpdateCheckResult.Success)]
	[InlineData("git version 2.10.1", "git-lfs/3.0.0", UpdateCheckResult.BadVersionError)]
	[InlineData("git version x", "git-lfs/3.0.0", UpdateCheckResult.GitVersionCheckError)]
	[InlineData("git version 2.50.1", "git-lfs/..", UpdateCheckResult.GitLFSVersionCheckError)]
	public void VersionChecksIgnoreVendorAndGoVersions(string git, string lfs, UpdateCheckResult expected)
	{
		Assert.Equal(expected, AppManager.CheckVersions(git, lfs));
	}
}
