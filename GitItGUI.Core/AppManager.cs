using GitCommander;
using GitCommander.System;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace GitItGUI.Core
{
	public enum UpdateCheckResult
	{
		CommonError,
		Success,
		AppVersionOutOfDate,
		AppVersionParseError,
		GitNotInstalledError,
		GitLFSNotInstalledError,
		BadVersionError,
		GitVersionCheckError,
		GitLFSVersionCheckError
	}

	/// <summary>
	/// Handles preliminary features
	/// </summary>
	public static class AppManager
	{
		public static XML.AppSettings settings {get; private set;}
		internal static List<string> defaultGitLFS_Exts;

		public static IReadOnlyList<string> repositories {get{return settings.repositories;}}

		public static int MaxRepoHistoryCount = 20;

		/// <summary>
		/// Must be called before using any other API feature
		/// </summary>
		/// <returns>True if succeeded</returns>
		public static bool Init()
		{
			try
			{
				// load settings
				settings = Settings.Load<XML.AppSettings>(Path.Combine(PlatformInfo.appDataPath, Settings.appSettingsFolderName, Settings.appSettingsFilename));

				// apply default lfs ignore types
				var lowerCase = new List<string>()
				{
					".jpg", ".jpeg", ".png", ".bmp", ".tga", ".tif",// image types
					".psd",// image binary types
					".ai", ".svg", ".dwg",// vector binary types
					".ae",// video binary types
					".mpeg", ".mov", ".avi", ".mp4", ".wmv",// video types
					".wav", ".mp3", ".ogg", ".wma", ".acc",// audio types
					".zip", ".7z", ".rar", ".tar", ".gz",// compression types
					".fbx", ".obj", ".3ds", ".blend", ".ma", ".mb", ".dae", ".daz", ".stl", ".wrl", ".spp", ".sbs", ".sppr", ".sbsar", ".ztl", ".zpr", ".obg",// 3d formats
					".pdf", ".doc", ".docx",// doc types
					".unity", ".unitypackage", ".uasset", ".asset", ".exr",// known binary types
					".bin", ".data", ".raw", ".hex",// unknown binary types
				};

				defaultGitLFS_Exts = new List<string>();
				defaultGitLFS_Exts.AddRange(lowerCase);
				for (int i = 0; i != lowerCase.Count; ++i) defaultGitLFS_Exts.Add(lowerCase[i].ToUpperInvariant());
			}
			catch (Exception e)
			{
				DebugLog.LogError("AppManager.Init Failed: " + e.Message);
				Dispose();
				return false;
			}

			return true;
		}

		public static void RemoveRepoFromHistory(string repoPath)
		{
			foreach (var repo in settings.repositories)
			{
				if (repo == repoPath)
				{
					settings.repositories.Remove(repo);
					return;
				}
			}
		}

		internal static void AddRepoToHistory(string repoPath)
		{
			// add if doesn't exist
			string found = null;
			int index = 0;
			foreach (var repo in settings.repositories)
			{
				if (repo == repoPath)
				{
					found = repo;
					break;
				}

				++index;
			}

			if (found == null)
			{
				settings.repositories.Insert(0, repoPath);
			}
			else if (index != 0) 
			{
				var buff = settings.repositories[0];
				settings.repositories.RemoveAt(index);
				settings.repositories.RemoveAt(0);
				settings.repositories.Insert(0, found);
				settings.repositories.Insert(1, buff);
			}

			// trim
			if (settings.repositories.Count > MaxRepoHistoryCount)
			{
				settings.repositories.RemoveAt(settings.repositories.Count - 1);
			}
		}

		/// <summary>
		/// Saves all app settings
		/// </summary>
		public static void SaveSettings()
		{
			Settings.Save<XML.AppSettings>(Path.Combine(PlatformInfo.appDataPath, Settings.appSettingsFolderName, Settings.appSettingsFilename), settings);
		}

		/// <summary>
		/// Call before app exit after everything else
		/// </summary>
		public static void Dispose()
		{
			DebugLog.Dispose();
		}

		internal static UpdateCheckResult CheckVersions(string git, string lfs)
		{
			// Vendor suffixes and the Go compiler version in `git lfs version` are not requirements.
			if (!Version.TryParse(Regex.Match(git, @"^git version (\d+\.\d+\.\d+)").Groups[1].Value, out var gitVersion))
				return UpdateCheckResult.GitVersionCheckError;
			if (!Version.TryParse(Regex.Match(lfs, @"^git-lfs/(\d+\.\d+\.\d+)").Groups[1].Value, out var lfsVersion))
				return UpdateCheckResult.GitLFSVersionCheckError;
			// fetch --porcelain is available from Git 2.41.
			return gitVersion >= new Version(2, 41, 0) && lfsVersion >= new Version(1, 5, 5)
				? UpdateCheckResult.Success : UpdateCheckResult.BadVersionError;
		}

		private static readonly HttpClient client = new() { Timeout = TimeSpan.FromSeconds(8) };

		public static async Task<UpdateCheckResult> ValidateSystem()
		{
			var repository = new Repository();
			try
			{
				if (!repository.GetVersion(out var git)) return UpdateCheckResult.GitNotInstalledError;
				if (!repository.lfs.GetVersion(out var lfs)) return UpdateCheckResult.GitLFSNotInstalledError;
				var result = CheckVersions(git, lfs);
				if (result != UpdateCheckResult.Success) return result;
			}
			catch (System.ComponentModel.Win32Exception)
			{
				return UpdateCheckResult.GitNotInstalledError;
			}

			try
			{
				const string url = "https://api.github.com/repos/reignstudios/Git-It-GUI/releases/latest";
				using var request = new HttpRequestMessage(HttpMethod.Get, url);
				request.Headers.UserAgent.ParseAdd($"Git-It-GUI/{VersionInfo.version}");
				using var response = await client.SendAsync(request).ConfigureAwait(false);
				response.EnsureSuccessStatusCode();
				using var release = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
				string tag = release.RootElement.GetProperty("tag_name").GetString();
				if (!Version.TryParse(tag?.TrimStart('v'), out var latest))
					return UpdateCheckResult.AppVersionParseError;
				return latest > Version.Parse(VersionInfo.version) ? UpdateCheckResult.AppVersionOutOfDate : UpdateCheckResult.Success;
			}
			catch (Exception ex)
			{
				DebugLog.LogWarning("Update check failed: " + ex.Message);
				return UpdateCheckResult.CommonError;
			}
		}
	}
}
