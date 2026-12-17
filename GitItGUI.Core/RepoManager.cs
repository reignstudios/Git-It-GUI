using GitCommander;
using System;
using System.IO;
using System.Text.RegularExpressions;

namespace GitItGUI.Core
{
	/// <summary>
	/// Primary git manager
	/// </summary>
	public partial class RepoManager : IDisposable
	{
		public delegate void RepoRefreshedCallbackMethod(bool isQuickRefresh);
		public event RepoRefreshedCallbackMethod RepoRefreshedCallback;
		public bool disableRepoRefreshedCallback;
		
		public bool isOpen {get; private set;}

		public bool lfsEnabled {get; private set;}

		public bool signatureIsLocal {get; private set;}
		public string signatureName {get; private set;}
		public string signatureEmail {get; private set;}

		public Repository repository {get; private set;}
		private bool pauseGitCommanderStdWrites;
		public RepositoryWorker dispatcher { get; }
		public event Action<string> CommandStarted, CommandOutput;
		public event Action<string> TerminalOutput
		{
			add { CommandStarted += value; CommandOutput += value; }
			remove { CommandStarted -= value; CommandOutput -= value; }
		}
		public string CanceledCommand { get; private set; }
		/// <summary>The first failure of the operation the worker is running or has just finished.</summary>
		public string LastError { get; private set; }
		private volatile bool disposing;
		private volatile RepositoryWatcher watcher;
		public bool HasPendingFileChanges => watcher?.HasChanges == true;
		public void UpdateWatching()
		{
			dispatcher.InvokeAsync(() =>
			{
				if (!AppManager.settings.autoRefreshChanges) StopWatching();
				else if (isOpen && watcher == null) StartWatching();
			});
		}

		private void StopWatching()
		{
			watcher?.Dispose();
			watcher = null;
		}

		private void StartWatching()
		{
			if (!AppManager.settings.autoRefreshChanges || watcher != null) return;
			try
			{
				watcher = new RepositoryWatcher(repository.repoPath, repository.gitDirectory);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException
				or ArgumentException or System.ComponentModel.Win32Exception)
			{
				DebugLog.LogWarning($"File notifications unavailable; use manual refresh. {ex.Message}");
			}
		}

		public RepoManager()
		{
			// create git commander object
			repository = new Repository();
			repository.RunExeDebugLineCallback += DebugLog_RunExeDebugLineCallback;
			repository.StdCallback += DebugLog_StdCallback;
			repository.StdWarningCallback += DebugLog_StdWarningCallback;
			repository.StdErrorCallback += DebugLog_StdErrorCallback;

			// add custom error codes to git commander
			if (AppManager.settings.customErrorCodes != null)
			{
				foreach (var code in AppManager.settings.customErrorCodes.errorCodes)
				{
					repository.AddErrorCode(code);
				}
			}
			dispatcher = new RepositoryWorker();
			dispatcher.Starting += () => CanceledCommand = LastError = null;
			repository.OperationCanceled += command => CanceledCommand = command;
			repository.OperationChanged += operation =>
			{
				if (disposing && operation != null) StopTransfer(operation);
			};
		}

		private static void StopTransfer(Repository.GitOperation operation)
		{
			try { operation.Cancel(); }
			catch (Exception ex) { DebugLog.LogWarning(ex.Message); }
		}

		public void Dispose()
		{
			if (repository == null) return;
			// A background preview can still be waiting on an LFS smudge. Cover
			// both an active transfer and one starting while the queue drains.
			disposing = true;
			StopRemoteCheck();
			if (repository.CurrentOperation is { } operation) StopTransfer(operation);
			// Drain operations before taking the lock they need.
			dispatcher.Dispose();
			lock (this)
			{
				StopRemoteCheck();
				StopWatching();
				isOpen = false;

				if (repository != null)
				{
					repository.Close();

					// un-bind terminal callbacks
					repository.RunExeDebugLineCallback -= DebugLog_RunExeDebugLineCallback;
					repository.StdCallback -= DebugLog_StdCallback;
					repository.StdWarningCallback -= DebugLog_StdWarningCallback;
					repository.StdErrorCallback -= DebugLog_StdErrorCallback;

					repository = null;
				}
			}
		}

