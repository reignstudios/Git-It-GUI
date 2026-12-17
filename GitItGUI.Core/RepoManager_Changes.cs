using System;
using System.IO;
using System.Linq;
using GitCommander;
using System.Collections.Generic;
using System.Text;

namespace GitItGUI.Core
{
	public enum SyncMergeResults
	{
		Succeeded,
		Conflicts,
		Error
	}

	public class PreviewImageData : IDisposable
	{
		public bool isMergeDiff;
		public string imageExt;
		public Stream oldImage, newImage;
		public StreamReader oldImageReader, newImageReader;

		public void Dispose()
		{
			if (oldImageReader != null)
			{
				oldImageReader.Dispose();
				oldImageReader = null;
			}

			if (oldImage != null)
			{
				oldImage.Dispose();
				oldImage = null;
			}

			if (newImageReader != null)
			{
				newImageReader.Dispose();
				newImageReader = null;
			}

			if (newImage != null)
			{
				newImage.Dispose();
				newImage = null;
			}
		}
	}

	public partial class RepoManager
	{
		// Publish complete snapshots for the UI without blocking on the worker.
		private volatile FileState[] fileStates = [];
		private bool isSyncMode;

		private bool RefreshChanges()
		{
			try
			{
				if (watcher?.NeedsRestart == true)
				{
					StopWatching();
					StartWatching();
				}
				// Clear before scanning so a concurrent notification survives for the next activation.
				watcher?.Reset();
				if (!repository.GetFileStates(out var states, out var head, AppManager.settings.showLFSTags)) throw new Exception(repository.lastError);
				fileStates = states;
				headStatus = head;
				return true;
			}
			catch (Exception e)
			{
				DebugLog.LogError("ChangesManager.Refresh Failed: " + e.Message);
				return false;
			}
		}

		public FileState[] GetFileStates() => (FileState[])fileStates.Clone();
		public bool FilesAreStaged() => fileStates.Any(file => file.IsStaged());
		public bool FilesAreUnstaged() => fileStates.Any(file => file.IsUnstaged());

		private bool SmudgeFile(string filename, StreamReader reader)
		{
			// smudge lfs ptr (aka convert ptr to data)
			var stream = reader.BaseStream;
			if (Tools.IsGitLFSPtr(reader, out string ptr))
			{
				stream.SetLength(0);
				if (!repository.lfs.SmudgeFile(ptr, stream))
				{
					DebugLog.LogError("Failed to smudge file: " + filename);
					return false;
				}
			}
					
			return true;
		}

		private bool SaveOriginalFile(string filename, StreamReader reader, bool fromIndex = false)
		{
			var stream = reader.BaseStream;

			// save data to stream
			if (!repository.SaveOriginalFile(filename, stream, fromIndex)) return false;
			if (stream.Length == 0) return false;
			stream.Position = 0;
					
			return SmudgeFile(filename, reader);
		}

		private bool SaveConflictedFile(string filename, FileConflictSources source, StreamReader reader)
		{
			var stream = reader.BaseStream;

			// save data to stream
			if (!repository.SaveConflictedFile(filename, source, stream)) return false;
			if (stream.Length == 0) return false;
			stream.Position = 0;
				
			return SmudgeFile(filename, reader);
		}

		internal static string FormatDiff(string diff)
		{
			// Only headers start at column zero. Text inside a hunk has a diff prefix.
			using var reader = new StringReader(diff);
			var result = new StringBuilder();
			bool inHunk = false;
			while (reader.ReadLine() is string line)
			{
				if (line.StartsWith("@@ -", StringComparison.Ordinal))
				{
					if (inHunk) result.AppendLine().AppendLine("### ----------- SECTION ----------- ###");
					inHunk = true;
				}
				else if (inHunk && !line.StartsWith('\\')) result.AppendLine(line);
			}
			return inHunk ? result.ToString() : diff;
		}

