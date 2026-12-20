namespace VSCodeWindowSidebar;

internal static class Program
{
	[STAThread]
	private static int Main(string[] args)
	{
		// Hook mode: invoked by Claude Code on session events. Must stay fast, so it returns before any WPF type is touched.
		if (args.Contains("--hook"))
			return ClaudeHook.Run();

		var app = new App();
		app.InitializeComponent();
		return app.Run();
	}
}
