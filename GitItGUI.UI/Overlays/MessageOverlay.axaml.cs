using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace GitItGUI.UI.Overlays
{
	public enum MessageOverlayTypes
	{
		Ok,
		OkCancel,
		YesNo
	}

	public enum MessageOverlayResults
	{
		Ok,
		Cancel
	}

	public partial class MessageOverlay : UserControl
	{
		public delegate void DoneCallbackMethod(MessageOverlayResults result);
		private DoneCallbackMethod doneCallback;
		public static bool optionChecked;

		public MessageOverlay()
		{
			InitializeComponent();
		}

		public void Setup(string title, string message, string option, MessageOverlayTypes type, DoneCallbackMethod doneCallback)
		{
			var pending = this.doneCallback;
			this.doneCallback = doneCallback;
			titleTextBox.Text = title;
			messageLabel.Text = message;
			messageScroller.Offset = default;
			optionChecked = false;
			optionLabel.Text = option;
			optionCheckBox.IsChecked = option != null;
			optionCheckBox.IsVisible = option != null;
			okButton.Content = type == MessageOverlayTypes.YesNo ? "Yes" : "OK";
			cancelButton.Content = type == MessageOverlayTypes.YesNo ? "No" : "Cancel";
			cancelButton.IsVisible = type != MessageOverlayTypes.Ok;
			Dispatcher.UIThread.Post(FocusAction, DispatcherPriority.Input);

			// A displaced prompt may have a repository operation waiting for its answer.
			pending?.Invoke(MessageOverlayResults.Cancel);
		}

		private void FocusAction()
		{
			if (IsEffectivelyVisible) (cancelButton.IsVisible ? cancelButton : okButton).Focus();
		}

		private void Complete(MessageOverlayResults result)
		{
			var callback = doneCallback;
			doneCallback = null;
			optionChecked = result == MessageOverlayResults.Ok && optionCheckBox.IsChecked == true;
			IsVisible = false;
			callback?.Invoke(result);
		}

		protected override void OnKeyDown(KeyEventArgs e)
		{
			base.OnKeyDown(e);
			if (!e.Handled && e.Key == Key.Escape)
			{
				e.Handled = true;
				Complete(cancelButton.IsVisible ? MessageOverlayResults.Cancel : MessageOverlayResults.Ok);
			}
		}

		private void okButton_Click(object sender, RoutedEventArgs e) => Complete(MessageOverlayResults.Ok);
		private void cancelButton_Click(object sender, RoutedEventArgs e) => Complete(MessageOverlayResults.Cancel);
	}
}