		public object GetQuickViewData(FileState fileState, bool allowUncommonImageTypes, bool staged)
		{
			lock (this)
			{
				PreviewImageData image = null;

				try
				{
					if (fileState.isSubmodule) return "<< Submodule >>";
					string fullPath = Path.Combine(repository.repoPath, fileState.filename);
					bool exists = File.Exists(fullPath);
					bool deleted = fileState.HasState(staged ? FileStates.DeletedFromIndex : FileStates.DeletedFromWorkdir);
					bool added = staged ? fileState.HasState(FileStates.NewInIndex) : fileState.isUntracked;
					if (!exists && !deleted && !staged) return "<< File Doesn't Exist >>";

					// check if binary file
					if (!deleted && (exists ? Tools.IsBinaryFileData(fullPath) : Tools.IsSupportedImageFile(fullPath, allowUncommonImageTypes)))
					{
						// validate is supported image
						if (!Tools.IsSupportedImageFile(fullPath, allowUncommonImageTypes)) return "<< Binary File >>";

						// load new/ours image data
						image = new PreviewImageData();
						image.imageExt = Path.GetExtension(fileState.filename).ToLower();
						if (fileState.HasState(FileStates.Conflicted))
						{
							image.isMergeDiff = true;
							image.newImage = new MemoryStream();
							image.newImageReader = new StreamReader(image.newImage);
							if (SaveConflictedFile(fileState.filename, FileConflictSources.Ours, image.newImageReader))
							{
								image.newImage.Position = 0;
							}
							else
							{
								image.newImageReader.Dispose();
								image.newImage.Dispose();
								image.newImage = null;
								image.newImageReader = null;
							}
						}
						else if (staged)
						{
							image.newImage = new MemoryStream();
							image.newImageReader = new StreamReader(image.newImage);
							if (!SaveOriginalFile(fileState.filename, image.newImageReader, true))
								throw new IOException("Could not read the staged image.");
							image.newImage.Position = 0;
						}
						else
						{
							image.newImage = File.OpenRead(fullPath);
						}

						// load old/theirs image data
						if (added) return image;
						if (fileState.HasState(FileStates.Conflicted))
						{
							image.oldImage = new MemoryStream();
							image.oldImageReader = new StreamReader(image.oldImage);
							if (SaveConflictedFile(fileState.filename, FileConflictSources.Theirs, image.oldImageReader))
							{
								image.oldImage.Position = 0;
							}
							else
							{
								image.oldImageReader.Dispose();
								image.oldImage.Dispose();
								image.oldImage = null;
								image.oldImageReader = null;
							}
						}
						else
						{
							image.oldImage = new MemoryStream();
							image.oldImageReader = new StreamReader(image.oldImage);
							if (SaveOriginalFile(staged ? fileState.originalFilename ?? fileState.filename : fileState.filename, image.oldImageReader, !staged))
							{
								image.oldImage.Position = 0;
							}
							else
							{
								image.oldImageReader.Dispose();
								image.oldImage.Dispose();
								image.oldImage = null;
								image.oldImageReader = null;
							}
						}
						
						return image;
					}

					// check for text types diffs
					if (!fileState.HasState(FileStates.Conflicted) && (staged || !fileState.isUntracked))
					{
						pauseGitCommanderStdWrites = true;
						if (!repository.GetDiff(fileState.filename, out string diff, staged, staged ? fileState.originalFilename : null))
							throw new Exception(repository.lastError);
						pauseGitCommanderStdWrites = false;
						return FormatDiff(diff);
					}

					// return text
					else if (!fileState.HasState(FileStates.Unreadable))
					{
						return File.ReadAllText(fullPath);
					}
					else
					{
						DebugLog.LogError("Unsuported FileStatus: " + fileState.filename);
						return null;
					}
				}
				catch (Exception e)
				{
					pauseGitCommanderStdWrites = false;
					DebugLog.LogError("Failed to refresh quick view: " + e.Message);
					if (image != null) image.Dispose();
					return e;
				}
			}
		}

