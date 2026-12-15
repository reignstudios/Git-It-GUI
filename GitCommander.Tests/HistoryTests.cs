using Xunit;

namespace GitCommander.Tests;

public class HistoryTests
{
	private static void Commit(TestRepo test, string path, string content, string message)
	{
		File.WriteAllText(Path.Combine(test.Path, path), content);
		test.Git("--literal-pathspecs", "add", "--", path);
		test.Git("commit", "-m", message);
	}

	[Fact]
	public void EmptyRootAndDetachedHead()
	{
		using var test = new TestRepo();
		var repo = test.Open();
		Assert.Empty(repo.GetHistory(0, 10).Commits);
		Assert.Empty(repo.GetHistory(0, 10, "missing").Commits);
		test.Git("config", "color.ui", "always");
		test.Git("config", "user.name", "Test 東京");
		Commit(test, "-hello [1].txt", "first\n", "Subject | 東京\n\nline one\nline two");
		test.Git("tag", "v1");
		var root = Assert.Single(repo.GetHistory(0, 1).Commits);
		Assert.Empty(root.Parents);
		Assert.Equal("Test 東京", root.Author);
		Assert.Equal("test@example.invalid", root.Email);
		Assert.Equal("Subject | 東京", root.Subject);
		Assert.EndsWith("line one\nline two", root.Message);
		Assert.Contains("HEAD -> main", root.Refs);
		Assert.Contains("tag: v1", root.Refs);
		var file = Assert.Single(repo.GetHistoryFiles(root));
		Assert.Equal('A', file.Status);
		Assert.Contains("+first", repo.GetHistoryPatch(root, file));
		Assert.Throws<ArgumentException>(() => repo.GetHistoryFiles(root with { Id = "--all" }));

		test.Git("switch", "--detach");
		test.Git("commit", "--allow-empty", "-m", "unreferenced");
		var detached = repo.GetHistory(0, 2);
		Assert.False(detached.HasMore);
		Assert.Equal("unreferenced", detached.Commits[0].Subject);
		Assert.Empty(repo.GetHistoryFiles(detached.Commits[0]));
	}

	[Fact]
	public void GraphIncludesOtherRefsAndPaginatesMergesWithFirstParentDiffs()
	{
		using var test = new TestRepo();
		Commit(test, "root", "initial", "base");
		test.Git("switch", "-c", "topic");
		Commit(test, "topic", "side", "on topic");
		test.Git("switch", "main");
		Commit(test, "main", "main", "on main");
		var repo = test.Open();
		Assert.Equal(2, repo.GetHistory(0, 10, currentBranch: true).Commits.Length);
		Assert.Equal(3, repo.GetHistory(0, 10).Commits.Length);
		test.Git("merge", "--no-ff", "topic", "-m", "merge topic");
		var first = repo.GetHistory(0, 2);
		var second = repo.GetHistory(2, 2);
		Assert.True(first.HasMore);
		Assert.False(second.HasMore);
		var all = first.Commits.Concat(second.Commits).ToArray();
		Assert.Equal(4, all.Select(c => c.Id).Distinct().Count());
		Assert.Equal("merge topic", all[0].Subject);
		Assert.Equal("base", all[^1].Subject);
		Assert.Equal(new[] { test.Git("rev-parse", "HEAD^1"), test.Git("rev-parse", "HEAD^2") }, all[0].Parents);
		var file = Assert.Single(repo.GetHistoryFiles(all[0]));
		Assert.Equal("topic", file.Path);
		Assert.Contains("+side", repo.GetHistoryPatch(all[0], file));
	}

	[Fact]
	public void FollowUsesLiteralPathsAndPreservesTheNameOnEachPage()
	{
		using var test = new TestRepo();
		const string oldPath = " 東京.txt", path = "-name [1].txt";
		Commit(test, oldPath, "before\n", "root");
		test.Git("mv", "--", oldPath, path);
		test.Git("commit", "-m", "rename");
		Commit(test, "-name 1.txt", "other", "should not match");
		Commit(test, path, "after\n", "edit");
		test.Git("--literal-pathspecs", "rm", "--", path);
		test.Git("commit", "-m", "delete");
		var repo = test.Open();
		var commits = repo.GetHistory(0, 10, path).Commits;
		Assert.Equal(new[] { "delete", "edit", "rename", "root" }, commits.Select(c => c.Subject));
		Assert.Equal(oldPath, Assert.Single(repo.GetHistory(3, 1, path).Commits).FilePath);
		Assert.Equal(path, commits[2].FilePath);
		var rename = Assert.Single(repo.GetHistoryFiles(commits[2]));
		Assert.Equal(new HistoryFile('R', path, oldPath), rename);
		Assert.Contains("rename from", repo.GetHistoryPatch(commits[2], rename));
		var edit = repo.GetHistoryPatch(commits[1], Assert.Single(repo.GetHistoryFiles(commits[1])));
		Assert.Contains("-before", edit);
		Assert.Contains("+after", edit);
		Assert.Equal('D', Assert.Single(repo.GetHistoryFiles(commits[0])).Status);
	}

	[Fact]
	public void PatchIsLimitedToTheCommittedLiteralPath()
	{
		using var test = new TestRepo();
		const string path = "item[1].txt";
		File.WriteAllText(Path.Combine(test.Path, "item1.txt"), "unrelated\n");
		test.Git("add", "item1.txt");
		Commit(test, path, "committed\n", "two files");
		File.WriteAllText(Path.Combine(test.Path, path), "staged\n");
		test.Git("--literal-pathspecs", "add", "--", path);
		File.WriteAllText(Path.Combine(test.Path, path), "unstaged\n");
		File.WriteAllText(Path.Combine(test.Path, ".gitattributes"), "*.txt diff=preview\n");
		test.Git("config", "diff.preview.textconv", "missing-text-converter");
		test.Git("config", "diff.external", "missing-external-diff");

		var repo = test.Open();
		var commit = Assert.Single(repo.GetHistory(0, 5, path).Commits);
		var file = Assert.Single(repo.GetHistoryFiles(commit), f => f.Path == path);
		string patch = repo.GetHistoryPatch(commit, file);
		Assert.Contains("+committed", patch);
		Assert.DoesNotContain("unrelated", patch);
		Assert.DoesNotContain("staged", patch);
	}

	[Fact]
	public void PatchPreviewHandlesBinaryAndLargeContent()
	{
		using var test = new TestRepo();
		Commit(test, "binary", "a\0b", "binary");
		Commit(test, "large", new string('x', 2 * 1024 * 1024), "large");
		var repo = test.Open();
		var commits = repo.GetHistory(0, 10).Commits;
		string Patch(HistoryCommit c) => repo.GetHistoryPatch(c, Assert.Single(repo.GetHistoryFiles(c)));
		Assert.Contains("Binary files", Patch(commits[1]));
		Assert.EndsWith("limited to 1 MiB.", Patch(commits[0]));
	}
}
