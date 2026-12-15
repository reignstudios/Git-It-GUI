using System;
using System.Diagnostics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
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

		private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
		private readonly Stopwatch elapsed = new();
		private RepoManager manager;
		private Feedback feedback;

		public ProcessingOverlay()
		{
			InitializeComponent();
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
			IsVisible = true;
		}

		public void End()
		{
			timer.Stop();
			elapsed.Stop();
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