		private void DebugLog_RunExeDebugLineCallback(string line)
		{
			CommandStarted?.Invoke(line);
			DebugLog.Log(line);
		}

		private void DebugLog_StdCallback(string line)
		{
			if (pauseGitCommanderStdWrites) return;
			CommandOutput?.Invoke(line);
			DebugLog.Log(line);
		}

		private void DebugLog_StdWarningCallback(string line)
		{
			CommandOutput?.Invoke("WARNING: " + line);
			DebugLog.LogWarning(line);
		}

		private void DebugLog_StdErrorCallback(string line)
		{
			CommandOutput?.Invoke("ERROR: " + line);
			DebugLog.LogError(line);
		}

		// Report failures through here so a popup can quote Git instead of a generic
		// sentence. Later errors in the same operation are usually consequences.
		private void LogError(string message) => LogError(message, repository?.lastError);

		private void LogError(string message, string gitError)
		{
			LastError ??= !string.IsNullOrEmpty(gitError) && message.EndsWith(gitError, StringComparison.Ordinal) ? gitError : message;
			DebugLog.LogError(message);
		}

		/// <summary>
		/// Use to open an existing repo
		/// </summary>
		/// <param name="repoPath">Path to git repo</param>
		/// <returns>True if succeeded</returns>
		public bool Open(string repoPath, bool checkForSettingErros = false)
		{
			lock (this)
			{
				isOpen = false;

				// unload repo
				if (string.IsNullOrEmpty(repoPath))
				{
					StopRemoteCheck();
					StopWatching();
					repository.Close();
					return true;
				}

				bool isRefreshMode = repoPath == repository.repoPath;
				if (!isRefreshMode || !AppManager.settings.autoRefreshChanges) StopWatching();
			
				try
				{
					// load repo
					if (isRefreshMode) repository.Close();
					if (!repository.Open(repoPath)) throw new Exception(repository.lastError);
					repoPath = repository.repoPath;
				
					// check for git lfs
					lfsEnabled = repository.lfs.isEnabled;

					if (!isRefreshMode && !File.Exists(Path.Combine(repoPath, ".gitignore")))
						DebugLog.LogWarning("No .gitignore file exists in this repository.");
				
					// add repo to history
					AppManager.AddRepoToHistory(repoPath);

					// non-refresh checks
					if (!isRefreshMode)
					{
						// get signature
						string sigName, sigEmail;
						if (repository.GetSignature(SignatureLocations.Local, out sigName, out sigEmail))
						{
							signatureName = sigName;
							signatureEmail = sigEmail;
							signatureIsLocal = true;
							if (string.IsNullOrEmpty(sigName) || string.IsNullOrEmpty(sigEmail))
							{
								if (repository.GetSignature(SignatureLocations.Any, out sigName, out sigEmail))
								{
									signatureName = sigName;
									signatureEmail = sigEmail;
									signatureIsLocal = false;
								}
								else
								{
									signatureName = "<< ERROR >>";
									signatureEmail = "<< ERROR >>";
									signatureIsLocal = false;
								}
							}
						}
						else
						{
							signatureName = "<< ERROR >>";
							signatureEmail = "<< ERROR >>";
							signatureIsLocal = false;
						}

						if (checkForSettingErros)
						{
							if (string.IsNullOrEmpty(sigName) || string.IsNullOrEmpty(sigEmail))
							{
								DebugLog.LogWarning("Credentials not set, please go to the settings tab!");
							}
						}

						// The repository is still usable without its submodules, e.g. when offline.
						if (!repository.InitMissingSubmodules())
							DebugLog.LogWarning("Could not download submodules: " + repository.lastError);
					}
				}
				catch (Exception e)
				{
					LogError("RepoManager.OpenRepo Failed: " + e.Message, e.Message);
					StopWatching();
					repository.Close();
					return false;
				}
			
				StartWatching();
				if (!RefreshBranches(isRefreshMode) || !RefreshChanges())
				{
					StopWatching();
					return false;
				}

				CheckRemote();
				isOpen = true;
			}

			// finish
			if (!disableRepoRefreshedCallback && RepoRefreshedCallback != null) RepoRefreshedCallback(false);
			return true;
		}

