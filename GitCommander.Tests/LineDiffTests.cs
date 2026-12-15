using GitItGUI.Core;
using Xunit;
using static GitItGUI.Core.LineDiff;

namespace GitCommander.Tests;

public class LineDiffTests
{
	[Fact]
	public void AlignsChangesAndPadsOnlyTheShorterSide()
	{
		var rows = Compare("a\nb\nc\nd\ne\nf\n", "x\na\nB\nd\nE\nF\nf\n");
		Assert.Equal(new[]
		{
			new Row(0, null, 1, "x\n"),
			new Row(1, "a\n", 2, "a\n"),
			new Row(2, "b\n", 3, "B\n"),
			new Row(3, "c\n", 0, null),
			new Row(4, "d\n", 4, "d\n"),
			new Row(5, "e\n", 5, "E\n"),
			new Row(0, null, 6, "F\n"),
			new Row(6, "f\n", 7, "f\n")
		}, rows);
		Assert.Equal(new[] { Change.Insert, Change.Equal, Change.Replace, Change.Delete,
			Change.Equal, Change.Replace, Change.Insert, Change.Equal }, rows.Select(r => r.Kind));
	}

	[Fact]
	public void EmptyFilesAndBlankLinesAreDistinct()
	{
		Assert.Empty(Compare("", ""));
		Assert.Equal(new Row(0, null, 1, "\n"), Assert.Single(Compare("", "\r\n")));
		Assert.Equal(new Row(1, "\n", 0, null), Assert.Single(Compare("\n", "")));
		Assert.Equal(new[] { Change.Equal, Change.Insert }, Compare("a\n", "a\n\n").Select(r => r.Kind));
	}

	[Theory]
	[InlineData("a\n", "a\r\n", Change.Equal)]
	[InlineData("a", "a\r\n", Change.Replace)]
	[InlineData("a\n", "a", Change.Replace)]
	[InlineData("a ", "a", Change.Replace)]
	[InlineData("a\rb", "ab", Change.Replace)]
	public void IgnoresOnlyCrLfVersusLf(string left, string right, Change expected)
	{
		var rows = Compare("東京\r\n\r\n" + left, "東京\n\n" + right);
		Assert.Equal(new[] { Change.Equal, Change.Equal, expected }, rows.Select(r => r.Kind));
	}

	[Fact]
	public void RepeatedLinesMatchReferenceLongestCommonSubsequence()
	{
		var random = new Random(123);
		string[] Sample() => Enumerable.Range(0, random.Next(20))
			.Select(_ => random.Next(4) + "\n").ToArray();
		for (int trial = 0; trial < 500; trial++)
		{
			var left = Sample();
			var right = Sample();
			var rows = Compare(string.Concat(left), string.Concat(right));
			var lengths = new int[left.Length + 1, right.Length + 1];
			for (int i = 0; i < left.Length; i++)
			for (int j = 0; j < right.Length; j++)
				lengths[i + 1, j + 1] = left[i] == right[j] ? 1 + lengths[i, j] :
					Math.Max(lengths[i + 1, j], lengths[i, j + 1]);

			Assert.Equal(lengths[left.Length, right.Length], rows.Count(r => r.Kind == Change.Equal));
			Assert.Equal(left, rows.Where(r => r.LeftNumber != 0).Select(r => r.Left));
			Assert.Equal(right, rows.Where(r => r.RightNumber != 0).Select(r => r.Right));
		}
	}

	[Fact]
	public void AlignsDistantEditsAcrossLargeUnchangedRegion()
	{
		string shared = string.Concat(Enumerable.Repeat("same\n", 100_000));
		var rows = Compare("removed\n" + shared, shared + "added\n");
		Assert.Equal(100_002, rows.Count);
		Assert.Equal(Change.Delete, rows[0].Kind);
		Assert.Equal(Change.Insert, rows[^1].Kind);
		Assert.Equal(100_000, rows.Count(r => r.Kind == Change.Equal));
	}

	[Fact]
	public void LargeRewriteKeepsContextAndEveryLineWithoutQuadraticStorage()
	{
		string left = "first\n" + string.Concat(Enumerable.Repeat("before\n", 50_000)) + "last";
		string right = "first\n" + string.Concat(Enumerable.Repeat("after\n", 50_001)) + "last";
		var rows = Compare(left, right);
		Assert.Equal(Change.Equal, rows[0].Kind);
		Assert.Equal(Change.Equal, rows[^1].Kind);
		Assert.Equal(50_000, rows.Count(r => r.Kind == Change.Replace));
		Assert.Equal(left, string.Concat(rows.Select(r => r.Left)));
		Assert.Equal(right, string.Concat(rows.Select(r => r.Right)));
	}

	[Fact]
	public void RejectsExcessiveLineCountsAndHonorsCancellation()
	{
		Assert.Throws<ArgumentException>(() => Compare(new string('\n', 1_000_001), ""));
		Assert.Throws<OperationCanceledException>(() => Compare("x", "y", new CancellationToken(true)));
	}
}