		public bool DeleteUntrackedUnstagedFile(FileState fileState, bool refresh)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!fileState.isUntracked) return false;
					string filePath = Path.Combine(repository.repoPath, fileState.filename);
					if (File.Exists(filePath)) File.Delete(filePath);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to delete item: " + e.Message);
					success = false;
				}

				if (refresh) Refresh();
				return success;
			}
		}

		public bool DeleteUntrackedUnstagedFiles(List<FileState> fileStates, bool refresh)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					foreach (var fileState in fileStates)
					{
						if (!fileState.isUntracked)
						{
							DebugLog.LogWarning("This file is tracked (skipping): " + fileState.filename);
							continue;
						}

						string filePath = Path.Combine(repository.repoPath, fileState.filename);
						if (File.Exists(filePath)) File.Delete(filePath);
					}
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to delete item: " + e.Message);
					success = false;
				}

				if (refresh) Refresh();
				return success;
			}
		}

		public bool DeleteUntrackedUnstagedFiles(bool refresh)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					foreach (var fileState in fileStates)
					{
						if (!fileState.isUntracked) continue;
						string filePath = Path.Combine(repository.repoPath, fileState.filename);
						if (File.Exists(filePath)) File.Delete(filePath);
					}
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to delete item: " + e.Message);
					success = false;
				}

				if (refresh) Refresh();
				return success;
			}
		}

		public bool StageFile(FileState fileState, bool refresh)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!repository.Stage(fileState.filename)) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to stage item: " + e.Message);
					success = false;
				}

				if (refresh) Refresh();
				return success;
			}
		}

		public bool StageFileList(List<FileState> fileStates, bool refresh)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					foreach (var fileState in fileStates)
					{
						if (!repository.Stage(fileState.filename)) throw new Exception(repository.lastError);
					}
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to stage items: " + e.Message);
					success = false;
				}

				if (refresh) Refresh();
				return success;
			}
		}

		public bool StageAllFiles(bool refresh)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!repository.StageAll()) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to stage item: " + e.Message);
					success = false;
				}

				if (refresh) Refresh();
				return success;
			}
		}

		public bool UnstageFile(FileState fileState, bool refresh)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!repository.Unstage(fileState.filename, fileState.HasState(FileStates.RenamedInIndex) ? fileState.originalFilename : null)) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to unstage item: " + e.Message);
					success = false;
				}

				if (refresh) Refresh();
				return success;
			}
		}

		public bool UnstageFileList(List<FileState> fileStates, bool refresh)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					foreach (var fileState in fileStates)
					{
						if (!repository.Unstage(fileState.filename, fileState.HasState(FileStates.RenamedInIndex) ? fileState.originalFilename : null)) throw new Exception(repository.lastError);
					}
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to unstage items: " + e.Message);
					success = false;
				}

				if (refresh) Refresh();
				return success;
			}
		}

		public bool UnstageAllFiles(bool refresh)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!repository.UnstageAll()) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to unstage item: " + e.Message);
					success = false;
				}

				if (refresh) Refresh();
				return success;
			}
		}

		public bool RevertAll()
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!repository.RevertAllChanges()) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to reset: " + e.Message);
					success = false;
				}

				Refresh();
				return success;
			}
		}

		public bool RevertFile(FileState fileState)
		{
			lock (this)
			{
				if (!fileState.HasState(FileStates.ModifiedInWorkdir | FileStates.DeletedFromWorkdir | FileStates.TypeChangeInWorkdir))
				{
					DebugLog.LogError("This file is not modified or deleted: " + fileState.filename);
					return false;
				}

				bool success = true;
				try
				{
					if (!repository.RevertFile(fileState.filename)) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to reset file: " + e.Message);
					success = false;
				}

				Refresh();
				return success;
			}
		}

		public bool RevertFileList(List<FileState> fileStates)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					foreach (var fileState in fileStates)
					{
						if (!fileState.HasState(FileStates.ModifiedInWorkdir | FileStates.DeletedFromWorkdir | FileStates.TypeChangeInWorkdir))
						{
							DebugLog.LogWarning("This file is not modified or deleted (skipping): " + fileState.filename);
							continue;
						}

						if (!repository.RevertFile(fileState.filename)) throw new Exception(repository.lastError);
					}
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to reset file: " + e.Message);
					success = false;
				}

				Refresh();
				return success;
			}
		}

		public bool CommitStagedChanges(string commitMessage, bool refresh = true)
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!repository.Commit(commitMessage)) throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to commit: " + e.Message);
					success = false;
				}

				if (refresh) Refresh();
				return success;
			}
		}

		public bool Fetch()
		{
			lock (this)
			{
				try
				{
					if (activeBranch.isTracking)
					{
						if (!repository.Fetch()) throw new Exception(repository.lastError);
					}
					else if (activeBranch.isRemote)
					{
						if (!repository.Fetch(activeBranch.remoteState.name, activeBranch.name)) throw new Exception(repository.lastError);
					}
					else
					{
						DebugLog.LogError("Cannot fetch local only branch");
						return false;
					}

					return true;
				}
				catch (Exception e)
				{
					DebugLog.LogError("Fetch error: " + e.Message);
					return false;
				}
			}
		}

		public bool Fetch(BranchState branch)
		{
			lock (this)
			{
				try
				{
					if (branch.fullname == activeBranch.fullname)
					{
						if (!repository.Fetch()) throw new Exception(repository.lastError);
					}
					else if (branch.isRemote)
					{
						if (!repository.Fetch(branch.remoteState.name, branch.name)) throw new Exception(repository.lastError);
					}
					else
					{
						DebugLog.LogError("Cannot fetch local only branch");
						return false;
					}

					return true;
				}
				catch (Exception e)
				{
					DebugLog.LogError("Fetch error: " + e.Message);
					return false;
				}
			}
		}

		public SyncMergeResults Pull()
		{
			lock (this)
			{
				var result = SyncMergeResults.Error;

				try
				{
					if (!activeBranch.isTracking)
					{
						DebugLog.LogWarning("Branch is not tracking a remote!");
						return SyncMergeResults.Error;
					}
				
					// pull changes
					result = repository.Pull() ? SyncMergeResults.Succeeded : SyncMergeResults.Error;
					result = ConflictsExist() ? SyncMergeResults.Conflicts : result;
				
					if (result == SyncMergeResults.Conflicts) DebugLog.LogWarning("Merge failed, conflicts exist (please resolve)");
					else if (result == SyncMergeResults.Succeeded) DebugLog.Log("Pull Succeeded!");
					else DebugLog.Log("Pull Error!");
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to pull: " + e.Message);
					result = SyncMergeResults.Error;
				}
			
				if (!isSyncMode) Refresh();
				return result;
			}
		}

		public bool Push()
		{
			lock (this)
			{
				bool success = true;
				try
				{
					if (!activeBranch.isTracking)
					{
						DebugLog.LogWarning("Branch is not tracking a remote!");
						return false;
					}
				
					if (repository.Push()) DebugLog.Log("Push Succeeded!");
					else throw new Exception(repository.lastError);
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to push: " + e.Message);
					success = false;
				}
			
				if (!isSyncMode) Refresh();
				return success;
			}
		}

		public SyncMergeResults Sync()
		{
			lock (this)
			{
				isSyncMode = true;
				var result = Pull();
				bool pushPass = false;
				if (result == SyncMergeResults.Succeeded) pushPass = Push();
				isSyncMode = false;
			
				if (result != SyncMergeResults.Succeeded || !pushPass) DebugLog.LogError("Failed to Sync changes");
				else DebugLog.Log("Sync succeeded!");
			
				Refresh();
				return result == SyncMergeResults.Succeeded && !pushPass ? SyncMergeResults.Error : result;
			}
		}

		public bool ConflictsExist()
		{
			lock (this)
			{
				try
				{
					bool yes;
					if (!repository.ConflitedExist(out yes)) throw new Exception(repository.lastError);
					return yes;
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to get file conflicts: " + e.Message);
					return false;
				}
			}
		}

		public bool ConflictsExistQuick() => fileStates.Any(file => file.HasState(FileStates.Conflicted));
		public bool ChangesExist() => fileStates.Length != 0;

		public bool CompletedMergeCommitPending()
		{
			lock (this)
			{
				try
				{
					bool yes;
					if (!repository.CompletedMergeCommitPending(out yes)) throw new Exception(repository.lastError);
					return yes;
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to check for pending merge commit: " + e.Message);
					return false;
				}
			}
		}

		public bool SaveCommitMessage(string message)
		{
			lock (this)
			{
				try
				{
					using (var stream = new FileStream(Path.Combine(repository.gitDirectory, "GITGUI_MSG"), FileMode.Create, FileAccess.Write, FileShare.None))
					using (var writer = new StreamWriter(stream))
					{
						writer.Write(message);
					}
					
					return true;
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to save commit msg history: " + e.Message);
					return false;
				}
			}
		}

		public bool LoadCommitMessage(out string message)
		{
			lock (this)
			{
				try
				{
					string filename = Path.Combine(repository.gitDirectory, "GITGUI_MSG");
					if (!File.Exists(filename))
					{
						message = null;
						return false;
					}

					message = File.ReadAllText(filename);
					return true;
				}
				catch (Exception e)
				{
					DebugLog.LogError("Failed to load commit message: " + e.Message);
					message = null;
					return false;
				}
			}
		}
	}
}
