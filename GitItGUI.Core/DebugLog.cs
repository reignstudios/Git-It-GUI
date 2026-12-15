using System;
using System.IO;
using GitCommander.System;

namespace GitItGUI.Core
{
	public static class DebugLog
	{
		private static readonly object gate = new();
		private static TextWriter writer;

		static DebugLog()
		{
			try
			{
				string logDir = Path.Combine(PlatformInfo.appDataPath, Settings.appSettingsFolderName);
				if (!Directory.Exists(logDir)) Directory.CreateDirectory(logDir);
				string logFileName = Path.Combine(logDir, "logs.txt");
				writer = new StreamWriter(logFileName) { AutoFlush = true };
			}
			catch (Exception e)
			{
				writer = TextWriter.Null;
				LogError("Failed to init debug log file: " + e.Message);
			}
		}
		
		public static void Dispose()
		{
			lock (gate)
			{
				writer?.Dispose();
				writer = null;
			}
		}

		private static void Write(string value)
		{
			lock (gate)
			{
				if (writer == null) return;

				#if DEBUG
				Console.WriteLine(value);
				#endif

				writer.WriteLine(value);
			}
		}

		public static void Log(object value)
		{
			Write(value.ToString());
		}

		public static void LogWarning(object value)
		{
			Write("WARNING: " + value.ToString());
		}

		public static void LogError(object value)
		{
			Write("ERROR: " + value.ToString());
		}
	}
}
