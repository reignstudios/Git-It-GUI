using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace GitCommander
{
	[Flags]
	public enum FileStates
	{
		Unaltered = 0,
		ModifiedInWorkdir = 1,
		ModifiedInIndex = 2,
		NewInWorkdir = 4,
		NewInIndex = 8,
		DeletedFromWorkdir = 16,
		DeletedFromIndex = 32,
		RenamedInWorkdir = 64,
		RenamedInIndex = 128,
		TypeChangeInWorkdir = 256,
		TypeChangeInIndex = 512,
		Conflicted = 1024,
		Ignored = 2048,
		Unreadable = 4096,
		Copied = 8192
	}

	public enum FileConflictSources
	{
		Ours,
		Theirs,
		Base
	}

	public enum FileConflictTypes
	{
		None,
		Changes,
		DeletedByUs,
		DeletedByThem,
		DeletedByBoth,
		AddedByUs,
		AddedByThem,
		AddedByBoth
	}

	public class FileState
	{
		public string filename {get; internal set;}
		public string originalFilename {get; internal set;}
		public bool isUntracked {get; internal set;}
		public FileStates state {get; internal set;}
		public FileConflictTypes conflictType {get; internal set;}
		public bool isLFS {get; internal set;}
		public bool isSubmodule {get; internal set;}

		public static bool IsAllStates(FileStates stateFlag, FileStates[] states)
		{
			foreach (var state in states)
			{
				if ((stateFlag & state) == 0) return false;
			}

			return true;
		}

		public static bool IsAnyStates(FileStates stateFlag, FileStates[] states)
		{
			foreach (var state in states)
			{
				if ((stateFlag & state) != 0) return true;
			}

			return false;
		}

		public bool IsAllStates(FileStates[] states)
		{
			return IsAllStates(state, states);
		}

		public bool IsAnyStates(FileStates[] states)
		{
			return IsAnyStates(state, states);
		}

		public bool HasState(FileStates state)
		{
			return (this.state & state) != 0;
		}

		public bool IsUnstaged()
		{
			return
				HasState(FileStates.NewInWorkdir) ||
				HasState(FileStates.DeletedFromWorkdir) ||
				HasState(FileStates.ModifiedInWorkdir) ||
				HasState(FileStates.RenamedInWorkdir) ||
				HasState(FileStates.TypeChangeInWorkdir) ||
				HasState(FileStates.Conflicted);
		}

		public bool IsStaged()
		{
			return
				HasState(FileStates.NewInIndex) ||
				HasState(FileStates.DeletedFromIndex) ||
				HasState(FileStates.ModifiedInIndex) ||
				HasState(FileStates.RenamedInIndex) ||
				HasState(FileStates.TypeChangeInIndex);
		}

		public override string ToString()
		{
			return filename;
		}

		public string ToStateString()
		{
			string result = string.Empty;
			var values = (FileStates[])Enum.GetValues(typeof(FileStates));
			bool firstFound = false;
			foreach (var value in values)
			{
				if (((int)state & (int)value) != 0)
				{
					if (firstFound) result += " : ";
					result += string.Join(" ", Regex.Split(value.ToString(), @"(?=[A-Z](?![A-Z]|$))"));
					firstFound = true;
				}
			}

			return result;
		}
	}

	public partial class Repository
	{
		public bool GetFileStates(out FileState[] fileStates, bool getLFSState)
		{
			lock (this)
			{
				fileStates = null;
				if (Execute(["status", "--porcelain=v2", "-z", "--untracked-files=all"], raw: true) != 0)
					return false;
				try
				{
					var states = ParseStatus(lastResult);
					if (getLFSState && states.Length != 0)
					{
						// Ask Git to evaluate actual attributes, including overrides and nested rules.
						string paths = string.Join('\0', Array.ConvertAll(states, s => s.filename)) + '\0';
						if (Execute(["check-attr", "-z", "--stdin", "filter"], input: paths, raw: true) != 0)
							return false;
						var fields = lastResult.Split('\0');
						if (fields.Length != states.Length * 3 + 1) throw new FormatException("Invalid check-attr output.");
						for (int i = 0; i < states.Length; ++i)
							states[i].isLFS = fields[i * 3 + 2] == "lfs";
					}
					fileStates = states;
					return true;
				}
				catch (FormatException ex)
				{
					lastError = ex.Message;
					return false;
				}
			}
		}

		public bool GetFileState(string filename, out FileState fileState, bool getLFSState)
		{
			// Filtering by path in Git would turn renames into additions/deletions.
			fileState = GetFileStates(out var states, getLFSState)
				? Array.Find(states, s => s.filename == filename) : null;
			return fileState != null;
		}

		internal static FileState[] ParseStatus(string output)
		{
			var records = output.Split('\0');
			if (records[^1].Length != 0) throw new FormatException("Truncated Git status output.");
			var states = new Dictionary<string, FileState>(StringComparer.Ordinal);
			for (int i = 0; i < records.Length - 1; ++i)
			{
				var record = records[i];
				if (record.Length < 3 || record[1] != ' ') throw new FormatException("Malformed Git status record.");
				// Split only the fixed fields. A path can start with spaces or contain newlines.
				int count = record[0] switch
				{
					'1' => 9, '2' => 10, 'u' => 11, '?' or '!' => 2,
					_ => throw new FormatException("Unknown Git status record.")
				};
				var fields = record.Split(' ', count);
				if (fields.Length != count || fields[^1].Length == 0) throw new FormatException("Missing Git status path.");
				string path = fields[^1];
				// A staged removal with a recreated working copy has two records.
				if (!states.TryGetValue(path, out var file))
					states[path] = file = new FileState { filename = path };
				if (record[0] == '?')
				{
					file.state |= FileStates.NewInWorkdir;
					file.isUntracked = true;
					continue;
				}
				if (record[0] == '!')
				{
					file.state |= FileStates.Ignored;
					continue;
				}
				var xy = fields[1];
				if (xy.Length != 2) throw new FormatException("Invalid Git status flags.");
				file.isSubmodule = fields[2].StartsWith('S');
				if (record[0] == 'u')
				{
					file.state |= FileStates.Conflicted;
					file.conflictType = xy switch
					{
						"DD" => FileConflictTypes.DeletedByBoth,
						"AU" => FileConflictTypes.AddedByUs,
						"UD" => FileConflictTypes.DeletedByThem,
						"UA" => FileConflictTypes.AddedByThem,
						"DU" => FileConflictTypes.DeletedByUs,
						"AA" => FileConflictTypes.AddedByBoth,
						"UU" => FileConflictTypes.Changes,
						_ => throw new FormatException($"Unknown conflict type: {xy}")
					};
					continue;
				}
				file.state |= ParseFlag(xy[0], true) | ParseFlag(xy[1], false);
				if (record[0] == '2')
				{
					if (++i >= records.Length - 1 || records[i].Length == 0)
						throw new FormatException("Missing rename/copy source path.");
					file.originalFilename = records[i];
				}
			}
			return [.. states.Values];
		}

		private static FileStates ParseFlag(char flag, bool staged) => flag switch
		{
			'.' => FileStates.Unaltered,
			'M' => staged ? FileStates.ModifiedInIndex : FileStates.ModifiedInWorkdir,
			'A' => staged ? FileStates.NewInIndex : FileStates.NewInWorkdir,
			'D' => staged ? FileStates.DeletedFromIndex : FileStates.DeletedFromWorkdir,
			'R' => staged ? FileStates.RenamedInIndex : FileStates.RenamedInWorkdir,
			'T' => staged ? FileStates.TypeChangeInIndex : FileStates.TypeChangeInWorkdir,
			'C' => FileStates.Copied | (staged ? FileStates.NewInIndex : FileStates.NewInWorkdir),
			_ => throw new FormatException($"Unknown Git status flag: {flag}")
		};

		public bool Stage(string filename)
		{
			lock (this) return Git("--literal-pathspecs", "add", "--", filename);
		}

		public bool StageAll()
		{
			lock (this) return Git("add", "-A");
		}

		public bool Unstage(string filename, string renameSource = null)
		{
			lock (this) return renameSource == null
				? Git("--literal-pathspecs", "reset", "--", filename)
				: Git("--literal-pathspecs", "reset", "--", filename, renameSource);
		}

		public bool UnstageAll()
		{
			lock (this) return Git("reset");
		}

		public bool RevertFile(string filename)
		{
			lock (this) return Git("--literal-pathspecs", "checkout", "--", filename);
		}

		public bool RevertAllChanges()
		{
			lock (this) return Git("reset", "--hard");
		}

		public bool ConflitedExist(out bool yes)
		{
			lock (this)
			{
				bool success = Execute(["ls-files", "-u", "-z"], raw: true) == 0;
				yes = success && lastResult.Length > 0;
				return success;
			}
		}

		public bool CompletedMergeCommitPending(out bool yes)
		{
			lock (this)
			{
				yes = false;
				if (!File.Exists(Path.Combine(gitDirectory, "MERGE_HEAD"))) return true;
				if (!ConflitedExist(out var conflicts)) return false;
				yes = !conflicts;
				return true;
			}
		}

		private bool SaveBlob(string spec, string filename, out string savedFilename)
		{
			// Never overwrite an existing user file with a .orig/.ours/.theirs suffix.
			savedFilename = Path.Combine(Path.GetTempPath(), $"GitItGUI-{Guid.NewGuid():N}{Path.GetExtension(filename)}");
			try
			{
				using var stream = new FileStream(savedFilename, FileMode.CreateNew, FileAccess.Write);
				if (Execute(["show", spec], destination: stream) == 0) return true;
			}
			catch (IOException ex)
			{
				lastError = ex.Message;
				return false;
			}
			File.Delete(savedFilename);
			return false;
		}

		public bool SaveOriginalFile(string filename, out string savedFilename)
		{
			lock (this) return SaveBlob("HEAD:" + filename, filename, out savedFilename);
		}

		public bool SaveOriginalFile(string filename, Stream stream, bool fromIndex = false)
		{
			lock (this) return Execute(["show", (fromIndex ? ":0:" : "HEAD:") + filename], destination: stream) == 0;
		}

		private static string ConflictSpec(string filename, FileConflictSources source) =>
			(source switch
			{
				FileConflictSources.Base => ":1:",
				FileConflictSources.Ours => ":2:",
				FileConflictSources.Theirs => ":3:",
				_ => throw new ArgumentOutOfRangeException(nameof(source))
			}) + filename;

		public bool SaveConflictedFile(string filename, FileConflictSources source, out string savedFilename)
		{
			lock (this) return SaveBlob(ConflictSpec(filename, source), filename, out savedFilename);
		}

		public bool SaveConflictedFile(string filename, FileConflictSources source, Stream stream)
		{
			lock (this) return Execute(["show", ConflictSpec(filename, source)], destination: stream) == 0;
		}

		public bool CheckoutConflictedFile(string filename, FileConflictSources source)
		{
			lock (this) return Git("--literal-pathspecs", "checkout",
				source == FileConflictSources.Ours ? "--ours" : "--theirs", "--", filename);
		}

		public bool RemoveFile(string filename)
		{
			lock (this) return Git("--literal-pathspecs", "rm", "--", filename);
		}

		public bool InitPullSubmodules()
		{
			lock (this) return Git("submodule", "update", "--init", "--recursive");
		}

		public bool PullSubmodules()
		{
			lock (this) return Git("submodule", "update", "--recursive");
		}

		public bool Fetch()
		{
			lock (this) return Git("fetch");
		}

		public bool Fetch(string remote, string branch)
		{
			lock (this) return Git("fetch", "--", remote, branch);
		}

		public bool Pull()
		{
			lock (this) return Git("pull");
		}

		public bool Push()
		{
			lock (this) return Git("push");
		}

		public bool Commit(string message, string onlyPath = null)
		{
			lock (this)
			{
				string[] args = onlyPath == null ? ["commit", "-F", "-"]
					: ["--literal-pathspecs", "commit", "-F", "-", "--only", "--", onlyPath];
				return Execute(args, input: message) == 0;
			}
		}

		public bool GetDiff(string filename, out string diff, bool? staged = null, string renameSource = null)
		{
			lock (this)
			{
				var args = new List<string> { "--literal-pathspecs", "diff", "--no-color", "--no-ext-diff" };
				if (staged == true) args.Add("--cached");
				else if (staged == null) args.Add("HEAD");
				args.Add("--");
				args.Add(filename);
				if (renameSource != null) args.Add(renameSource);
				bool result = Git(args.ToArray());
				diff = lastResult;
				return result;
			}
		}
	}
}
