using GitItGUI.Core;
using System.Text;
using Xunit;

namespace GitCommander.Tests;

public class ComparisonTests
{
	[Fact]
	public void ComparesTheSelectedLayerIncludingRenamedAndDeletedPaths()
	{
		using var test = new TestRepo();
		const string name = "new [東京].txt";
		string path = Path.Combine(test.Path, name);
		File.WriteAllText(Path.Combine(test.Path, "old.txt"), "context\nmore context\nold\n");
		test.Git("add", ".");
		test.Git("commit", "-m", "start");
		test.Git("mv", "old.txt", name);
		File.WriteAllText(path, "context\nmore context\nstaged\n");
		test.Git("add", ".");
		File.WriteAllText(path, "working\n");
		var repo = test.Open();
		Assert.True(repo.GetFileState(name, out var file, false));
		var staged = FileComparison.Read(repo, file, true);
		Assert.Equal("context\nmore context\nold\n", staged.LeftText);
		Assert.Equal("context\nmore context\nstaged\n", staged.RightText);
		var working = FileComparison.Read(repo, file, false);
		Assert.Equal(staged.RightText, working.LeftText);
		Assert.Equal("working\n", working.RightText);
		File.Delete(path);
		Assert.True(repo.GetFileState(name, out file, false));
		Assert.Equal("", FileComparison.Read(repo, file, false).RightText);
	}

	[Fact]
	public void NewFilesDoNotNeedHeadAndBinaryIsNotDecodedAsText()
	{
		using var test = new TestRepo();
		string path = Path.Combine(test.Path, "new");
		File.WriteAllText(path, "new");
		var repo = test.Open();
		Assert.True(repo.GetFileState("new", out var file, false));
		Assert.Equal("", FileComparison.Read(repo, file, false).LeftText);
		test.Git("add", ".");
		Assert.True(repo.GetFileState("new", out file, false));
		Assert.Equal("new", FileComparison.Read(repo, file, true).RightText);
		File.WriteAllBytes(path, [1, 0, 2]);
		Assert.Throws<NotSupportedException>(() => FileComparison.Read(repo, file, false));
		File.WriteAllBytes(path, [0xff, 0x80]);
		Assert.Throws<NotSupportedException>(() => FileComparison.Read(repo, file, false));
	}

	[Fact]
	public void FilesAreClassifiedByContentAndStayReadableWhileOpenElsewhere()
	{
		using var test = new TestRepo();
		// .unity is on the default LFS list, but scenes are usually YAML text.
		string path = Path.Combine(test.Path, "scene.unity");
		File.WriteAllText(path, "%YAML 1.1\n");
		var repo = test.Open();
		Assert.True(repo.GetFileState("scene.unity", out var file, false));

		// An editor keeps the file open for writing.
		using var editor = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
		Assert.False(Tools.IsBinaryFileData(path));
		Assert.Equal("%YAML 1.1\n", FileComparison.Read(repo, file, false).RightText);
		using (var reader = new StreamReader(Tools.OpenShared(path)))
			Assert.Equal("%YAML 1.1\n", reader.ReadToEnd());

		editor.Seek(0, SeekOrigin.End);
		editor.WriteByte(0);
		editor.Flush();
		Assert.True(Tools.IsBinaryFileData(path));
	}

	[Fact]
	public void ParsesMultipleBlocksIncludingDiff3AndPreservesSurroundingText()
	{
		const string text = "prefix\r\n<<<<<<< HEAD\r\nours\r\n||||||| base\r\nold\r\n=======\r\ntheirs\r\n>>>>>>> other\r\n" +
			"middle\n<<<<<<< HEAD\n=======\nx\n>>>>>>> other\nsuffix";
		var blocks = ConflictBlock.Parse(text, out bool incomplete);
		Assert.False(incomplete);
		Assert.Equal(2, blocks.Count);
		Assert.Equal("old\r\n", blocks[0].Base);
		Assert.Equal("", blocks[1].Yours);
		var result = text;
		foreach (var block in blocks.AsEnumerable().Reverse())
			result = result.Remove(block.Start, block.Length).Insert(block.Start, block.Yours + block.Theirs);
		Assert.Equal("prefix\r\nours\r\ntheirs\r\nmiddle\nx\nsuffix", result);
	}

