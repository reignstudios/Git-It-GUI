using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace GitCommander
{
	public partial class Repository
	{
		public class LFS
		{
			public bool isEnabled { get; private set; }
			private readonly Repository repository;

			internal LFS(Repository repository) => this.repository = repository;
			internal void Close() => isEnabled = false;

			internal void Open()
			{
				var attributes = Path.Combine(repository.repoPath, ".gitattributes");
				isEnabled = File.Exists(attributes) && File.ReadLines(attributes)
					.Any(line => !line.TrimStart().StartsWith('#') && Regex.IsMatch(line, @"\sfilter=lfs(\s|$)"));
			}

			public bool Install()
			{
				lock (repository) return repository.Git("lfs", "install", "--local");
			}

			public bool Uninstall()
			{
				lock (repository) return repository.Git("lfs", "uninstall", "--local");
			}

			public bool Track(string ext) => Track([ext]);

			public bool Track(List<string> exts)
			{
				lock (repository)
					return exts.Count == 0 || repository.Git(["lfs", "track", .. exts.Select(ext => "*" + ext)]);
			}

			public bool Untrack(string ext)
			{
				lock (repository) return repository.Git("lfs", "untrack", ext.StartsWith('*') ? ext : "*" + ext);
			}

			public bool GetVersion(out string version)
			{
				lock (repository)
				{
					bool result = repository.Git("lfs", "version");
					version = repository.lastResult;
					return result;
				}
			}

			public bool SmudgeFile(string ptr, string dstFileName)
			{
				lock (repository)
				{
					using var stream = File.Create(Path.Combine(repository.repoPath, dstFileName));
					return SmudgeFile(ptr, stream);
				}
			}

			public bool SmudgeFile(string ptr, Stream stream)
			{
				lock (repository) return repository.Execute(["lfs", "smudge"], input: ptr, destination: stream) == 0;
			}

			public bool PruneObjectCount(out int count, out string size)
			{
				lock (repository)
				{
					count = -1;
					size = null;
					if (!repository.Git("lfs", "prune", "--dry-run")) return false;
					var match = Regex.Match(repository.lastResult, @"(\d+) files? would be pruned \(([^)]+)\)");
					if (!match.Success || !int.TryParse(match.Groups[1].Value, out count)) return false;
					size = match.Groups[2].Value;
					return true;
				}
			}

			public bool Prune()
			{
				lock (repository) return repository.Git("lfs", "prune");
			}
		}
	}
}
