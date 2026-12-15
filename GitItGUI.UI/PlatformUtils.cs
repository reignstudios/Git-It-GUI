using Avalonia.Platform.Storage;
using System.Threading.Tasks;

namespace GitItGUI.UI.Utils
{
	static class PlatformUtils
	{
		public static async Task<string> SelectFolderAsync(string title)
		{
			var storage = MainWindow.singleton.StorageProvider;
			if (!storage.CanPickFolder)
			{
				MainWindow.singleton.ShowMessageOverlay("Select folder", "Folder selection is unavailable on this platform.");
				return null;
			}

			var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
			{
				Title = title,
				AllowMultiple = false
			});
			if (folders.Count == 0) return null;

			using var folder = folders[0];
			string path = folder.TryGetLocalPath();
			if (path == null) MainWindow.singleton.ShowMessageOverlay("Select folder", "Choose a local folder for the repository.");
			return path;
		}
	}
}
