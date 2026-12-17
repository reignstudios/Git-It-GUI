using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GitCommander;
using System;

namespace GitItGUI.UI.Images
{
	static class ImagePool
	{
		public static readonly Bitmap newImage = Load("new.png");
		public static readonly Bitmap deletedImage = Load("deleted.png");
		public static readonly Bitmap conflictedImage = Load("conflicted.png");
		public static readonly Bitmap modifiedImage = Load("modified.png");
		public static readonly Bitmap renamedImage = Load("renamed.png");
		public static readonly Bitmap typeChangedImage = Load("typeChanged.png");
		public static readonly Bitmap unknownImage = Load("unknown.png");

		private static Bitmap Load(string name)
		{
			using var stream = AssetLoader.Open(new Uri("avares://GitItGUI.UI/Images/" + name));
			return new Bitmap(stream);
		}

		private const FileStates Index = FileStates.NewInIndex | FileStates.DeletedFromIndex | FileStates.ModifiedInIndex |
			FileStates.RenamedInIndex | FileStates.TypeChangeInIndex;
		private const FileStates Workdir = FileStates.NewInWorkdir | FileStates.DeletedFromWorkdir | FileStates.ModifiedInWorkdir |
			FileStates.RenamedInWorkdir | FileStates.TypeChangeInWorkdir;

		/// <summary>
		/// A file can be listed as both staged and unstaged, e.g. a staged edit that was
		/// then deleted. Each list shows what happened on its own side.
		/// </summary>
		public static Bitmap GetImage(FileStates state, bool staged)
		{
			state &= FileStates.Conflicted | (staged ? Index : Workdir);
			if ((state & FileStates.Conflicted) != 0) return conflictedImage;
			else if ((state & FileStates.NewInIndex) != 0 || (state & FileStates.NewInWorkdir) != 0) return newImage;
			else if ((state & FileStates.DeletedFromIndex) != 0 || (state & FileStates.DeletedFromWorkdir) != 0) return deletedImage;
			else if ((state & FileStates.ModifiedInIndex) != 0 || (state & FileStates.ModifiedInWorkdir) != 0) return modifiedImage;
			else if ((state & FileStates.RenamedInIndex) != 0 || (state & FileStates.RenamedInWorkdir) != 0) return renamedImage;
			else if ((state & FileStates.TypeChangeInIndex) != 0 || (state & FileStates.TypeChangeInWorkdir) != 0) return typeChangedImage;
			else return unknownImage;
		}
	}
}
