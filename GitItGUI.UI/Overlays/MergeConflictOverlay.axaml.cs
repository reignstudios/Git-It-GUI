using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GitItGUI.Core;

namespace GitItGUI.UI.Overlays
{
	public enum MergeConflictOverlayResults
	{
		Cancel,
		UseTheirs,
		UseOurs,
		EditMerge
	}

	public partial class MergeConflictOverlay : UserControl
	{
		public delegate void DoneCallbackMethod(MergeConflictOverlayResults result);
		private DoneCallbackMethod doneCallback;

		public MergeConflictOverlay()
		{
			InitializeComponent();
		}

		public void Setup(MergeDocument document, DoneCallbackMethod doneCallback)
		{
			this.doneCallback = doneCallback;
			filePathLabel.Text = document?.Filename;
			editButton.IsVisible = document?.CanEdit == true;
			oursButton.Content = document?.Deleted(true) == true ? "Delete (Yours)" : "Use Yours";
			theirsButton.Content = document?.Deleted(false) == true ? "Delete (Theirs)" : "Use Theirs";
			WaitMode(document == null);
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

		private void openFileMenuItem_Click(object sender, RoutedEventArgs e) => MainWindow.singleton.ActiveRepository.repoManager.OpenFile(filePathLabel.Text);
		private void openFileLocationMenuItem_Click(object sender, RoutedEventArgs e) => MainWindow.singleton.ActiveRepository.repoManager.OpenFileLocation(filePathLabel.Text);
		private void cancelButton_Click(object sender, RoutedEventArgs e) => Complete(MergeConflictOverlayResults.Cancel);
		private void editButton_Click(object sender, RoutedEventArgs e) => Complete(MergeConflictOverlayResults.EditMerge);
		private void useTheirsButton_Click(object sender, RoutedEventArgs e) => Complete(MergeConflictOverlayResults.UseTheirs);
		private void useOursButton_Click(object sender, RoutedEventArgs e) => Complete(MergeConflictOverlayResults.UseOurs);
	}
}