	[Theory]
	[InlineData("<<<<<<< HEAD\nunclosed\n=======\n")]
	[InlineData(">>>>>>> theirs")]
	[InlineData("<<<<<<< HEAD\n>>>>>>> theirs")]
	public void IncompleteMarkersAreNotTreatedAsResolved(string text)
	{
		Assert.Empty(ConflictBlock.Parse(text, out bool incomplete));
		Assert.True(incomplete);
	}

	private static (Repository Repo, MergeDocument Document) Conflict(TestRepo test, bool deleted = false)
	{
		string path = Path.Combine(test.Path, "file");
		File.WriteAllText(path, "base\n");
		test.Git("add", ".");
		test.Git("commit", "-m", "base");
		test.Git("checkout", "-b", "other");
		if (deleted) File.Delete(path);
		else File.WriteAllText(path, "theirs\n");
		test.Git("commit", "-am", "other");
		test.Git("checkout", "main");
		File.WriteAllText(path, "ours\n");
		test.Git("commit", "-am", "ours");
		Assert.Throws<InvalidOperationException>(() => test.Git("merge", "other"));
		if (!deleted) File.WriteAllText(path, File.ReadAllText(path).ReplaceLineEndings("\r\n"), new UTF8Encoding(true));
		var repo = test.Open();
		Assert.True(repo.GetFileState("file", out var file, false));
		return (repo, new MergeDocument(repo, file));
	}

	[Fact]
	public void UsesConfiguredConflictMarkerWidthAndLeavesLiteralShorterLinesAlone()
	{
		using var test = new TestRepo();
		File.WriteAllText(Path.Combine(test.Path, ".gitattributes"), "file conflict-marker-size=10\n");
		var (_, doc) = Conflict(test);
		Assert.Equal(10, doc.MarkerSize);
		var blocks = ConflictBlock.Parse("=======\n" + doc.Text, out bool incomplete, doc.MarkerSize);
		Assert.False(incomplete);
		Assert.Equal("ours\r\n", Assert.Single(blocks).Yours);
	}

	[Fact]
	public void SaveValidatesMarkersAndStagesTheEditedTextWithOriginalBom()
	{
		using var test = new TestRepo();
		var (repo, doc) = Conflict(test);
		Assert.True(doc.CanEdit);
		Assert.Equal("ours\n", doc.Comparison.LeftText);
		Assert.Equal("theirs\n", doc.Comparison.RightText);
		Assert.Throws<InvalidOperationException>(() => doc.SaveAndStage(repo, doc.Text));
		Assert.NotEmpty(test.Git("ls-files", "-u"));
		doc.SaveAndStage(repo, "custom\r\nresult");
		var bytes = File.ReadAllBytes(Path.Combine(test.Path, "file"));
		Assert.Equal(Encoding.UTF8.GetBytes("\uFEFFcustom\r\nresult"), bytes);
		Assert.Equal(bytes, repo.ReadBlob(":0:file", 1024));
		Assert.Empty(test.Git("ls-files", "-u"));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void DoesNotOverwriteConcurrentWorkingOrIndexChanges(bool working)
	{
		using var test = new TestRepo();
		var (repo, doc) = Conflict(test);
		string path = Path.Combine(test.Path, "file");
		if (working) File.WriteAllText(path, "external edit");
		else test.Git("add", "file");
		var before = File.ReadAllBytes(path);
		Assert.Throws<IOException>(() => doc.SaveAndStage(repo, "mine"));
		Assert.Throws<IOException>(() => doc.AcceptSide(repo, true));
		Assert.Equal(before, File.ReadAllBytes(path));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void DeleteModifySupportsBothOutcomes(bool ours)
	{
		using var test = new TestRepo();
		var (repo, doc) = Conflict(test, true);
		Assert.False(doc.CanEdit);
		Assert.True(doc.Deleted(false));
		doc.AcceptSide(repo, ours);
		Assert.Equal(ours, File.Exists(Path.Combine(test.Path, "file")));
		Assert.Empty(test.Git("ls-files", "-u"));
	}
}
