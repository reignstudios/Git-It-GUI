using System;
using System.Diagnostics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using GitCommander;
using GitItGUI.Core;

namespace GitItGUI.UI.Overlays
{
	public partial class ProcessingOverlay : UserControl
	{
		// One buffer per overlay session. Git's worker and stderr reader can both
		// report output; neither should block on the UI or post a job per line.
		private sealed class Feedback
		{
			private const int Limit = 16 * 1024;
			private readonly StringBuilder output = new();
			private string command;
			private bool changed;

			public void Started(string text)
			{
				lock (output)
				{
					command = text;
					output.Clear();
					changed = true;
				}
			}

			public void Append(string line)
			{
				lock (output)
				{
					if (output.Length > 0) output.AppendLine();
					output.Append(line.Length > Limit ? line[^Limit..] : line);
					if (output.Length > Limit) output.Remove(0, output.Length - Limit);
					changed = true;
				}
			}

			public (string Command, string Output)? ReadChanges()
			{
				lock (output)
				{
					if (!changed) return null;
					changed = false;
					return (command, output.ToString());
				}
			}
		}

		// Most operations (staging a file, a refresh after switching back to the window)
		// finish before anyone could read the dialog. Showing it would only flash.
		private static readonly TimeSpan revealDelay = TimeSpan.FromMilliseconds(300);
		private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
		private readonly Stopwatch elapsed = new();
		private readonly IBrush shade;
		private RepoManager manager;
		private Feedback feedback;

		/// <summary>
		/// The operation has started and input is blocked, but the dialog is not shown yet.
		/// </summary>
		public bool Pending { get; private set; }
		public event Action Revealed;

		public ProcessingOverlay()
		{
			InitializeComponent();
			shade = Background;
			timer.Tick += (_, _) => UpdateFeedback();
		}

		public void Begin(RepoManager source)
		{
			if (IsVisible && manager == source) return;
			End();
			manager = source;
			feedback = new Feedback();
			if (manager != null)
			{
				manager.CommandStarted += feedback.Started;
				manager.CommandOutput += feedback.Append;
			}
			SetOperation(manager?.repository?.CurrentOperation);
			elapsed.Restart();
			UpdateFeedback();
			timer.Start();
			SetPending(true);
			IsVisible = true;
		}

		private void SetPending(bool pending)
		{
			// Invisible but present: the transparent overlay still covers the window for
			// pointer input, while a click can't land on a Cancel button nobody has seen yet.
			Pending = pending;
			Background = pending ? Brushes.Transparent : shade;
			var dialog = (Control)Content;
			dialog.Opacity = pending ? 0 : 1;
			dialog.IsHitTestVisible = !pending;
		}

		private void Reveal()
		{
			if (!Pending) return;
			SetPending(false);
			Revealed?.Invoke();
		}

		public void End()
		{
			timer.Stop();
			elapsed.Stop();
			Pending = false;
			if (manager != null)
			{
				manager.CommandStarted -= feedback.Started;
				manager.CommandOutput -= feedback.Append;
				manager = null;
			}
			feedback = null;
			IsVisible = false;
			SetOperation(null);
			statusTextBox.Text = outputTextBox.Text = string.Empty;
		}

		private void UpdateFeedback()
		{
			if (elapsed.Elapsed >= revealDelay) Reveal();
			elapsedText.Text = $@"Elapsed {elapsed.Elapsed:hh\:mm\:ss}";
			// Don't replace selected text while the user is copying diagnostics.
			if (outputTextBox.SelectionStart != outputTextBox.SelectionEnd) return;
			if (feedback?.ReadChanges() is not { } update) return;
			statusTextBox.Text = update.Command;
			outputTextBox.Text = update.Output;
			outputTextBox.CaretIndex = update.Output.Length;
		}

		public void SetOperation(Repository.GitOperation operation)
		{
			cancelButton.Tag = operation;
			cancelButton.IsEnabled = operation is { Canceled: false };
		}

		private async void CancelClick(object sender, RoutedEventArgs e)
		{
			if (cancelButton.Tag is not Repository.GitOperation operation) return;
			cancelButton.IsEnabled = false;
			await MainWindow.singleton.CancelOperation(operation);
			if (cancelButton.Tag == operation && !operation.Canceled)
				cancelButton.IsEnabled = true;
		}
	}
}
