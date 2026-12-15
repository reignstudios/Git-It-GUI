using GitCommander;
using System;
using System.IO;
using System.Text;

namespace GitItGUI.Core;

// A comparison is a snapshot, not permission to apply its line numbers to
// whatever happens to be in the index when the user clicks.
public sealed class PartialStage
{
	private readonly string directory, path, source;
	private readonly bool staged, bom;
	private readonly byte[] working;
	private string indexId;
	public FileComparison Comparison { get; private set; }

	private static IOException Stale() => new("The file, index or HEAD changed. Reopen the comparison.");

	public PartialStage(Repository repo, FileState file, bool staged, FileComparison pair)
	{
		if (file.isSubmodule || file.isLFS || file.originalFilename != null ||
			(file.state & ~(FileStates.ModifiedInWorkdir | FileStates.ModifiedInIndex)) != 0 ||
			!file.HasState(staged ? FileStates.ModifiedInIndex : FileStates.ModifiedInWorkdir))
			throw new NotSupportedException("Partial staging is only available for modified, tracked text files.");

		this.staged = staged;
		Comparison = pair;
		directory = repo.gitDirectory;
		path = file.filename;
		indexId = repo.PartialIndexId(path);
		byte[] index = repo.ReadBlob(indexId, FileComparison.MaxBytes);
		working = FileComparison.ReadWorking(repo, path);
		byte[] other = staged ? repo.ReadBlob("HEAD:" + path, FileComparison.MaxBytes) : working;
		if (FileComparison.Decode(index) != (staged ? pair.RightText : pair.LeftText) ||
			FileComparison.Decode(other) != (staged ? pair.LeftText : pair.RightText))
			throw Stale();
		bom = index.AsSpan().StartsWith(Encoding.UTF8.Preamble);
		if (bom != other.AsSpan().StartsWith(Encoding.UTF8.Preamble))
			throw new NotSupportedException("Partial staging is unavailable when the UTF-8 byte order mark changes.");
		source = staged ? pair.LeftText : repo.PartialStageSource(path, pair.RightText, pair.LeftText);
	}

	public void Apply(Repository repo, int line, bool wholeHunk)
	{
		string index = staged ? Comparison.RightText : Comparison.LeftText;
		string updated = Select(index, line, wholeHunk);
		if (directory != repo.gitDirectory || !working.AsSpan().SequenceEqual(FileComparison.ReadWorking(repo, path)))
			throw Stale();
		if (staged)
		{
			byte[] head = repo.ReadBlob("HEAD:" + path, FileComparison.MaxBytes);
			if (bom != head.AsSpan().StartsWith(Encoding.UTF8.Preamble) || FileComparison.Decode(head) != source)
				throw Stale();
		}
		else if (repo.PartialStageSource(path, Comparison.RightText, index) != source) throw Stale();

		indexId = repo.ApplyPartialIndex(path, indexId, bom ? "\uFEFF" + updated : updated);
		Comparison = staged ? Comparison with { RightText = updated } : Comparison with { LeftText = updated };
	}

	private string Select(string index, int line, bool wholeHunk)
	{
		// Use exactly the viewer's alignment, including its pairing of
		// replacements and its fallback for large rewrites.
		var rows = LineDiff.Compare(Comparison.LeftText, Comparison.RightText);
		if ((uint)line >= rows.Count || rows[line].Kind == LineDiff.Change.Equal)
			throw new ArgumentException("Select a changed line.");
		int start = line, end = line + 1;
		if (wholeHunk)
		{
			while (start > 0 && rows[start - 1].Kind != LineDiff.Change.Equal) --start;
			while (end < rows.Count && rows[end].Kind != LineDiff.Change.Equal) ++end;
		}

		// LineDiff normalizes CRLF. Splice original spans instead, retaining
		// exact terminators on both changed and untouched lines.
		int target = 0, donor = 0;
		int firstTarget = 0, firstDonor = 0;
		for (int i = 0; i < end; ++i)
		{
			if (i == start) (firstTarget, firstDonor) = (target, donor);
			var row = rows[i];
			if ((staged ? row.Right : row.Left) != null) target = Next(index, target);
			if ((staged ? row.Left : row.Right) != null) donor = Next(source, donor);
		}
		if ((firstTarget > 0 && index[firstTarget - 1] != '\n' && donor > firstDonor) ||
			(donor > firstDonor && source[donor - 1] != '\n' && target < index.Length))
			throw new InvalidOperationException("This line depends on the final newline. Select the whole hunk.");
		return string.Concat(index.AsSpan(0, firstTarget), source.AsSpan(firstDonor, donor - firstDonor), index.AsSpan(target));

		static int Next(string text, int start)
		{
			int lf = text.IndexOf('\n', start);
			return lf < 0 ? text.Length : lf + 1;
		}
	}
}
