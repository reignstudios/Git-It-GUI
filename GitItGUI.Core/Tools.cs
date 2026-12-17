using GitCommander.System;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GitItGUI.Core
{
	public delegate void RunExeCallbackMethod(string stdLine);

	public static class Tools
	{
		internal static bool IsBinaryFileData(Stream stream, bool disposeStream = false)
		{
			const long maxByteRead = 1024 * 1024 * 8;

			// if the file is to large consider a data file (8mb)
			if (stream.Length > maxByteRead)
			{
				if (disposeStream) stream.Dispose();
				return true;
			}

			// check for \0 characters and if they accure before the end of file, this is a data file
			int b = stream.ReadByte();
			while (b != -1)
			{
				if (b == 0 && stream.Position < maxByteRead)
				{
					if (disposeStream) stream.Dispose();
					return true;
				}

				b = stream.ReadByte();
			}

			if (disposeStream) stream.Dispose();
			return false;
		}

		// Previews must not fail, or block an editor, because another program has the file open.
		internal static FileStream OpenShared(string filename) =>
			new(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

		// Look at the content. Many extensions on the default LFS list (.unity, .asset,
		// .obj, .svg) are text formats that can be reviewed as a diff.
		internal static bool IsBinaryFileData(string filename)
		{
			using var stream = OpenShared(filename);
			return IsBinaryFileData(stream);
		}

		public static bool IsSupportedImageExt(string ext, bool allowUncommon)
		{
			bool pass = false;

			// common
			switch (ext)
			{
				case ".png":
				case ".jpg":
				case ".jpeg":
				case ".bmp":
				case ".gif":
				case ".tif":
				case ".ico":
					pass = true;
					break;
			}

			// uncommon
			if (allowUncommon)
			{
				switch (ext)
				{
					case ".tga":
					case ".svg":
					case ".psd":
					case ".pdf":
						pass = true;
						break;
				}
			}

			return pass;
		}

		public static bool IsSupportedImageFile(string filename, bool allowUncommon)
		{
			string ext = Path.GetExtension(filename).ToLower();
			return IsSupportedImageExt(ext, allowUncommon);
		}

		internal static bool IsGitLFSPtr(string data)
		{
			if (data.Length >= 1024) return false;
			return Regex.IsMatch(data,
				@"\Aversion https://git-lfs\.github\.com/spec/v1\r?\n(?:ext-[^\r\n]+\r?\n)*oid sha256:[a-f0-9]{64}\r?\nsize [0-9]+(?:\r?\n)?\z");
		}

		internal static bool IsGitLFSPtr(byte[] data)
		{
			return IsGitLFSPtr(Encoding.UTF8.GetString(data));
		}

		internal static bool IsGitLFSPtr(StreamReader reader, out string ptr)
		{
			var data = new char[1024];
			int read = reader.ReadBlock(data, 0, data.Length);
			ptr = new string(data);
			if (read != data.Length) ptr = ptr.Remove(read);
			return IsGitLFSPtr(ptr);
		}

		internal static ProcessStartInfo OpenPathInfo(Platforms platform, string path, bool reveal)
		{
			path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
			if (platform == Platforms.Windows)
			{
				if (reveal) return new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"");
				return new ProcessStartInfo(path) { UseShellExecute = true };
			}

			// Use the desktop opener even for executable files. xdg-open has no
			// equivalent of Finder's reveal, so show the containing directory.
			var info = new ProcessStartInfo(platform == Platforms.Mac ? "/usr/bin/open" : "xdg-open");
			if (reveal)
			{
				if (platform == Platforms.Mac) info.ArgumentList.Add("-R");
				else path = Path.GetDirectoryName(path) ?? path;
			}
			info.ArgumentList.Add(path);
			return info;
		}

		internal static void OpenPath(string path, bool reveal = false)
		{
			var info = OpenPathInfo(PlatformInfo.platform, path, reveal);
			if (PlatformInfo.platform == Platforms.Linux) PlatformInfo.ConfigureUnixTool(info);
			Process.Start(info)?.Dispose();
		}

		public static bool OpenFolderLocation(string folderPath)
		{
			try
			{
				if (!Directory.Exists(folderPath)) return false;

				OpenPath(folderPath);
				return true;
			}
			catch (Exception ex)
			{
				DebugLog.LogError("Failed to open folder: " + ex.Message);
			}

			return false;
		}
	}
}