		public bool Close()
		{
			return Open(null);
		}

		public bool Refresh()
		{
			lock (this) return Open(repository.repoPath);
		}

		public bool QuickRefresh()
		{
			lock (this)
			{
				if (!isOpen) throw new Exception("Repo not open!");

				var before = headStatus;
				bool result = RefreshChanges();
				// A commit, checkout, fetch or pull made elsewhere (e.g. in a terminal) also
				// moved branches. Re-read those and ask the server about the new commits.
				if (result && headStatus != before) return Refresh();
				if (!disableRepoRefreshedCallback && RepoRefreshedCallback != null) RepoRefreshedCallback(true);
				return result;
			}
		}

		public bool AddFirstAutoCommit()
		{
			lock (this)
			{
				try
				{
					string ignore = Path.Combine(repository.repoPath, ".gitignore");
					if (!File.Exists(ignore)) File.WriteAllText(ignore, "");
					if (!repository.Stage(".gitignore")) throw new Exception(repository.lastError);
					if (!repository.Commit("First Commit! (Auto generated by Git-It-GUI)", ".gitignore")) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					LogError("Initial commit error: " + e.Message);
					return false;
				}

				Refresh();
				return true;
			}
		}

		public bool Clone(string url, string destination, out string repoPath)
		{
			lock (this)
			{
				try
				{
					// clone
					if (!repository.Clone(url, destination, out repoPath)) throw new Exception(repository.lastError);
					repoPath = Path.Combine(destination, repoPath);
					return true;
				}
				catch (Exception e)
				{
					LogError("Clone error: " + e.Message);
					repoPath = null;
					return false;
				}
			}
		}

		public bool Create(string repoPath)
		{
			lock (this)
			{
				try
				{
					if (!Directory.Exists(repoPath)) Directory.CreateDirectory(repoPath);
					if (!repository.Init(repoPath)) throw new Exception(repository.lastError);
					return true;
				}
				catch (Exception e)
				{
					LogError("Clone error: " + e.Message);
					repoPath = null;
					return false;
				}
			}
		}

		public bool UpdateSignature(string name, string email, SignatureLocations location)
		{
			lock (this)
			{
				try
				{
					// remove local sig
					if (signatureIsLocal && location == SignatureLocations.Global) repository.RemoveSettings(SignatureLocations.Local, "user");

					// update sig
					if (!repository.SetSignature(location, name, email)) throw new Exception(repository.lastError);
					signatureName = name;
					signatureEmail = email;
					signatureIsLocal = location == SignatureLocations.Local;
					return true;
				}
				catch (Exception e)
				{
					LogError("Update Signature: " + e.Message);
					return false;
				}
			}
		}
		
		public bool AddGitLFSSupport(bool addLFSDefaultExts)
		{
			lock (this)
			{
				// check if already init
				if (lfsEnabled)
				{
					DebugLog.LogWarning("Git LFS already enabled on repo");
					return false;
				}

				try
				{
					// init git lfs
					if (!repository.lfs.Install()) throw new Exception(repository.lastError);

					// add attr file if it doesn't exist
					string gitattributesPath = Path.Combine(repository.repoPath, ".gitattributes");
					if (!File.Exists(gitattributesPath))
					{
						using (var writer = File.CreateText(gitattributesPath))
						{
							// this will be an empty file...
						}
					}

					// add default ext to git lfs
					if (addLFSDefaultExts && AppManager.defaultGitLFS_Exts != null && AppManager.defaultGitLFS_Exts.Count != 0)
					{
						if (!repository.lfs.Track(AppManager.defaultGitLFS_Exts)) throw new Exception(repository.lastError);
					}

					// finish
					lfsEnabled = true;
				}
				catch (Exception e)
				{
					LogError("Add Git-LFS Error: " + e.Message);
					return false;
				}
			
				return true;
			}
		}

