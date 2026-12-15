using System;
using System.IO;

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
			var customPath = Environment.GetEnvironmentVariable("GITITGUI_DATA_HOME");
			appDataPath = !string.IsNullOrWhiteSpace(customPath) ? Path.GetFullPath(customPath) :
				Environment.GetFolderPath(OperatingSystem.IsWindows()
					? Environment.SpecialFolder.CommonApplicationData
					: Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create);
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
