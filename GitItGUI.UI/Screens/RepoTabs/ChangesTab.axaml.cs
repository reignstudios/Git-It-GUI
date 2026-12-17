using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GitCommander;
using GitItGUI.Core;
using GitItGUI.UI.Images;
using GitItGUI.UI.Overlays;
using GitItGUI.UI.Windows;
using ImageMagick;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GitItGUI.UI.Screens.RepoTabs
{
	public partial class ChangesTab : UserControl
	{
		private RepoScreen owner;
		private RepoManager Repo => owner.repoManager;
		private volatile int previewVersion;
		private bool restoring;
		internal bool Comparing { get; private set; }

		public ChangesTab()
		{
			InitializeComponent();
			unstagedChangesListBox.ItemTemplate = new FuncDataTemplate<FileState>((file, _) => CreateFileRow(file, false));
			stagedChangesListBox.ItemTemplate = new FuncDataTemplate<FileState>((file, _) => CreateFileRow(file, true));
		}

		public void Init(RepoScreen owner)
		{
			this.owner = owner;
			var settings = AppManager.settings;
			if (settings.changesPanelHL > 0) changesGrid.ColumnDefinitions[0].Width = new GridLength(settings.changesPanelHL, GridUnitType.Star);
			if (settings.changesPanelHR > 0) changesGrid.ColumnDefinitions[2].Width = new GridLength(settings.changesPanelHR, GridUnitType.Star);
			if (settings.changesPanelStagingVU > 0) stagingGrid.RowDefinitions[0].Height = new GridLength(settings.changesPanelStagingVU, GridUnitType.Star);
			if (settings.changesPanelStagingVD > 0) stagingGrid.RowDefinitions[2].Height = new GridLength(settings.changesPanelStagingVD, GridUnitType.Star);
			if (settings.changesPanelCommitDiffVU > 0) commitDiffGrid.RowDefinitions[0].Height = new GridLength(settings.changesPanelCommitDiffVU, GridUnitType.Star);
			if (settings.changesPanelCommitDiffVD > 0) commitDiffGrid.RowDefinitions[2].Height = new GridLength(settings.changesPanelCommitDiffVD);
			SetSimpleMode(settings.simpleMode);
		}

		public void Refresh()
		{
			SetSimpleMode(AppManager.settings.simpleMode);
			resolveAllMenuItem.IsEnabled = Repo.ConflictsExistQuick();

			// A refresh also follows window activation. Keep the selection, and keep the
			// preview on screen at its reading position until its new content arrives.
			var list = stagedChangesListBox.SelectedItem != null ? stagedChangesListBox : unstagedChangesListBox;
			string shown = (list.SelectedItem as FileState)?.filename;
			var selected = list.SelectedItems.Cast<FileState>().Select(f => f.filename).ToHashSet();
			var offset = previewScroll.Offset;
			var files = Repo.GetFileStates();
			restoring = true;
			try
			{
				unstagedChangesListBox.ItemsSource = files.Where(f => f.IsUnstaged()).ToArray();
				stagedChangesListBox.ItemsSource = files.Where(f => f.IsStaged()).ToArray();
				// The first item added becomes the one that is previewed.
				foreach (var file in list.ItemsSource.Cast<FileState>().OrderBy(f => f.filename != shown))
					if (selected.Contains(file.filename)) list.SelectedItems.Add(file);
			}
			finally { restoring = false; }

			if (list.SelectedItem is FileState first)
				LoadPreview(first, list == stagedChangesListBox, first.filename == shown ? offset : null);
			else ClearPreview();
		}

		public void LoadCommitMessage()
		{
			if (Repo.isOpen && Repo.LoadCommitMessage(out string message))
				commitMessageTextBox.Text = message;
		}

		public void ClosingRepo()
		{
			string draft = commitMessageTextBox.Text ?? string.Empty;
			if (Repo.isOpen) Repo.dispatcher.InvokeAsync(() => Repo.SaveCommitMessage(draft));

			var settings = AppManager.settings;
			settings.changesPanelHL = changesGrid.ColumnDefinitions[0].Width.Value;
			settings.changesPanelHR = changesGrid.ColumnDefinitions[2].Width.Value;
			settings.changesPanelStagingVU = stagingGrid.RowDefinitions[0].Height.Value;
			settings.changesPanelStagingVD = stagingGrid.RowDefinitions[2].Height.Value;
			settings.changesPanelCommitDiffVU = commitDiffGrid.RowDefinitions[0].Height.Value;
			settings.changesPanelCommitDiffVD = commitDiffGrid.RowDefinitions[2].Height.Value;

			stagedChangesListBox.ItemsSource = null;
			unstagedChangesListBox.ItemsSource = null;
			ClearPreview();
			commitMessageTextBox.Text = string.Empty;
		}

		private Control CreateFileRow(FileState file, bool staged)
		{
			// Avalonia also calls the template with null when recycling a list item.
			if (file == null) return null;
			var button = new Button
			{
				Width = 24, Height = 24, Padding = new Thickness(2),
				Content = new Image { Source = ImagePool.GetImage(file.state, staged), Width = 16, Height = 16 },
				HorizontalContentAlignment = HorizontalAlignment.Center,
				VerticalContentAlignment = VerticalAlignment.Center
			};
			ToolTip.SetTip(button, (staged ? "Unstage: " : "Stage: ") + file.ToStateString());
			button.Click += (_, _) => ToggleStaging(file, staged);

			var menu = new ContextMenu();
			void AddCommand(string header, Action action)
			{
				var command = new MenuItem { Header = header };
				ToolTip.SetTip(command, file.filename);
				command.Click += (_, _) => action();
				menu.Items.Add(command);
			}

			if (file.HasState(FileStates.Conflicted))
				AddCommand("Resolve file", () => ResolveConflicts(file));
			AddCommand("Compare side by side", () => Compare(file, staged));
			if (!file.HasState(FileStates.NewInIndex | FileStates.NewInWorkdir))
				AddCommand("History", () => owner.OpenHistory(file.originalFilename ?? file.filename));
			AddCommand("Open file", () => Repo.OpenFile(file.filename));
			AddCommand("Open file location", () => Repo.OpenFileLocation(file.filename));

			var label = new TextBlock
			{
				Text = (staged && file.originalFilename != null ? file.originalFilename + " → " : "") +
					file.filename + (file.isLFS ? " [LFS]" : file.isSubmodule ? " [Submodule]" : ""),
				VerticalAlignment = VerticalAlignment.Center
			};
			return new StackPanel
			{
				Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, ContextMenu = menu,
				Children = { button, label }
			};
		}

		private void ToolButton_Click(object sender, RoutedEventArgs e)
		{
			var button = (Button)sender;
			button.ContextMenu.Open(button);
		}

		private void Process(Action operation)
		{
			MainWindow.singleton.ShowProcessingOverlay();
			Repo.dispatcher.InvokeAsync(() =>
			{
				try { operation(); }
				finally { Dispatcher.UIThread.Post(MainWindow.singleton.HideProcessingOverlay); }
			});
		}

		private void Error(string message) => owner.ShowError(message);

		private void ChangeStaging(Func<bool> operation, bool stage)
		{
			Process(() =>
			{
				if (!operation()) Error(stage ? "Failed to stage files" : "Failed to unstage files");
				// QuickRefresh publishes the authoritative new lists, including partial failures.
				Repo.QuickRefresh();
			});
		}

		private void ToggleStaging(FileState file, bool staged)
		{
			if (staged)
			{
				ChangeStaging(() => Repo.UnstageFile(file, false), false);
				return;
			}

			void Stage() => ChangeStaging(() => Repo.StageFile(file, false), true);
			if (file.HasState(FileStates.Conflicted))
			{
				MainWindow.singleton.ShowMessageOverlay("Alert",
					"File is in a conflicted state!\nAre you sure you want to accept as resolved and stage?",
					MessageOverlayTypes.YesNo, result => { if (result == MessageOverlayResults.Ok) Stage(); });
			}
			else Stage();
		}

		private static void WarnConflicts()
		{
			MainWindow.singleton.ShowMessageOverlay("Alert", "Some files are in a conflicted state!\nPlease resolve files instead.");
		}

		private void stageAllMenuItem_Click(object sender, RoutedEventArgs e)
		{
			if (Repo.ConflictsExistQuick()) WarnConflicts();
			else ChangeStaging(() => Repo.StageAllFiles(false), true);
		}

		private void unstageAllMenuItem_Click(object sender, RoutedEventArgs e)
		{
			ChangeStaging(() => Repo.UnstageAllFiles(false), false);
		}

		private static List<FileState> SelectedFiles(ListBox list) => list.SelectedItems.Cast<FileState>().ToList();

		private void stageSelectedMenuItem_Click(object sender, RoutedEventArgs e)
		{
			var files = SelectedFiles(unstagedChangesListBox);
			if (files.Any(f => f.HasState(FileStates.Conflicted))) WarnConflicts();
			else if (files.Count > 0) ChangeStaging(() => Repo.StageFileList(files, false), true);
		}

		private void unstageSelectedMenuItem_Click(object sender, RoutedEventArgs e)
		{
			var files = SelectedFiles(stagedChangesListBox);
			if (files.Count > 0) ChangeStaging(() => Repo.UnstageFileList(files, false), false);
		}

		private void ConfirmOperation(string warning, Func<bool> operation, string error)
		{
			MainWindow.singleton.ShowMessageOverlay("Warning", warning, MessageOverlayTypes.YesNo, result =>
			{
				if (result == MessageOverlayResults.Ok)
					Process(() => { if (!operation()) Error(error); });
			});
		}

		private void revertAllMenuItem_Click(object sender, RoutedEventArgs e)
		{
			ConfirmOperation("Are you sure you want to revert all files?\nNOTE: This includes staged and unstaged files.",
				Repo.RevertAll, "Failed to revert files");
		}

		private void revertSelectedMenuItem_Click(object sender, RoutedEventArgs e)
		{
			var files = SelectedFiles(unstagedChangesListBox);
			if (files.Count > 0) ConfirmOperation("Are you sure you want to revert selected files?",
				() => Repo.RevertFileList(files), "Failed to revert files");
		}

		private void cleanupAllMenuItem_Click(object sender, RoutedEventArgs e)
		{
			ConfirmOperation("Are you sure you want to remove all untracked files?",
				() => Repo.DeleteUntrackedUnstagedFiles(true), "Failed to remove untracked files");
		}

		private void cleanupSelectedMenuItem_Click(object sender, RoutedEventArgs e)
		{
			var files = SelectedFiles(unstagedChangesListBox);
			if (files.Count > 0) ConfirmOperation("Are you sure you want to remove selected untracked files?",
				() => Repo.DeleteUntrackedUnstagedFiles(files, true), "Failed to remove untracked files");
		}

		private void resolveAllMenuItem_Click(object sender, RoutedEventArgs e)
		{
			if (!Repo.ConflictsExistQuick()) MainWindow.singleton.ShowMessageOverlay("Alert", "No conflicts exist");
			else ResolveConflicts();
		}

		private async void ResolveConflicts(FileState file = null)
		{
			var window = MainWindow.singleton;
			window.ShowMergingOverlay();
			bool refresh = false;
			try
			{
				var files = file == null ? Repo.GetFileStates().Where(f => f.HasState(FileStates.Conflicted)) : [file];
				foreach (var conflict in files)
				{
					var document = await Repo.dispatcher.RunAsync(() => new MergeDocument(Repo.repository, conflict));
					var reply = new TaskCompletionSource<MergeConflictOverlayResults>(TaskCreationOptions.RunContinuationsAsynchronously);
					window.ShowMergingOverlay(document, answer => reply.TrySetResult(answer));
					var choice = await reply.Task;
					if (choice == MergeConflictOverlayResults.Cancel) break;
					if (choice == MergeConflictOverlayResults.EditMerge)
					{
						var dialog = new MergeWindow(document, result =>
						{
							refresh = true;
							return Repo.dispatcher.RunAsync(() => document.SaveAndStage(Repo.repository, result));
						});
						if (!await dialog.ShowDialog<bool>(window)) break;
						continue;
					}
					refresh = true;
					await Repo.dispatcher.RunAsync(() =>
						document.AcceptSide(Repo.repository, choice == MergeConflictOverlayResults.UseOurs));
				}
			}
			catch (Exception ex)
			{
				window.ShowMessageOverlay("Could not resolve conflict", ex.Message);
			}
			finally
			{
				if (refresh) owner.Refresh();
				window.HideMergingOverlay();
			}
		}

		private void ChangesSelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (restoring) return;
			var list = (ListBox)sender;
			var other = list == stagedChangesListBox ? unstagedChangesListBox : stagedChangesListBox;
			if (list.SelectedItem is not FileState file)
			{
				if (other.SelectedItem == null) ClearPreview();
				return;
			}

			other.SelectedItems.Clear();
			LoadPreview(file, list == stagedChangesListBox);
		}

		// With a scroll position, the same file is being reloaded: replace its content
		// in one step instead of showing an empty preview in between.
		private void LoadPreview(FileState file, bool staged, Vector? scroll = null)
		{
			if (scroll == null) ClearPreview();
			else ++previewVersion;
			previewName.Text = file.filename;
			compareButton.IsEnabled = true;
			int version = previewVersion;
			Repo.dispatcher.InvokeAsync(() =>
			{
				if (version != previewVersion) return;
				var data = Repo.GetQuickViewData(file, true, staged);
				if (data is PreviewImageData images)
				{
					using (images) LoadImagePreview(images, version);
				}
				else
				{
					Dispatcher.UIThread.Post(() =>
					{
						if (version != previewVersion) return;
						ResetPreview();
						if (data is string text) ShowDiff(text, file.HasState(FileStates.Conflicted));
						else if (data is Exception error) AddRun("ERROR: " + error.Message, "DiffRemoved");
						else AddRun("<<< Invalid Preview Type >>>", null);
						if (scroll == null) return;
						previewScroll.UpdateLayout();
						previewScroll.Offset = scroll.Value;
					});
				}
			});
		}

		private void ClearPreview()
		{
			++previewVersion;
			previewName.Text = string.Empty;
			compareButton.IsEnabled = false;
			ResetPreview();
		}

		private void ResetPreview()
		{
			previewTextBox.ClearSelection();
			previewTextBox.Inlines.Clear();
			previewScroll.Offset = default;
			previewScroll.IsVisible = true;
			previewGrid.IsVisible = previewSingleGrid.IsVisible = false;
			ClearImage(previewImage);
			ClearImage(newImage);
			ClearImage(oldImage);

			static void ClearImage(Image image)
			{
				var source = image.Source as Bitmap;
				image.Source = null;
				source?.Dispose();
			}
		}

		private void AddRun(string text, string color, IBrush background = null)
		{
			var run = new Run(text);
			if (color != null) run.Bind(TextElement.ForegroundProperty, this.GetResourceObservable(color));
			if (background != null) run.Background = background;
			previewTextBox.Inlines.Add(run);
		}

		private void ShowDiff(string text, bool conflicted)
		{
			using var reader = new StringReader(text);
			var block = new StringBuilder();
			string color = null;
			IBrush background = null, conflictSide = null;
			var ours = new SolidColorBrush(Color.Parse("#4035BC67"));
			var theirs = new SolidColorBrush(Color.Parse("#4052A7FF"));

			// Keep adjacent lines in one run to limit the number of text elements on large diffs.
			while (reader.ReadLine() is string line)
			{
				string nextColor = null;
				IBrush nextBackground = null;
				if (conflicted && line.StartsWith("<<<<<<<", StringComparison.Ordinal))
				{
					nextColor = "DiffMarker";
					conflictSide = ours;
				}
				else if (conflictSide != null && line.StartsWith("=======", StringComparison.Ordinal))
				{
					nextColor = "DiffMarker";
					conflictSide = theirs;
				}
				else if (conflictSide != null && line.StartsWith(">>>>>>>", StringComparison.Ordinal))
				{
					nextColor = "DiffMarker";
					conflictSide = null;
				}
				else if (conflictSide != null) nextBackground = conflictSide;
				else if (line.StartsWith('+')) nextColor = "DiffAdded";
				else if (line.StartsWith('-')) nextColor = "DiffRemoved";
				else if (line.StartsWith("###", StringComparison.Ordinal)) nextColor = "DiffSection";

				if (color != nextColor || background != nextBackground)
				{
					if (block.Length > 0) AddRun(block.ToString(), color, background);
					block.Clear();
					color = nextColor;
					background = nextBackground;
				}
				block.Append(line).Append('\n');
			}
			if (block.Length > 0) AddRun(block.ToString(), color, background);
		}

		private static Bitmap LoadImage(Stream stream, string extension)
		{
			if (stream == null) return null;
			try
			{
				stream.Position = 0;
				// Magick.NET no longer ships Intel macOS binaries. Avalonia can decode
				// common raster formats directly there, including under Rosetta.
				if (OperatingSystem.IsMacOS() && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
					System.Runtime.InteropServices.Architecture.X64)
					return new Bitmap(stream);
				var format = extension switch
				{
					".tga" => MagickFormat.Tga,
					".svg" => MagickFormat.Svg,
					".psd" => MagickFormat.Psd,
					".pdf" => MagickFormat.Pdf,
					_ => MagickFormat.Unknown
				};
				using var image = new MagickImage(stream, new MagickReadSettings { Format = format });
				if (format == MagickFormat.Pdf) image.HasAlpha = false;
				using var png = new MemoryStream();
				image.Write(png, MagickFormat.Png);
				png.Position = 0;
				return new Bitmap(png);
			}
			catch (Exception error)
			{
				DebugLog.LogError("Failed to load image: " + error.Message);
				return null;
			}
		}

		private void LoadImagePreview(PreviewImageData data, int version)
		{
			bool single = !data.isMergeDiff && data.oldImage == null;
			bool merge = data.isMergeDiff;
			var current = LoadImage(data.newImage, data.imageExt);
			var original = single ? null : LoadImage(data.oldImage, data.imageExt);
			Dispatcher.UIThread.Post(() =>
			{
				if (version != previewVersion)
				{
					current?.Dispose();
					original?.Dispose();
					return;
				}
				ResetPreview();
				if (current == null && original == null)
				{
					AddRun("Failed to load image preview", "DiffRemoved");
					return;
				}
				previewScroll.IsVisible = false;
				previewSingleGrid.IsVisible = single;
				previewGrid.IsVisible = !single;
				if (single) previewImage.Source = current;
				else
				{
					oldImage.Source = original;
					newImage.Source = current;
					oldImageLabel.Content = original == null ? "N/A" : merge ? "Theirs" : "Old";
					newImageLabel.Content = current == null ? "N/A" : merge ? "Ours" : "New";
				}
			});
		}

		private void compareButton_Click(object sender, RoutedEventArgs e)
		{
			var file = (stagedChangesListBox.SelectedItem ?? unstagedChangesListBox.SelectedItem) as FileState;
			if (file == null)
			{
				MainWindow.singleton.ShowMessageOverlay("Alert", "No file selected to preview");
				return;
			}
			Compare(file, stagedChangesListBox.SelectedItem != null);
		}

		private async void Compare(FileState file, bool staged)
		{
			var window = MainWindow.singleton;
			window.ShowWaitingOverlay();
			try
			{
				var pair = await Repo.dispatcher.RunAsync(() => FileComparison.Read(Repo.repository, file, staged));
				window.HideWaitingOverlay();
				var dialog = new DiffWindow(file.filename, pair.LeftTitle, pair.LeftText, pair.RightTitle, pair.RightText);
				dialog.EnableStaging(Repo, file, staged, pair);
				// Owner activation can precede completion of ShowDialog. Refresh once.
				Comparing = true;
				try { await dialog.ShowDialog(window); }
				finally { Comparing = false; }
				if (dialog.IndexChanged) owner.QuickRefresh();
				else owner.RefreshIfDirty();
			}
			catch (Exception ex)
			{
				window.HideWaitingOverlay();
				window.ShowMessageOverlay("Cannot compare file", ex.Message);
			}
		}

		private void quickRefreshButton_Click(object sender, RoutedEventArgs e) => owner.QuickRefresh();

		private void simpleModeMenuItem_Click(object sender, RoutedEventArgs e) => SetSimpleMode(true);
		private void advancedModeMenuItem_Click(object sender, RoutedEventArgs e) => SetSimpleMode(false);

		private void SetSimpleMode(bool simple)
		{
			AppManager.settings.simpleMode = simple;
			commitAndPushButton.IsVisible = commitButton.IsVisible = pullButton.IsVisible = pushButton.IsVisible = !simple;
		}

		private bool PrepCommitMessage(out string message)
		{
			message = commitMessageTextBox.Text;
			if (string.IsNullOrEmpty(message) || message.Length < 3)
			{
				MainWindow.singleton.ShowMessageOverlay("Alert", "You must enter a valid commit message!");
				return false;
			}
			message = message.ReplaceLineEndings("\n");
			return true;
		}

		public void HandleConflics()
		{
			PromptResolve("Conflicts exist, resolve them now?");
		}

		private void PromptResolve(string prompt)
		{
			Dispatcher.UIThread.Post(() => MainWindow.singleton.ShowMessageOverlay("Error", prompt, MessageOverlayTypes.YesNo,
				result => { if (result == MessageOverlayResults.Ok) ResolveConflicts(); }));
		}

		private void Commit(string message, Action afterCommit = null)
		{
			Process(() =>
			{
				if (message != null)
				{
					if (!Repo.CommitStagedChanges(message, afterCommit == null))
					{
						if (afterCommit != null) Repo.Refresh();
						Error("Failed to commit changes");
						return;
					}
					Dispatcher.UIThread.Post(() => commitMessageTextBox.Text = string.Empty);
				}
				afterCommit?.Invoke();
			});
		}

		private void syncButton_Click(object sender, RoutedEventArgs e)
		{
			if (AppManager.settings.simpleMode && unstagedChangesListBox.ItemCount != 0)
			{
				MainWindow.singleton.ShowMessageOverlay("Alert", "You must stage all files first!\nOr use Advanced mode.");
				return;
			}
			string message = null;
			if (Repo.ChangesExist() && stagedChangesListBox.ItemCount != 0 && !PrepCommitMessage(out message)) return;
			Commit(message, () =>
			{
				var result = Repo.Sync();
				if (result == SyncMergeResults.Conflicts) HandleConflics();
				else if (result == SyncMergeResults.Error) Error("Failed to sync changes");
			});
		}

		private void commitAndPushButton_Click(object sender, RoutedEventArgs e)
		{
			if (!Repo.ChangesExist()) Process(Push);
			else CommitStaged(Push);
		}

		private void commitButton_Click(object sender, RoutedEventArgs e) => CommitStaged(null);

		private void CommitStaged(Action afterCommit)
		{
			if (Repo.ChangesExist() && stagedChangesListBox.ItemCount == 0)
			{
				MainWindow.singleton.ShowMessageOverlay("Error", "There are no staged files to commit");
				return;
			}
			if (PrepCommitMessage(out string message)) Commit(message, afterCommit);
		}

		internal void pullButton_Click(object sender, RoutedEventArgs e)
		{
			Process(() =>
			{
				var result = Repo.Pull();
				if (result == SyncMergeResults.Conflicts) PromptResolve("Conflicts exist after pull, resolve them now?");
				else if (result == SyncMergeResults.Error) Error("Failed to pull changes");
			});
		}

		private void Push()
		{
			if (!Repo.Push()) Error("Failed to push changes");
		}

		internal void pushButton_Click(object sender, RoutedEventArgs e) => Process(Push);
	}
}
