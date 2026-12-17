using System.Diagnostics;
using System.Text;

namespace GitCommander.Tests;

internal sealed class TestRepo : IDisposable
{
	public string Path { get; } = Directory.CreateTempSubdirectory("GitItGUI test ").FullName;

	static TestRepo()
	{
		// Submodule tests clone from local folders, which Git only allows on request.
		Environment.SetEnvironmentVariable("GIT_CONFIG_KEY_0", "protocol.file.allow");
		Environment.SetEnvironmentVariable("GIT_CONFIG_VALUE_0", "always");
		Environment.SetEnvironmentVariable("GIT_CONFIG_COUNT", "1");
	}

	public TestRepo()
	{
		Git("init", "-b", "main");
		Git("config", "user.name", "Git Test");
		Git("config", "user.email", "test@example.invalid");
		Git("config", "commit.gpgsign", "false");
		Git("config", "core.hooksPath", ".git/no-hooks");
		Git("config", "core.autocrlf", "false");
	}

	public string Git(params string[] args)
	{
		var info = new ProcessStartInfo("git")
		{
			WorkingDirectory = Path,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			StandardOutputEncoding = Encoding.UTF8,
			UseShellExecute = false
		};
		foreach (string arg in args) info.ArgumentList.Add(arg);
		using var process = Process.Start(info);
		var errors = process.StandardError.ReadToEndAsync();
		string output = process.StandardOutput.ReadToEnd();
		process.WaitForExit();
		if (process.ExitCode != 0) throw new InvalidOperationException(errors.GetAwaiter().GetResult());
		return output.TrimEnd('\r', '\n');
	}

	public Repository Open()
	{
		var repo = new Repository();
		if (!repo.Open(Path)) throw new InvalidOperationException(repo.lastError);
		return repo;
	}

	public void Dispose()
	{
		foreach (string file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
			File.SetAttributes(file, FileAttributes.Normal);
		Directory.Delete(Path, true);
	}
}
