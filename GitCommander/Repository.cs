using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace GitCommander
{
	public enum SignatureLocations { Any, Local, Global }

	public partial class Repository
	{
		public bool isOpen { get; private set; }
		public bool hasSubmodules { get; private set; }
		public IReadOnlyList<string> missingSubmodules { get; private set; } = [];
		public string lastResult { get; private set; }
		public string lastError { get; private set; }
		public string repoURL { get; private set; }
		public string repoPath { get; private set; }
		public string gitDirectory { get; private set; }
		public LFS lfs { get; }

		public Repository() => lfs = new LFS(this);

		public void Close()
		{
			lock (this)
			{
				isOpen = hasSubmodules = false;
				missingSubmodules = [];
				lastResult = lastError = repoURL = repoPath = gitDirectory = null;
				lfs.Close();
			}
		}

		public bool Clone(string url, string path, out string repoClonedPath)
		{
			lock (this)
			{
				// Specify the destination instead of parsing "Cloning into ..." on stderr.
				var source = url.Contains("://") && Uri.TryCreate(url, UriKind.Absolute, out var uri)
					? Uri.UnescapeDataString(uri.AbsolutePath) : url;
				source = source.TrimEnd('/', '\\');
				if (source.EndsWith("/.git") || source.EndsWith("\\.git")) source = source[..^5];
				string name = source[(source.LastIndexOfAny(['/', '\\', ':']) + 1)..];
				if (name.EndsWith(".git", StringComparison.Ordinal)) name = name[..^4];
				repoClonedPath = null;
				if (name is "" or "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) != -1)
				{
					lastError = "Cannot determine a local folder name from the repository URL.";
					return false;
				}
				if (Execute(["clone", "--progress", "--", url, name], directory: path) != 0) return false;
				repoClonedPath = name;
				return true;
			}
		}

		public bool Open(string path)
		{
			lock (this)
			{
				Close();
				// Porcelain paths are always relative to the worktree root, even from a subfolder.
				if (Execute(["rev-parse", "--show-toplevel"], directory: path) != 0) return false;
				repoPath = Path.GetFullPath(lastResult);
				if (!Git("rev-parse", "--absolute-git-dir")) return false;
				gitDirectory = Path.GetFullPath(lastResult);

				if (File.Exists(Path.Combine(repoPath, ".gitmodules")))
				{
					if (!Git("submodule", "status")) return false;
					var modules = lastResult.Split('\n', StringSplitOptions.RemoveEmptyEntries);
					hasSubmodules = modules.Length > 0;
					// "-<commit> <path>": not initialized. Such a line has no trailing description.
					missingSubmodules = [.. modules.Where(line => line[0] == '-' && line.IndexOf(' ') > 0)
						.Select(line => line[(line.IndexOf(' ') + 1)..].TrimEnd('\r'))];
				}

				if (!GetSetting(SignatureLocations.Any, "remote.origin.url", out var origin)) return false;
				repoURL = origin;
				lfs.Open();
				return isOpen = true;
			}
		}

		public bool Init(string path)
		{
			lock (this) return Execute(["init"], directory: path) == 0;
		}

		private static string[] ConfigScope(SignatureLocations location) => location switch
		{
			SignatureLocations.Global => ["--global"],
			SignatureLocations.Local => ["--local"],
			_ => []
		};

		private bool GetSetting(SignatureLocations location, string key, out string value)
		{
			int code = Execute(["config", .. ConfigScope(location), "--get", key]);
			value = lastResult;
			if (code == 1) lastError = ""; // Not configured at this scope; allow fallback.
			return code is 0 or 1;
		}

		public bool GetSignature(SignatureLocations location, out string name, out string email)
		{
			lock (this)
			{
				email = null;
				return GetSetting(location, "user.name", out name) && GetSetting(location, "user.email", out email);
			}
		}

		public bool SetSignature(SignatureLocations location, string name, string email)
		{
			lock (this)
			{
				return Git(["config", .. ConfigScope(location), "user.name", name]) &&
					Git(["config", .. ConfigScope(location), "user.email", email]);
			}
		}

		public bool RemoveSettings(SignatureLocations location, string section)
		{
			lock (this) return Git(["config", .. ConfigScope(location), "--remove-section", section]);
		}

		public bool UnpackedObjectCount(out int count, out string size)
		{
			lock (this)
			{
				count = -1;
				size = null;
				if (!Git("count-objects", "-v")) return false;
				var kb = Regex.Match(lastResult, @"(?m)^size: (\d+)").Groups[1].Value;
				if (kb.Length == 0 || !int.TryParse(Regex.Match(lastResult, @"(?m)^count: (\d+)").Groups[1].Value, out count))
					return false;
				size = kb + " kilobytes";
				return true;
			}
		}

		public bool GarbageCollect()
		{
			lock (this) return Execute(["gc"], input: "n\n") == 0;
		}

		public bool GetVersion(out string version)
		{
			lock (this)
			{
				bool result = Git("version");
				version = lastResult;
				return result;
			}
		}
	}
}
