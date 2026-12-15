using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GitCommander;

public sealed record HistoryCommit(string Id, string[] Parents, string Author, string Email,
	DateTimeOffset Authored, string Refs, string Subject, string Message, string FilePath);

public sealed record HistoryPage(HistoryCommit[] Commits, bool HasMore);

public sealed record HistoryFile(char Status, string Path, string OriginalPath)
{
	public string DisplayPath => OriginalPath == null ? Path : $"{OriginalPath} → {Path}";
}

public partial class Repository
{
	// File history follows one lineage from HEAD. --all would mix unrelated renames
	// from other branches. Ask Git for the path as it was at each commit.
	public HistoryPage GetHistory(int skip, int count, string filename = null, bool currentBranch = false)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(skip);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
		lock (this)
		{
			// --skip can skip the rename that teaches --follow the older name.
			// Walk that prefix too for file history, then discard it locally.
			int prefix = filename == null ? 0 : skip;
			var args = new List<string>
			{
				"--literal-pathspecs", "log", "--no-color", "--no-show-signature", "--no-notes",
				"--no-ext-diff", "--no-textconv", "--encoding=UTF-8", "--topo-order", "--decorate=short",
				$"--skip={skip - prefix}", $"--max-count={(long)count + prefix + 1}", "-z",
				"--format=%x00%H%x00%P%x00%an%x00%ae%x00%aI%x00%D%x00%s%x00%B"
			};
			if (filename == null && !currentBranch) args.Add("--all");
			else
			{
				int status = Execute(["rev-parse", "--verify", "--quiet", "HEAD"], raw: true);
				if (status == 1) return new HistoryPage([], false); // Unborn HEAD
				if (status != 0) throw new IOException(lastError);
				args.Add("HEAD");
			}
			if (filename != null) args.AddRange(["--follow", "--name-only", "--", filename]);
			else args.AddRange(["--no-patch", "--"]);
			if (Execute([.. args], raw: true) != 0) throw new IOException(lastError);

			// A leading empty field marks each record; real paths cannot be empty.
			// In particular, neither a newline nor a punctuation character delimits a path.
			var fields = lastResult.Split('\0');
			var commits = new List<HistoryCommit>();
			int i = 0;
			while (i < fields.Length - 1)
			{
				if (commits.Count == count) return new HistoryPage([.. commits], true);
				if (fields[i++] != "" || i + 8 >= fields.Length || !IsHistoryId(fields[i]))
					throw new InvalidDataException("Unexpected Git log record.");
				string id = fields[i++], parents = fields[i++], author = fields[i++], email = fields[i++];
				var date = DateTimeOffset.Parse(fields[i++], CultureInfo.InvariantCulture);
				string refs = fields[i++], subject = fields[i++], message = fields[i++];
				string path = null;
				if (filename != null && fields[i].Length > 0)
				{
					// --name-only inserts one LF after the formatted commit.
					path = fields[i++].Substring(1);
					while (i < fields.Length && fields[i].Length != 0) ++i;
				}
				if (prefix > 0)
				{
					--prefix;
					continue;
				}
				commits.Add(new HistoryCommit(id, parents.Split(' ', StringSplitOptions.RemoveEmptyEntries),
					author, email, date, refs, subject, message.TrimEnd('\r', '\n'), path));
			}
			return new HistoryPage([.. commits], false);
		}
	}

	private static bool IsHistoryId(string id) =>
		id?.Length is 40 or 64 && !id.AsSpan().ContainsAnyExcept("0123456789abcdefABCDEF");

	// Compare merges to the first parent, never to the index or working tree.
	// For a root, diff-tree --root uses the repository's own empty tree.
	private static string[] HistoryDiff(HistoryCommit commit, HistoryFile file = null)
	{
		var args = new List<string>
		{
			"--literal-pathspecs", "-c", "core.quotePath=false", "diff-tree", "-r", "--root",
			"--no-commit-id", "--no-ext-diff", "--no-textconv", "--no-color", "--find-renames",
			"--ignore-submodules=none", "--submodule=short"
		};
		if (file == null) args.AddRange(["--name-status", "-z"]);
		else args.Add("-p");
		if (!IsHistoryId(commit.Id) || (commit.Parents.Length > 0 && !IsHistoryId(commit.Parents[0])))
			throw new ArgumentException("Expected a full Git commit ID.", nameof(commit));
		if (commit.Parents.Length > 0) args.Add(commit.Parents[0]);
		args.Add(commit.Id);
		args.Add("--");
		if (file != null)
		{
			args.Add(file.Path);
			if (file.OriginalPath != null) args.Add(file.OriginalPath);
		}
		return [.. args];
	}

	public HistoryFile[] GetHistoryFiles(HistoryCommit commit)
	{
		lock (this)
		{
			if (Execute(HistoryDiff(commit), raw: true) != 0) throw new IOException(lastError);
			var fields = lastResult.Split('\0');
			var files = new List<HistoryFile>();
			for (int i = 0; i < fields.Length - 1;)
			{
				if (fields[i].Length == 0) throw new InvalidDataException("Missing Git change type.");
				char status = fields[i++][0];
				string original = status is 'R' or 'C' ? fields[i++] : null;
				if (i >= fields.Length - 1 || fields[i].Length == 0)
					throw new InvalidDataException("Missing Git change path.");
				files.Add(new HistoryFile(status, fields[i++], original));
			}
			return [.. files];
		}
	}

	// Keep draining stdout after the display limit so Git can exit normally.
	private sealed class PatchBuffer : MemoryStream
	{
		public const int Limit = 1024 * 1024;
		public override void Write(byte[] buffer, int offset, int count) =>
			base.Write(buffer, offset, Math.Min(count, Limit + 1 - (int)Length));
	}

	public string GetHistoryPatch(HistoryCommit commit, HistoryFile file)
	{
		ArgumentNullException.ThrowIfNull(file);
		lock (this)
		{
			using var patch = new PatchBuffer();
			if (Execute(HistoryDiff(commit, file), destination: patch, raw: true) != 0) throw new IOException(lastError);
			string text = Encoding.UTF8.GetString(patch.GetBuffer(), 0, Math.Min((int)patch.Length, PatchBuffer.Limit));
			return patch.Length > PatchBuffer.Limit ? text + "\n… Patch preview limited to 1 MiB." : text;
		}
	}
}
