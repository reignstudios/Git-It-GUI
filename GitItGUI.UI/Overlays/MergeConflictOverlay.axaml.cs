using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GitItGUI.UI.Screens;

namespace GitItGUI.UI.Overlays
{
	public enum MergeConflictOverlayResults
	{
		Cancel,
		UseTheirs,
		UseOurs,
		RunMergeTool
	}

	public partial class MergeConflictOverlay : UserControl
	{
		public delegate void DoneCallbackMethod(MergeConflictOverlayResults result);
		private DoneCallbackMethod doneCallback;

		public MergeConflictOverlay()
		{
			InitializeComponent();
		}

		public void Setup(string filePath, bool isBinaryMode, DoneCallbackMethod doneCallback)
		{
			this.doneCallback = doneCallback;
			filePathLabel.Text = filePath;
			mergeToolButton.IsVisible = !isBinaryMode;
			WaitMode(string.IsNullOrEmpty(filePath));
		}

		private void WaitMode(bool isWaiting)
		{
			filePathLabel.IsEnabled = !isWaiting;
			actions.IsEnabled = !isWaiting;
			progressBar.IsVisible = isWaiting;
			if (!isWaiting) Dispatcher.UIThread.Post(FocusAction, DispatcherPriority.Input);
		}

		private void FocusAction()
		{
			if (IsEffectivelyVisible && actions.IsEnabled) cancelButton.Focus();
		}

		private void Complete(MergeConflictOverlayResults result)
		{
			var callback = doneCallback;
			doneCallback = null;
			// The caller hides the overlay or supplies the next conflict.
			WaitMode(true);
			callback?.Invoke(result);
		}

		protected override void OnKeyDown(KeyEventArgs e)
		{
			base.OnKeyDown(e);
			if (!e.Handled && e.Key == Key.Escape && actions.IsEnabled)
			{
				e.Handled = true;
				Complete(MergeConflictOverlayResults.Cancel);
			}
		}

		private void openFileMenuItem_Click(object sender, RoutedEventArgs e) => RepoScreen.singleton.repoManager.OpenFile(filePathLabel.Text);
		private void openFileLocationMenuItem_Click(object sender, RoutedEventArgs e) => RepoScreen.singleton.repoManager.OpenFileLocation(filePathLabel.Text);
		private void cancelButton_Click(object sender, RoutedEventArgs e) => Complete(MergeConflictOverlayResults.Cancel);
		private void mergeToolButton_Click(object sender, RoutedEventArgs e) => Complete(MergeConflictOverlayResults.RunMergeTool);
		private void useTheirsButton_Click(object sender, RoutedEventArgs e) => Complete(MergeConflictOverlayResults.UseTheirs);
		private void useOursButton_Click(object sender, RoutedEventArgs e) => Complete(MergeConflictOverlayResults.UseOurs);
	}
}
