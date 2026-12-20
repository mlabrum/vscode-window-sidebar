using System.Windows;

namespace VSCodeWindowSidebar;

public partial class App : Application
{
	private Mutex? _singleInstance;

	protected override void OnStartup(StartupEventArgs e)
	{
		_singleInstance = new Mutex(true, "VSCodeWindowSidebar.SingleInstance", out bool isNew);
		if (!isNew)
		{
			Shutdown();
			return;
		}
		base.OnStartup(e);
	}
}
