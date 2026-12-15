using GitCommander.System;
using GitItGUI.Core;
using System.Diagnostics;
using Xunit;

namespace GitCommander.Tests;

public class PlatformTests
{
	[Fact]
	public void MacDesktopFindsHomebrewBeforeAppleGitWithoutHidingCustomTools()
	{
		var dirs = PlatformInfo.UnixSearchPaths(Platforms.Mac, "/custom 東京/bin:/usr/bin:/bin:/usr/sbin:/sbin", null);
		Assert.Equal("/custom 東京/bin", dirs[0]);
		Assert.Contains("/usr/bin", dirs);
		Assert.Contains("/opt/homebrew/bin", dirs.TakeWhile(dir => dir != "/usr/bin"));
		Assert.Contains("/usr/local/bin", dirs.TakeWhile(dir => dir != "/usr/bin"));
	}

	[Fact]
	public void LinuxDesktopAddsMissingToolDirectoriesAndIgnoresWorkingTreeEntries()
	{
		var dirs = PlatformInfo.UnixSearchPaths(Platforms.Linux, ":.:bin:/opt/工具 bin:/usr/bin:/usr/bin:", "/home/user name");
		Assert.Equal("/opt/工具 bin", dirs[0]);
		Assert.All(dirs, dir => Assert.StartsWith("/", dir));
		Assert.Equal(dirs.Distinct(), dirs);
		Assert.Contains("/home/user name/.local/bin", dirs);
		Assert.Contains("/usr/local/bin", dirs);
		Assert.Contains("/snap/bin", dirs);
		Assert.Contains("/usr/bin", PlatformInfo.UnixSearchPaths(Platforms.Linux, null, null));
	}

	[Fact]
	public void ToolLookupExtendsOnlyUnixChildPathsForHelpers()
	{
		var info = new ProcessStartInfo("git-lfs");
		string original = Environment.GetEnvironmentVariable("PATH");
		if (OperatingSystem.IsWindows())
		{
			PlatformInfo.ConfigureUnixTool(info);
			Assert.Equal("git-lfs", info.FileName);
			Assert.Equal(original, info.Environment["PATH"]);
			return;
		}

		var root = Directory.CreateTempSubdirectory("Git tools 東京 ");
		try
		{
			string bin = root.CreateSubdirectory("custom bin").FullName;
			File.WriteAllText(Path.Combine(root.FullName, "git-lfs"), "not executable");
			string tool = Path.Combine(bin, "git-lfs");
			File.WriteAllText(tool, "");
			File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserExecute);
			info.Environment["PATH"] = $"{root.FullName}:{bin}";
			PlatformInfo.ConfigureUnixTool(info);
			Assert.Equal(tool, info.FileName);
			var dirs = info.Environment["PATH"].Split(':');
			Assert.Contains(bin, dirs);
			Assert.Contains("/usr/local/bin", dirs);
			Assert.Contains("/usr/bin", dirs);
			Assert.Equal(original, Environment.GetEnvironmentVariable("PATH"));
		}
		finally
		{
			root.Delete(true);
		}
	}

	[Fact]
	public void GitRunsFromAUnicodeWorkingDirectoryWithSpaces()
	{
		using var test = new TestRepo();
		string path = Directory.CreateDirectory(Path.Combine(test.Path, "repo 東京")).FullName;
		var repo = new Repository();
		Assert.True(repo.Init(path), repo.lastError);
		Assert.True(repo.Open(path), repo.lastError);
		Assert.Equal("repo 東京", Path.GetFileName(repo.repoPath));
		Assert.True(repo.GetVersion(out string version), repo.lastError);
		Assert.StartsWith("git version ", version);
	}

	[Fact]
	public void DataHomeIsAbsoluteAndSupportsAnOverride()
	{
		string custom = Path.Combine("my data 東京", "profiles");
		Assert.Equal(Path.GetFullPath(custom), PlatformInfo.GetAppDataPath(custom));
		string defaultPath = PlatformInfo.GetAppDataPath(null);
		Assert.True(Path.IsPathFullyQualified(defaultPath));
		if (OperatingSystem.IsWindows())
			Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), defaultPath);
		else if (OperatingSystem.IsMacOS())
			Assert.EndsWith("/Library/Application Support", defaultPath);
		else
		{
			string config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
			if (string.IsNullOrEmpty(config) || !Path.IsPathFullyQualified(config))
				config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
			Assert.Equal(config, defaultPath);
		}
	}

	[Theory]
	[InlineData(Platforms.Mac, "/usr/bin/open")]
	[InlineData(Platforms.Linux, "xdg-open")]
	public void UnixOpenAndRevealUseLiteralAbsoluteArguments(Platforms platform, string opener)
	{
		string folder = Path.GetFullPath("repo space 東京");
		string file = Path.Combine(folder, "-draft & $(name) [1].txt");
		foreach (string path in new[] { folder, file })
		{
			var open = Tools.OpenPathInfo(platform, path, false);
			Assert.False(open.UseShellExecute);
			Assert.Equal(opener, open.FileName);
			Assert.Equal(path, Assert.Single(open.ArgumentList));
		}
		var reveal = Tools.OpenPathInfo(platform, file, true);
		Assert.Equal(opener, reveal.FileName);
		if (platform == Platforms.Mac) Assert.Equal(new[] { "-R", file }, reveal.ArgumentList);
		else Assert.Equal(folder, Assert.Single(reveal.ArgumentList));
	}

	[Fact]
	public void WindowsUsesFileAssociationsAndExplorerSelection()
	{
		string file = Path.GetFullPath("repo space 東京/draft, 1.txt");
		var open = Tools.OpenPathInfo(Platforms.Windows, file, false);
		Assert.True(open.UseShellExecute);
		Assert.Equal(file, open.FileName);
		var reveal = Tools.OpenPathInfo(Platforms.Windows, file, true);
		Assert.Equal("explorer.exe", reveal.FileName);
		Assert.Equal($"/select,\"{file}\"", reveal.Arguments);
	}
}
