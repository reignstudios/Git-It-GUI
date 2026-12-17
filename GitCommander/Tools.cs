using GitCommander.System;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace GitCommander
{
	public delegate void StdCallbackMethod(string line);

	public partial class Repository
	{
		public event StdCallbackMethod RunExeDebugLineCallback, StdCallback, StdErrorCallback, StdWarningCallback;
		private readonly List<string> errorPrefixes = new();
		public event Action<GitOperation> OperationChanged;
		public event Action<string> OperationCanceled;
		private volatile GitOperation operation;
		public GitOperation CurrentOperation => operation;

		// Never wait for the repository lock from the UI: the worker holds it
		// while reading Git's pipes. Each handle belongs to exactly one process.
		public sealed class GitOperation
		{
			private readonly object gate = new();
			private readonly Process process;
			private bool finished;
			public string Name { get; }
			public bool Canceled { get; private set; }

			internal GitOperation(Process process, string name)
			{
				this.process = process;
				Name = name;
			}

			public Task CancelAsync() => Task.Run(Cancel);

			public void Cancel()
			{
				lock (gate)
				{
					if (finished || Canceled || process.HasExited) return;
					try
					{
						process.Kill(entireProcessTree: true);
						Canceled = true;
					}
					catch (InvalidOperationException) when (process.HasExited) { }
				}
			}

			internal void Finish()
			{
				lock (gate) finished = true;
			}
		}

		private static string CancelableCommand(string[] args, string terminalCommand)
		{
			if (terminalCommand != null) return "terminal command";
			if (args is ["--literal-pathspecs", .. var rest]) args = rest;
			// Don't offer forced cancellation of local index/working tree edits.
			return args switch
			{
				["clone" or "fetch" or "push" or "pull", ..] => args[0],
				["lfs", "smudge" or "fetch" or "pull" or "push" or "prune", ..] => "lfs " + args[1],
				["remote", "prune", ..] => "remote prune",
				["submodule", "update", ..] => "submodule update",
				_ => null
			};
		}

		public void AddErrorCode(string errorCode)
		{
			if (!string.IsNullOrWhiteSpace(errorCode)) errorPrefixes.Add(errorCode);
		}

		private bool Git(params string[] args) => Execute(args) == 0;

		[GeneratedRegex(@":\s+\d{1,3}% \(\d+/\d+\)")]
		private static partial Regex ProgressCounter();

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
				// Callers quote the diagnostics in error messages. Keep the transfer
				// counters of --progress out of them.
				if (!ProgressCounter().IsMatch(line)) diagnostics.AppendLine(line);
				if (errorPrefixes.Exists(prefix => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
					customError = true;
				if (line.StartsWith("warning:", StringComparison.OrdinalIgnoreCase)) StdWarningCallback?.Invoke(line);
				else if (customError || line.StartsWith("fatal:") || line.StartsWith("error:")) StdErrorCallback?.Invoke(line);
				else StdCallback?.Invoke(line);
			};

			PlatformInfo.ConfigureUnixTool(info);
			process.Start();
			var name = CancelableCommand(args, terminalCommand);
			var running = name == null ? null : new GitOperation(process, name);
			try
			{
				process.BeginErrorReadLine();
				// Drain both pipes while supplying stdin: filters may write before reading all input.
				var text = destination == null ? process.StandardOutput.ReadToEndAsync() : null;
				var copy = destination != null ? process.StandardOutput.BaseStream.CopyToAsync(destination) : null;
				if (running != null)
				{
					operation = running;
					OperationChanged?.Invoke(running);
				}
				if (input != null)
				{
					using var stdin = process.StandardInput;
					stdin.Write(input);
				}
				if (copy != null) copy.GetAwaiter().GetResult();
				else lastResult = text.GetAwaiter().GetResult();
				process.WaitForExit();
			}
			catch (IOException) when (running != null)
			{
				// Killing Git can close stdin while a filter is still receiving input.
				running.Finish();
				if (!running.Canceled) throw;
				process.WaitForExit();
			}
			finally
			{
				if (running != null)
				{
					running.Finish();
					operation = null;
					OperationChanged?.Invoke(null);
				}
			}
			if (running?.Canceled == true)
			{
				lastResult = "";
				lastError = $"Git {name} canceled.";
				OperationCanceled?.Invoke(name);
				StdWarningCallback?.Invoke(lastError);
				return -1;
			}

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
