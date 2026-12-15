using GitCommander.System;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace GitCommander
{
	public delegate void StdCallbackMethod(string line);

	public partial class Repository
	{
		public event StdCallbackMethod RunExeDebugLineCallback, StdCallback, StdErrorCallback, StdWarningCallback;
		private readonly List<string> errorPrefixes = new();

		public void AddErrorCode(string errorCode)
		{
			if (!string.IsNullOrWhiteSpace(errorCode)) errorPrefixes.Add(errorCode);
		}

		private bool Git(params string[] args) => Execute(args) == 0;

		// Keep stdout separate from Git's progress, warnings and localized diagnostics.
		// Callers can distinguish expected nonzero statuses (e.g. a missing config key).
		private int Execute(string[] args, string directory = null, string input = null,
			Stream destination = null, bool raw = false, string terminalCommand = null)
		{
			var info = new ProcessStartInfo("git")
			{
				WorkingDirectory = directory ?? repoPath ?? "",
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				RedirectStandardInput = input != null,
				StandardOutputEncoding = Encoding.UTF8,
				StandardErrorEncoding = Encoding.UTF8,
				CreateNoWindow = true,
				UseShellExecute = false
			};
			if (input != null) info.StandardInputEncoding = new UTF8Encoding(false);
			if (terminalCommand != null) info.Arguments = terminalCommand;
			else foreach (var arg in args) info.ArgumentList.Add(arg);

			lastResult = lastError = "";
			RunExeDebugLineCallback?.Invoke("GitCommander: git " + (terminalCommand ??
				(args[0] == "clone" ? "clone" : string.Join(" ", args))));
			using var process = new Process { StartInfo = info };
			var diagnostics = new StringBuilder();
			bool customError = false;
			process.ErrorDataReceived += (_, e) =>
			{
				if (e.Data is not string line) return;
				diagnostics.AppendLine(line);
				if (errorPrefixes.Exists(prefix => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
					customError = true;
				if (line.StartsWith("warning:", StringComparison.OrdinalIgnoreCase)) StdWarningCallback?.Invoke(line);
				else if (customError || line.StartsWith("fatal:") || line.StartsWith("error:")) StdErrorCallback?.Invoke(line);
				else StdCallback?.Invoke(line);
			};

			PlatformInfo.ConfigureUnixTool(info);
			process.Start();
			process.BeginErrorReadLine();
			// Drain both pipes while supplying stdin: filters may write before reading all input.
			var text = destination == null ? process.StandardOutput.ReadToEndAsync() : null;
			var copy = destination != null ? process.StandardOutput.BaseStream.CopyToAsync(destination) : null;
			if (input != null)
			{
				using var stdin = process.StandardInput;
				stdin.Write(input);
			}
			if (copy != null) copy.GetAwaiter().GetResult();
			else lastResult = text.GetAwaiter().GetResult();
			process.WaitForExit();

			if (!raw)
			{
				if (lastResult.EndsWith('\n')) lastResult = lastResult[..^1];
				if (lastResult.EndsWith('\r')) lastResult = lastResult[..^1];
				if (StdCallback != null && !lastResult.Contains('\0'))
				{
					using var lines = new StringReader(lastResult);
					while (lines.ReadLine() is string line) StdCallback?.Invoke(line);
				}
			}
			if (process.ExitCode == 0 && !customError) return 0;
			lastError = diagnostics.ToString().TrimEnd();
			if (lastError.Length == 0)
				lastError = !raw && lastResult.Length > 0 ? lastResult : $"Git exited with code {process.ExitCode}.";
			return process.ExitCode == 0 ? -1 : process.ExitCode;
		}

		public void RunGenericCmd(string cmd)
		{
			if (!cmd.StartsWith("git ", StringComparison.Ordinal))
			{
				RunExeDebugLineCallback?.Invoke("Only git commands permitted");
				return;
			}
			lock (this) Execute([], terminalCommand: cmd[4..]);
		}
	}
}
