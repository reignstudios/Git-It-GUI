using GitCommander;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GitItGUI.Core;

public sealed record ConflictBlock(int Start, int Length, string Yours, string Theirs, string Base)
{
	// Keep offsets into the original text: accepting a block must not rewrite other
	// lines, Git's automatic merges, line endings, or the final newline.
	public static List<ConflictBlock> Parse(string text, out bool incomplete, int width = 7)
	{
		List<ConflictBlock> blocks = [];
		int start = -1, ours = -1, ancestor = -1, theirs = -1, middle = -1, separator = -1;
		incomplete = false;
		for (int pos = 0; pos < text.Length;)
		{
			int lineStart = pos;
			int end = text.IndexOf('\n', pos);
			pos = end < 0 ? text.Length : end + 1;
			var line = text.AsSpan(lineStart, pos - lineStart).TrimEnd("\r\n");
			if (line.Length < width || line[0] is not ('<' or '|' or '=' or '>')) continue;
			int count = 1;
			while (count < line.Length && line[count] == line[0]) ++count;
			if (count != width || (count < line.Length && line[count] != ' ')) continue;
			if (line[0] == '<')
			{
				if (start >= 0) incomplete = true;
				start = lineStart;
				ours = pos;
				ancestor = theirs = -1;
			}
			else if (start >= 0 && line[0] == '|' && ancestor < 0 && theirs < 0)
			{
				middle = lineStart;
				ancestor = pos;
			}
			else if (start >= 0 && line[0] == '=' && count == line.Length && theirs < 0)
			{
				separator = lineStart;
				theirs = pos;
			}
			else if (start >= 0 && line[0] == '>' && theirs >= 0)
			{
				blocks.Add(new(start, pos - start, text[ours..(ancestor < 0 ? separator : middle)],
					text[theirs..lineStart], ancestor < 0 ? null : text[ancestor..separator]));
				start = -1;
			}
			else if (line[0] != '=' || count == line.Length) incomplete = true;
		}
		incomplete |= start >= 0;
		return blocks;
	}
}

public sealed class MergeDocument
{
	private readonly FileState file;
	private readonly byte[] original;
	private readonly DateTime lastWrite;
	public string Filename => file.filename;
	public string Text { get; }
	public int MarkerSize { get; } = 7;
	public FileComparison Comparison { get; }
	public bool CanEdit => Comparison != null;
	public bool Deleted(bool ours) => FileComparison.Missing(file, ours);

	public MergeDocument(Repository repo, FileState file)
	{
		if (file.conflictIdentity == null || file.isSubmodule)
			throw new NotSupportedException("This file is not an editable merge conflict.");
		this.file = file;
		lastWrite = File.GetLastWriteTimeUtc(Path.Combine(repo.repoPath, Filename));
		if (Deleted(true) || Deleted(false) || file.isLFS) return;
		try
		{
			// Start with the working copy, including non-conflicting changes from both sides.
			original = FileComparison.ReadWorking(repo, Filename);
			Text = FileComparison.Decode(original);
			MarkerSize = repo.ConflictMarkerSize(Filename);
			Comparison = FileComparison.Read(repo, file, false);
		}
		catch (NotSupportedException) { /* Binary, oversized or linked file: whole sides only. */ }
	}

	private void Validate(Repository repo)
	{
		if (!repo.IsSameConflict(file) ||
			File.GetLastWriteTimeUtc(Path.Combine(repo.repoPath, Filename)) != lastWrite ||
			(original != null && !original.AsSpan().SequenceEqual(FileComparison.ReadWorking(repo, Filename))))
			throw new IOException("The conflict or working file changed. Refresh and reopen it before resolving.");
	}

	public void AcceptSide(Repository repo, bool ours)
	{
		Validate(repo);
		if (Deleted(ours))
		{
			if (!repo.RemoveFile(Filename)) throw new IOException(repo.lastError);
			return;
		}
		if (!repo.CheckoutConflictedFile(Filename, ours ? FileConflictSources.Ours : FileConflictSources.Theirs))
			throw new IOException(repo.lastError);
		Stage(repo);
	}

	public void SaveAndStage(Repository repo, string result)
	{
		if (!CanEdit || result == null || result.Contains('\0') ||
			ConflictBlock.Parse(result, out bool incomplete, MarkerSize).Count != 0 || incomplete)
			throw new InvalidOperationException("Resolve all remaining conflict markers before saving.");
		Validate(repo);
		string path = Path.Combine(repo.repoPath, Filename);
		string temp = Path.Combine(Path.GetDirectoryName(path), Path.GetRandomFileName());
		bool bom = original.AsSpan().StartsWith(Encoding.UTF8.Preamble);
		var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
		if (!OperatingSystem.IsWindows()) options.UnixCreateMode = File.GetUnixFileMode(path);
		var stream = new FileStream(temp, options);
		try
		{
			using (stream)
			using (var writer = new StreamWriter(stream, new UTF8Encoding(bom, true)))
				writer.Write(result);
			File.Move(temp, path, true);
		}
		finally { File.Delete(temp); }
		Stage(repo);
	}

	private void Stage(Repository repo)
	{
		if (!repo.Stage(Filename)) throw new IOException("File updated but not staged: " + repo.lastError);
	}
}
