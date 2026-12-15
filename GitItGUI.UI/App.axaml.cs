using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GitItGUI.Core;

namespace GitItGUI.UI;

public partial class App : Application
{
	[STAThread]
	public static int Main(string[] args)
	{
		AppDomain.CurrentDomain.UnhandledException += (_, e) => DebugLog.LogError(e.ExceptionObject);
		return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
	}

	public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();

	public override void Initialize() => AvaloniaXamlLoader.Load(this);

	public override void OnFrameworkInitializationCompleted()
	{
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
			desktop.MainWindow = new MainWindow();

		base.OnFrameworkInitializationCompleted();
	}
}
