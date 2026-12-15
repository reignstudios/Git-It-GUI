using GitItGUI.Core;
using System.Text;
using Xunit;

namespace GitCommander.Tests;

public class PartialStageTests
{
	private const string Name = "-some [東京].txt";

	private static Repository Prepare(TestRepo test, string head, string working, string index = null)
	{
		string path = Path.Combine(test.Path, Name);
		File.WriteAllText(path, head);
		test.Git("add", ".");
		test.Git("commit", "-m", "initial");
		if (index != null)
		{
			File.WriteAllText(path, index);
			test.Git("add", ".");
		}
		File.WriteAllText(path, working);
		return test.Open();
	}

	private static PartialStage Open(Repository repo, bool staged = false)
	{
		Assert.True(repo.GetFileState(Name, out var file, false));
		return new(repo, file, staged, FileComparison.Read(repo, file, staged));
	}

	private static void AssertIndex(Repository repo, string text) =>
		Assert.Equal(Encoding.UTF8.GetBytes(text), repo.ReadBlob(":0:" + Name, 1024));

	[Fact]
	public void RepeatedLineAndHunkActionsPreserveOtherEditsInBothLayers()
	{
		using var test = new TestRepo();
		const string head = "head\na\nb\nc\nd\n";
		const string index = "staged\na\nb\nc\nd\n";
		const string working = "staged\nA\nB\nc\nD\n";
		var repo = Prepare(test, head, working, index);
		var stage = Open(repo);
		stage.Apply(repo, 2, false);
		AssertIndex(repo, "staged\na\nB\nc\nd\n");
		stage.Apply(repo, 1, true);
		AssertIndex(repo, "staged\nA\nB\nc\nd\n");
		var unstage = Open(repo, true);
		unstage.Apply(repo, 2, false);
		AssertIndex(repo, "staged\nA\nb\nc\nd\n");
		unstage.Apply(repo, 1, true);
		AssertIndex(repo, head);
		Assert.Equal(working, File.ReadAllText(Path.Combine(test.Path, Name)));
	}

	[Fact]
	public void StagesContiguousInsertionsAndSingleDeletionsWithoutLosingBomOrTerminators()
	{
		using var test = new TestRepo();
		const string head = "\uFEFFone\r\ntwo\nthree\r\nfour\nfive";
		const string working = "\uFEFFone\r\nα\r\nβ\ntwo\nfive";
		var repo = Prepare(test, head, working);
		var stage = Open(repo);
		stage.Apply(repo, 2, true);
		AssertIndex(repo, "\uFEFFone\r\nα\r\nβ\ntwo\nthree\r\nfour\nfive");
		stage.Apply(repo, 4, false);
		AssertIndex(repo, "\uFEFFone\r\nα\r\nβ\ntwo\nfour\nfive");
		var unstage = Open(repo, true);
		unstage.Apply(repo, 2, true);
		AssertIndex(repo, "\uFEFFone\r\ntwo\nfour\nfive");
		unstage.Apply(repo, 2, false);
		AssertIndex(repo, head);
		Assert.Equal(Encoding.UTF8.GetBytes(working), File.ReadAllBytes(Path.Combine(test.Path, Name)));
	}

	[Theory]
	[InlineData("", "one\ntwo\n", "two\n")]
	[InlineData("one\ntwo\n", "", "one\n")]
	public void StageAndUnstageLinesAcrossAnEmptyTrackedFile(string head, string working, string partial)
	{
		using var test = new TestRepo();
		var repo = Prepare(test, head, working);
		var stage = Open(repo);
		stage.Apply(repo, 1, false);
		AssertIndex(repo, partial);
		stage.Apply(repo, 0, false);
		AssertIndex(repo, working);
		Open(repo, true).Apply(repo, 0, true);
		AssertIndex(repo, head);
	}

