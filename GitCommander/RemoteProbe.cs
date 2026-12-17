using GitCommander.System;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace GitCommander;

/// <summary>
/// Asks a remote for one branch tip. ls-remote neither writes to the repository nor
/// takes its locks, so this runs in its own process beside other Git commands and
/// shares no state with <see cref="Repository"/>.
/// </summary>
public static class RemoteProbe
{
	/// <returns>The commit, or an empty string when the remote has no such branch.</returns>
	/// <exception cref="IOException">The remote could not be read.</exception>
	public static string ReadTip(string repoPath, string remote, string branch, CancellationToken token = default)
	{
		string reference = "refs/heads/" + branch;
		var info = new ProcessStartInfo("git")
		{
			WorkingDirectory = repoPath,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			RedirectStandardInput = true,
			StandardOutputEncoding = Encoding.UTF8,
			StandardErrorEncoding = Encoding.UTF8,
			CreateNoWindow = true,
			UseShellExecute = false
		};
		foreach (string arg in (string[])["ls-remote", "--heads", "--", remote, reference]) info.ArgumentList.Add(arg);
		// Nobody is watching this command. Fail instead of waiting at a console prompt.
		info.Environment["GIT_TERMINAL_PROMPT"] = "0";
		PlatformInfo.ConfigureUnixTool(info);

		token.ThrowIfCancellationRequested();
		using var process = new Process { StartInfo = info };
		process.Start();
		using var stop = token.Register(() =>
		{
			try { process.Kill(entireProcessTree: true); }
			catch (Exception ex) when (ex is InvalidOperationException or global::System.ComponentModel.Win32Exception) { }
		});
		process.StandardInput.Close();
		var errors = process.StandardError.ReadToEndAsync();
		string output = process.StandardOutput.ReadToEnd();
		process.WaitForExit();
		token.ThrowIfCancellationRequested();
		if (process.ExitCode != 0)
		{
			string error = errors.GetAwaiter().GetResult().Trim();
			throw new IOException(error.Length == 0 ? $"Git exited with code {process.ExitCode}." : error);
		}

		// The pattern also matches longer names ending in the same path. A missing
		// exact ref is a successful lookup of a deleted branch, not a failure.
		foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
		{
			int tab = line.IndexOf('\t');
			if (tab > 0 && line.AsSpan(tab + 1).SequenceEqual(reference)) return line[..tab];
		}
		return "";
	}
}
