using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace GitCommander.System
{
	public enum Platforms
	{
		Windows,
		Mac,
		Linux
	}

	public static class PlatformInfo
	{
		public static readonly Platforms platform;
		public static readonly string appDataPath;

		static PlatformInfo()
		{
			platform = OperatingSystem.IsWindows() ? Platforms.Windows :
				OperatingSystem.IsMacOS() ? Platforms.Mac : Platforms.Linux;
			appDataPath = GetAppDataPath(Environment.GetEnvironmentVariable("GITITGUI_DATA_HOME"));
		}

		internal static string GetAppDataPath(string customPath)
		{
			if (!string.IsNullOrWhiteSpace(customPath)) return Path.GetFullPath(customPath);

			// .NET maps ApplicationData to ~/Library/Application Support or $XDG_CONFIG_HOME
			// (~/.config). Settings and logging create their own subdirectory on first use.
			return Environment.GetFolderPath(platform == Platforms.Windows
				? Environment.SpecialFolder.CommonApplicationData
				: Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
		}

		internal static string[] UnixSearchPaths(Platforms os, string path, string home)
		{
			// Never look in the working tree via an empty or relative PATH entry.
			var dirs = (path ?? "").Split(':').Where(dir => dir.StartsWith('/')).ToList();
			if (os == Platforms.Mac)
			{
				// Finder normally provides only system paths. Prefer Homebrew to Apple's
				// /usr/bin/git stub, but keep custom tools ahead of the system directories.
				int system = dirs.FindIndex(dir => dir is "/usr/bin" or "/bin");
				dirs.InsertRange(system < 0 ? dirs.Count : system,
					["/opt/homebrew/bin", "/usr/local/bin", "/opt/local/bin", "/usr/local/git/bin"]);
			}
			else
			{
				if (home?.StartsWith('/') == true && !home.Contains(':')) dirs.Add(home.TrimEnd('/') + "/.local/bin");
				dirs.AddRange(["/usr/local/bin", "/home/linuxbrew/.linuxbrew/bin", "/snap/bin"]);
			}
			dirs.AddRange(["/usr/bin", "/bin"]);
			return dirs.Distinct(StringComparer.Ordinal).ToArray();
		}

		public static void ConfigureUnixTool(ProcessStartInfo info)
		{
			if (OperatingSystem.IsWindows()) return;

			// Process.Start resolves the executable using the parent's PATH. Resolve it
			// explicitly and give helpers (git-lfs, gitk's git, etc.) the same search path.
			info.Environment.TryGetValue("PATH", out string path);
			var dirs = UnixSearchPaths(platform, path, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
			info.Environment["PATH"] = string.Join(':', dirs);
			const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
			foreach (string dir in dirs)
			{
				var file = new FileInfo(Path.Combine(dir, info.FileName));
				if (!file.Exists || (file.UnixFileMode & execute) == 0) continue;
				info.FileName = file.FullName;
				return;
			}
			throw new Win32Exception(2, $"Could not find executable '{info.FileName}' on PATH.");
		}

		public static void GetWindowsProgramFilesPath(out string programFilesx86, out string programFilesx64)
		{
			programFilesx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
			programFilesx64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).Replace(" (x86)", "");
		}

		public static string ConvertPathToPlatform(string path)
		{
			if (platform == Platforms.Windows) return path.Replace('/', '\\');
			else return path;
		}
	}
}
