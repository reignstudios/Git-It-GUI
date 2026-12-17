using GitCommander;
using System;
using System.IO;
using System.Text;

namespace GitItGUI.Core;

public sealed record FileComparison(string LeftTitle, string LeftText, string RightTitle, string RightText)
{
	internal const int MaxBytes = 2 * 1024 * 1024;
	internal static readonly UTF8Encoding Utf8 = new(false, true);

	public static FileComparison Read(Repository repo, FileState file, bool staged)
	{
		if (file.isSubmodule || file.isLFS)
			throw new NotSupportedException("Side-by-side text comparison is unavailable for submodules and Git LFS files.");

		string Blob(string revision)
		{
			byte[] bytes = repo.ReadBlob(revision, MaxBytes);
			// Git attributes are not queried during status when LFS badges are disabled.
			if (Tools.IsGitLFSPtr(bytes)) throw new NotSupportedException("Git LFS pointers cannot be compared as file contents.");
			return Decode(bytes);
		}
		string path = file.filename;
		if (file.HasState(FileStates.Conflicted))
			return new("Yours", Missing(file, true) ? "" : Blob(":2:" + path),
				"Theirs", Missing(file, false) ? "" : Blob(":3:" + path));

		if (staged)
		{
			string source = file.originalFilename ?? path;
			bool added = file.HasState(FileStates.NewInIndex) && file.originalFilename == null;
			return new(source == path ? "HEAD" : "HEAD · " + source, added ? "" : Blob("HEAD:" + source),
				"Index", file.HasState(FileStates.DeletedFromIndex) ? "" : Blob(":0:" + path));
		}

		string indexPath = file.HasState(FileStates.RenamedInWorkdir) ? file.originalFilename : path;
		return new("Index", file.HasState(FileStates.NewInWorkdir) ? "" : Blob(":0:" + indexPath),
			"Working tree", file.HasState(FileStates.DeletedFromWorkdir) ? "" : Decode(ReadWorking(repo, path)));
	}

	internal static bool Missing(FileState file, bool ours) => file.conflictType switch
	{
		FileConflictTypes.DeletedByBoth => true,
		FileConflictTypes.DeletedByUs or FileConflictTypes.AddedByThem => ours,
		FileConflictTypes.DeletedByThem or FileConflictTypes.AddedByUs => !ours,
		_ => false
	};

	internal static byte[] ReadWorking(Repository repo, string filename)
	{
		string path = repo.repoPath;
		foreach (var part in filename.Split('/'))
		{
			path = Path.Combine(path, part);
			if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
				throw new NotSupportedException("Text editing through a symbolic link is not supported.");
		}
		using var stream = Tools.OpenShared(path);
		if (stream.Length > MaxBytes) throw new NotSupportedException($"Text view is limited to {MaxBytes / 1024} KiB per file.");
		byte[] bytes = new byte[stream.Length];
		stream.ReadExactly(bytes);
		return bytes;
	}

	internal static string Decode(ReadOnlySpan<byte> bytes)
	{
		if (bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[Encoding.UTF8.Preamble.Length..];
		if (!bytes.Contains((byte)0) && System.Text.Unicode.Utf8.IsValid(bytes)) return Utf8.GetString(bytes);
		throw new NotSupportedException("Only UTF-8 text can be compared or edited. Use Changes Preview for images.");
	}
}