	[Theory]
	[InlineData("one", "one\ntwo", 1)]
	[InlineData("one\ntwo", "one", 0)]
	public void NeverJoinsUnterminatedLines(string head, string working, int line)
	{
		using var test = new TestRepo();
		var repo = Prepare(test, head, working);
		var stage = Open(repo);
		Assert.Throws<InvalidOperationException>(() => stage.Apply(repo, line, false));
		AssertIndex(repo, head);
		stage.Apply(repo, line, true);
		AssertIndex(repo, working);
	}

	[Fact]
	public void HonorsGitLineEndingConversionAndKeepsExecutableBit()
	{
		using var test = new TestRepo();
		test.Git("config", "core.autocrlf", "true");
		var repo = Prepare(test, "a\r\nb\r\n", "A\r\nB\r\n");
		test.Git("update-index", "--chmod=+x", "--", Name);
		// update-index --chmod also picks up the working content.
		File.WriteAllText(Path.Combine(test.Path, Name), "first\r\nsecond\r\n");
		Open(repo).Apply(repo, 0, false);
		AssertIndex(repo, "first\nB\n");
		Assert.StartsWith("100755 ", test.Git("ls-files", "--stage"));
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	[InlineData(true, true)]
	public void RejectsStaleIndexOrWorkingTree(bool staged, bool changedIndex)
	{
		using var test = new TestRepo();
		var repo = Prepare(test, "head\n", "working\n", "staged\n");
		var session = Open(repo, staged);
		File.WriteAllText(Path.Combine(test.Path, Name), "external\n");
		if (changedIndex)
		{
			test.Git("add", ".");
			File.WriteAllText(Path.Combine(test.Path, Name), "working\n");
		}
		Assert.Throws<IOException>(() => session.Apply(repo, 0, true));
		AssertIndex(repo, changedIndex ? "external\n" : "staged\n");
	}

	[Fact]
	public void AutoConversionDoesNotRenormalizeExistingCrlfIndex()
	{
		using var test = new TestRepo();
		var repo = Prepare(test, "a\r\nb\r\n", "A\r\nB\r\n");
		test.Git("config", "core.autocrlf", "true");
		Open(repo).Apply(repo, 1, false);
		AssertIndex(repo, "a\r\nB\r\n");
	}

	[Fact]
	public void GitRejectsAnIndexChangeBetweenValidationAndApply()
	{
		using var test = new TestRepo();
		var repo = Prepare(test, "a\nb\n", "A\nB\n");
		var session = Open(repo);
		repo.RunExeDebugLineCallback += line =>
		{
			if (!line.Contains("git apply ")) return;
			File.WriteAllText(Path.Combine(test.Path, Name), "external\n");
			test.Git("add", ".");
		};
		Assert.Throws<IOException>(() => session.Apply(repo, 0, false));
		AssertIndex(repo, "external\n");
	}

	[Fact]
	public void RejectsChangedHeadWhenUnstaging()
	{
		using var test = new TestRepo();
		var repo = Prepare(test, "base\n", "working\n", "staged\n");
		var session = Open(repo, true);
		test.Git("commit", "-m", "concurrent commit");
		Assert.Throws<IOException>(() => session.Apply(repo, 0, false));
		AssertIndex(repo, "staged\n");
	}

	[Fact]
	public void RejectsStaleComparisonUntrackedFilesAndCustomFilters()
	{
		using var test = new TestRepo();
		var repo = Prepare(test, "head\n", "working\n");
		Assert.True(repo.GetFileState(Name, out var file, false));
		var pair = FileComparison.Read(repo, file, false);
		File.WriteAllText(Path.Combine(test.Path, Name), "changed\n");
		Assert.Throws<IOException>(() => new PartialStage(repo, file, false, pair));
		File.WriteAllText(Path.Combine(test.Path, ".gitattributes"), "*.txt filter=custom\n");
		Assert.Throws<NotSupportedException>(() => Open(repo));
		Assert.True(repo.GetFileState(".gitattributes", out var untracked, false));
		Assert.Throws<NotSupportedException>(() => new PartialStage(repo, untracked, false,
			FileComparison.Read(repo, untracked, false)));
		AssertIndex(repo, "head\n");
	}
}