		public bool RemoveGitLFSSupport(bool rebase)
		{
			lock (this)
			{
				// check if not init
				if (!lfsEnabled)
				{
					DebugLog.LogWarning("Git LFS is not enabled on repo");
					return false;
				}

				try
				{
					// untrack lfs filters
					string gitattributesPath = Path.Combine(repository.repoPath, ".gitattributes");
					if (File.Exists(gitattributesPath))
					{
						string data = File.ReadAllText(gitattributesPath);
						var values = Regex.Matches(data, @"(\*\..*)? filter=lfs diff=lfs merge=lfs");
						foreach (Match value in values)
						{
							if (value.Groups.Count != 2) continue;
							if (!repository.lfs.Untrack(value.Groups[1].Value)) throw new Exception(repository.lastError);
						}
					}

					// remove lfs repo files
					if (!repository.lfs.Uninstall()) throw new Exception(repository.lastError);

					string lfsHookFile = Path.Combine(repository.repoPath, ".git", "hooks", "pre-push");
					if (File.Exists(lfsHookFile)) File.Delete(lfsHookFile);

					string lfsFolder = Path.Combine(repository.repoPath, ".git", "lfs");
					if (Directory.Exists(lfsFolder)) Directory.Delete(lfsFolder, true);
					
					// rebase repo
					if (rebase)
					{
						// TODO
					}

					// finish
					lfsEnabled = false;
				}
				catch (Exception e)
				{
					LogError("Remove Git-LFS Error: " + e.Message);
					Environment.Exit(0);// quit for safety as application should restart
					return false;
				}
			
				return true;
			}
		}

		public int UnpackedObjectCount(out string size)
		{
			lock (this)
			{
				try
				{
					int count;
					if (!repository.UnpackedObjectCount(out count, out size)) throw new Exception(repository.lastError);
					return count;
				}
				catch (Exception e)
				{
					LogError("Failed UnpackedObjectCount: " + e.Message);
				}

				size = null;
				return -1;
			}
		}

		public void Optimize()
		{
			lock (this)
			{
				try
				{
					if (!repository.GarbageCollect()) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					LogError("Failed to gc: " + e.Message);
				}
			}
		}

		public int UnusedLFSFiles(out string size)
		{
			lock (this)
			{
				try
				{
					int count;
					if (!repository.lfs.PruneObjectCount(out count, out size)) throw new Exception(repository.lastError);
					return count;
				}
				catch (Exception e)
				{
					LogError("Failed PruneObjectCount: " + e.Message);
				}

				size = null;
				return -1;
			}
		}

		public void PruneLFSFiles()
		{
			lock (this)
			{
				try
				{
					if (!repository.lfs.Prune()) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					LogError("Failed to prune lfs files: " + e.Message);
				}
			}
		}

		public bool OpenFile(string filePath)
		{
			try
			{
				string path = Path.Combine(repository.repoPath, filePath);
				if (!File.Exists(path) && !Directory.Exists(path)) return false;

				Tools.OpenPath(path);
				return true;
			}
			catch (Exception ex)
			{
				LogError("Failed to open file: " + ex.Message);
			}

			return false;
		}

		public bool OpenFileLocation(string filePath)
		{
			try
			{
				string path = Path.Combine(repository.repoPath, filePath);
				if (!File.Exists(path) && !Directory.Exists(path)) return false;

				Tools.OpenPath(path, reveal: true);
				return true;
			}
			catch (Exception ex)
			{
				LogError("Failed to open folder location: " + ex.Message);
			}

			return false;
		}
	}
}
