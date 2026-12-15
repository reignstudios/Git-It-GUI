using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using GitCommander;
using System.Collections.Generic;
using System.Text;

namespace GitItGUI.Core
{
	public enum MergeFileResults
	{
		Error,
		Cancel,
		UseTheirs,
		KeepMine,
		RunMergeTool
	}

	public enum MergeFileAcceptedResults
	{
		Yes,
		No
	}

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
		public delegate bool AskUserToResolveConflictedFileCallbackMethod(FileState fileState, bool isBinaryFile, out MergeFileResults result);
		public event AskUserToResolveConflictedFileCallbackMethod AskUserToResolveConflictedFileCallback;

		public delegate bool AskUserIfTheyAcceptMergedFileCallbackMethod(FileState fileState, out MergeFileAcceptedResults result);
		public event AskUserIfTheyAcceptMergedFileCallbackMethod AskUserIfTheyAcceptMergedFileCallback;

		// Publish complete snapshots. The UI must be able to read the last one while
		// the repository worker is waiting for a conflict dialog to return.
		private volatile FileState[] fileStates = [];
		private bool isSyncMode;

		private bool RefreshChanges()
		{
			try
			{
				FileState[] states;
				if (!repository.GetFileStates(out states, AppManager.settings.showLFSTags)) throw new Exception(repository.lastError);
				fileStates = states;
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

		private bool SaveOriginalFile(string filename, out string savedFilename)
		{
			// save data to file
			if (!repository.SaveOriginalFile(filename, out savedFilename)) return false;
			string fullPathOrig = Path.Combine(repository.repoPath, savedFilename);
			
			// check for lfs ptr
			string ptr = null;
			using (var stream = new FileStream(fullPathOrig, FileMode.Open, FileAccess.Read, FileShare.None))
			using (var reader = new StreamReader(stream))
			{
				if (!Tools.IsGitLFSPtr(reader, out ptr)) ptr = null;
			}

			// smudge lfs ptr (aka convert ptr to data)
			if (ptr != null && !repository.lfs.SmudgeFile(ptr, savedFilename))
			{
				DebugLog.LogError("Failed to smudge file: " + filename);
				return false;
			}
					
			return true;
		}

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

		public bool ResolveAllConflicts()
		{
			lock (this)
			{
				foreach (var fileState in fileStates)
				{
					if (fileState.HasState(FileStates.Conflicted) && !ResolveConflict(fileState, false))
					{
						DebugLog.LogError("Resolve conflict failed (aborting pending)");
						Refresh();
						return false;
					}
				}

				Refresh();
				return true;
			}
		}
		
		public bool ResolveConflict(FileState file, bool refresh = true)
		{
			lock (this)
			{
				if (!file.HasState(FileStates.Conflicted) || file.isSubmodule) return false;
				string ours = null, theirs = null, mergeBase = null;
				try
				{
					string path = file.filename;
					if (file.conflictType == FileConflictTypes.DeletedByBoth)
						return repository.RemoveFile(path);

					// Only a both-modified text conflict has all three stages for a merge tool.
					bool chooseSide = file.conflictType != FileConflictTypes.Changes;
					if (!chooseSide)
					{
						if (!repository.SaveConflictedFile(path, FileConflictSources.Ours, out ours) ||
							!repository.SaveConflictedFile(path, FileConflictSources.Theirs, out theirs))
							throw new IOException(repository.lastError);
						chooseSide = Tools.IsBinaryFileData(ours) || Tools.IsBinaryFileData(theirs);
					}
					if (AskUserToResolveConflictedFileCallback == null ||
						!AskUserToResolveConflictedFileCallback(file, chooseSide, out var choice)) return false;

					switch (choice)
					{
						case MergeFileResults.KeepMine:
							if (file.conflictType is FileConflictTypes.DeletedByUs or FileConflictTypes.AddedByThem)
								return repository.RemoveFile(path);
							if (!repository.CheckoutConflictedFile(path, FileConflictSources.Ours)) return false;
							break;
						case MergeFileResults.UseTheirs:
							if (file.conflictType is FileConflictTypes.DeletedByThem or FileConflictTypes.AddedByUs)
								return repository.RemoveFile(path);
							if (!repository.CheckoutConflictedFile(path, FileConflictSources.Theirs)) return false;
							break;
						case MergeFileResults.RunMergeTool when !chooseSide:
							// Stage 1 is the common ancestor; removing markers would concatenate both sides.
							if (!repository.SaveConflictedFile(path, FileConflictSources.Base, out mergeBase))
								throw new IOException(repository.lastError);
							if (!RunMergeTool(file, ours, mergeBase, theirs)) return false;
							break;
						default:
							return false;
					}
					return repository.Stage(path);
				}
				catch (Exception ex)
				{
					DebugLog.LogError("Failed to resolve file: " + ex.Message);
					return false;
				}
				finally
				{
					foreach (var temp in new[] { ours, theirs, mergeBase })
						if (temp != null) File.Delete(temp);
					if (refresh) Refresh();
				}
			}
		}

		private bool RunMergeTool(FileState file, string ours, string mergeBase, string theirs)
		{
			if (!AppManager.isMergeToolInstalled) throw new InvalidOperationException("No merge tool installed.");
			static byte[] Hash(string path)
			{
				using var stream = File.OpenRead(path);
				return SHA256.HashData(stream);
			}
			var initial = Hash(mergeBase);
			var info = new ProcessStartInfo(AppManager.mergeToolPath);
			string[] args = AppManager.settings.mergeDiffTool switch
			{
				MergeDiffTools.P4Merge => [mergeBase, ours, theirs, mergeBase],
				MergeDiffTools.kDiff3 => [mergeBase, ours, theirs, "-o", mergeBase],
				_ => [ours, mergeBase, theirs]
			};
			foreach (string arg in args) info.ArgumentList.Add(arg);
			using var process = Process.Start(info);
			process.WaitForExit();
			if (process.ExitCode != 0) return false;
			if (initial.SequenceEqual(Hash(mergeBase)))
			{
				return AskUserIfTheyAcceptMergedFileCallback != null &&
					AskUserIfTheyAcceptMergedFileCallback(file, out var answer) && answer == MergeFileAcceptedResults.Yes;
			}
			File.Copy(mergeBase, Path.Combine(repository.repoPath, file.filename), true);
			return true;
		}

		public bool OpenDiffTool(FileState fileState)
		{
			// validate diff/merge tool installed
			if (string.IsNullOrEmpty(AppManager.mergeToolPath))
			{
				DebugLog.LogError("Diff/Merge tool not selected in app settings. OpenDiffTool failed");
				return false;
			}

			lock (this)
			{
				string fullPath = Path.Combine(repository.repoPath, fileState.filename);
				string fullPathOurs = null, fullPathTheirs = null, fullPathOrig = null;
				void DeleteTempDiffFiles()
				{
					if (File.Exists(fullPathOurs)) File.Delete(fullPathOurs);
					if (File.Exists(fullPathTheirs)) File.Delete(fullPathTheirs);
					if (File.Exists(fullPathOrig)) File.Delete(fullPathOrig);
				}

				try
				{
					// validate state
					if ((!fileState.HasState(FileStates.ModifiedInIndex) && !fileState.HasState(FileStates.ModifiedInWorkdir)) && !fileState.HasState(FileStates.Conflicted))
					{
						DebugLog.LogError("This file is not modified/conflicted");
						return false;
					}

					// get info and save orig file
					pauseGitCommanderStdWrites = true;
					if (fileState.HasState(FileStates.Conflicted))
					{
						if (!repository.SaveConflictedFile(fileState.filename, FileConflictSources.Ours, out fullPathOurs)) throw new Exception(repository.lastError);
						if (!repository.SaveConflictedFile(fileState.filename, FileConflictSources.Theirs, out fullPathTheirs)) throw new Exception(repository.lastError);
						fullPathOurs = Path.Combine(repository.repoPath, fullPathOurs);
						fullPathTheirs = Path.Combine(repository.repoPath, fullPathTheirs);
					}
					else
					{
						if (!SaveOriginalFile(fileState.filename, out fullPathOrig)) throw new Exception(repository.lastError);
						fullPathOrig = Path.Combine(repository.repoPath, fullPathOrig);
					}
					pauseGitCommanderStdWrites = false;

					// run diff/merge tool
					using (var process = new Process())
					{
						process.StartInfo.FileName = AppManager.mergeToolPath;
						bool conflict = fileState.HasState(FileStates.Conflicted);
						process.StartInfo.ArgumentList.Add(conflict ? fullPathTheirs : fullPathOrig);
						process.StartInfo.ArgumentList.Add(conflict ? fullPathOurs : fullPath);
						process.StartInfo.WindowStyle = ProcessWindowStyle.Maximized;
						if (!process.Start())
						{
							DebugLog.LogError("Failed to start Diff tool (is it installed?)");
							DeleteTempDiffFiles();
							return false;
						}

						process.WaitForExit();
					}
				}
				catch (Exception e)
				{
					pauseGitCommanderStdWrites = false;
					DebugLog.LogError("Failed to start Diff tool: " + e.Message);
					DeleteTempDiffFiles();
					return false;
				}

				// finish
				DeleteTempDiffFiles();
				return true;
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
					DebugLog.LogError("Failed to start Diff tool: " + e.Message);
					message = null;
					return false;
				}
			}
		}
	}
}
