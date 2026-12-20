using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using static VSCodeWindowSidebar.NativeMethods;

namespace VSCodeWindowSidebar;

public partial class MainWindow : Window
{
	private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
	private const string RunValueName = "VSCodeWindowSidebar";

	private readonly DispatcherTimer _pollTimer;
	private readonly DispatcherTimer _collapseTimer;
	private IntPtr _hwnd;
	private IntPtr _lastForeground;
	private bool _expanded;
	private List<WindowItem> _items = [];
	private TrayIcon? _trayIcon;
	private readonly ContextMenu _menu;
	private readonly Settings _settings = Settings.Load();
	private bool _resizing;

	public MainWindow()
	{
		InitializeComponent();
		_menu = BuildMenu();
		Slide.X = -_settings.Width;

		_pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
		_pollTimer.Tick += (_, _) => Poll();

		_collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
		_collapseTimer.Tick += (_, _) =>
		{
			_collapseTimer.Stop();
			if (!Root.IsMouseOver && !_menu.IsOpen && !_resizing)
				SetExpanded(false);
		};

		SourceInitialized += OnSourceInitialized;
		Closed += (_, _) =>
		{
			SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
			_trayIcon?.Dispose();
		};
	}

	private void OnSourceInitialized(object? sender, EventArgs e)
	{
		_hwnd = new WindowInteropHelper(this).Handle;

		// Keep the sidebar out of Alt+Tab.
		long exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
		SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(exStyle | WS_EX_TOOLWINDOW));

		PlaceOnLeftEdge();
		SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

		Panel.ContextMenu = _menu;
		_trayIcon = new TrayIcon(
			HwndSource.FromHwnd(_hwnd),
			"VS Code Window Sidebar",
			onLeftClick: () => SetExpanded(!_expanded),
			onRightClick: () =>
			{
				// The menu only dismisses on click-away if our window is foreground when it opens.
				SetForegroundWindow(_hwnd);
				_menu.IsOpen = true;
			});

		_pollTimer.Start();
	}

	/// <summary>Menu shared by the tray icon and right-click on the sidebar.</summary>
	private ContextMenu BuildMenu()
	{
		var startup = new MenuItem { Header = "Start with Windows", IsCheckable = true };
		startup.Click += (_, _) => SetStartupEnabled(startup.IsChecked);

		var exit = new MenuItem { Header = "Exit" };
		exit.Click += (_, _) => Close();

		var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
		var resetWidth = new MenuItem { Header = "Reset width" };
		resetWidth.Click += (_, _) =>
		{
			SetPanelWidth(Settings.DefaultWidth);
			_settings.Save();
		};

		menu.Items.Add(startup);
		menu.Items.Add(resetWidth);
		menu.Items.Add(new Separator());
		menu.Items.Add(exit);
		menu.Opened += (_, _) => startup.IsChecked = IsStartupEnabled();
		menu.Closed += (_, _) =>
		{
			_collapseTimer.Stop();
			_collapseTimer.Start();
		};
		return menu;
	}

	private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(PlaceOnLeftEdge);

	/// <summary>Docks the window to the left edge of the leftmost monitor, full work-area height.</summary>
	private void PlaceOnLeftEdge()
	{
		IntPtr leftmost = IntPtr.Zero;
		int minLeft = int.MaxValue;
		EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT rect, IntPtr _) =>
		{
			if (rect.Left < minLeft)
			{
				minLeft = rect.Left;
				leftmost = hMonitor;
			}
			return true;
		}, IntPtr.Zero);

		if (leftmost == IntPtr.Zero)
			return;

		var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
		if (!GetMonitorInfo(leftmost, ref info))
			return;

		double scale = GetDpiForMonitor(leftmost, 0, out uint dpiX, out _) == 0 ? dpiX / 96.0 : 1.0;
		int width = (int)Math.Round(_settings.Width * scale);

		// Twice: the first move can cross a DPI boundary, after which WPF rescales the window itself.
		for (int i = 0; i < 2; i++)
			SetWindowPos(_hwnd, HWND_TOPMOST, info.rcWork.Left, info.rcWork.Top, width, info.rcWork.Height, SWP_NOACTIVATE);
	}

	private void Poll()
	{
		IntPtr foreground = GetForegroundWindow();
		if (foreground != IntPtr.Zero && foreground != _hwnd)
			_lastForeground = foreground;

		if (_expanded)
			RefreshList();
	}

	private void RefreshList()
	{
		var items = WindowFinder.GetWindows(_lastForeground);
		if (items.SequenceEqual(_items))
			return;

		_items = items;
		List.ItemsSource = items;
		EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
	}

	private void SetExpanded(bool expanded)
	{
		if (_expanded == expanded)
			return;
		_expanded = expanded;

		if (expanded)
			RefreshList();

		var animation = new DoubleAnimation(expanded ? 0 : -_settings.Width, TimeSpan.FromMilliseconds(140))
		{
			EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
		};
		Slide.BeginAnimation(TranslateTransform.XProperty, animation);
	}

	private void OnRootMouseEnter(object sender, MouseEventArgs e)
	{
		_collapseTimer.Stop();
		SetExpanded(true);
	}

	private void OnRootMouseLeave(object sender, MouseEventArgs e)
	{
		_collapseTimer.Stop();
		_collapseTimer.Start();
	}

	private void OnResizeGripDown(object sender, MouseButtonEventArgs e)
	{
		_resizing = true;
		ResizeGrip.CaptureMouse();
		e.Handled = true;
	}

	private void OnResizeGripMove(object sender, MouseEventArgs e)
	{
		if (_resizing)
			SetPanelWidth(e.GetPosition(this).X);
	}

	private void OnResizeGripUp(object sender, MouseButtonEventArgs e)
	{
		if (!_resizing)
			return;

		_resizing = false;
		ResizeGrip.ReleaseMouseCapture();
		_settings.Save();

		_collapseTimer.Stop();
		_collapseTimer.Start();
	}

	private void SetPanelWidth(double width)
	{
		width = Math.Round(Math.Clamp(width, Settings.MinWidth, Settings.MaxWidth));
		if (width == _settings.Width)
			return;

		_settings.Width = width;
		PlaceOnLeftEdge();

		// A collapsed panel has to stay fully off-screen at its new width.
		if (!_expanded)
		{
			Slide.BeginAnimation(TranslateTransform.XProperty, null);
			Slide.X = -width;
		}
	}

	private void OnItemClick(object sender, RoutedEventArgs e)
	{
		if (((Button)sender).DataContext is not WindowItem item)
			return;

		if (IsIconic(item.Handle))
			ShowWindow(item.Handle, SW_RESTORE);
		SetForegroundWindow(item.Handle);

		_lastForeground = item.Handle;
		SetExpanded(false);
	}

	private static void SetStartupEnabled(bool enabled)
	{
		using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
		if (enabled && Environment.ProcessPath is string exe)
			key.SetValue(RunValueName, $"\"{exe}\"");
		else
			key.DeleteValue(RunValueName, throwOnMissingValue: false);
	}

	private static bool IsStartupEnabled()
	{
		using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
		return key?.GetValue(RunValueName) is not null;
	}
}
