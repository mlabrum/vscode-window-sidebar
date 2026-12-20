using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static VSCodeWindowSidebar.NativeMethods;

namespace VSCodeWindowSidebar;

/// <summary>System tray icon via Shell_NotifyIcon, routed through the main window's message loop.</summary>
internal sealed class TrayIcon : IDisposable
{
	private const int CallbackMessage = 0x8000 + 1; // WM_APP + 1
	private const int WM_LBUTTONUP = 0x0202;
	private const int WM_RBUTTONUP = 0x0205;

	private readonly HwndSource _source;
	private readonly Action _onLeftClick;
	private readonly Action _onRightClick;
	private readonly IntPtr _hIcon;
	private readonly int _taskbarCreatedMessage;
	private NOTIFYICONDATA _data;

	public TrayIcon(HwndSource source, string tooltip, Action onLeftClick, Action onRightClick)
	{
		_source = source;
		_onLeftClick = onLeftClick;
		_onRightClick = onRightClick;
		_hIcon = CreateIcon();
		_taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

		_data = new NOTIFYICONDATA
		{
			cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
			hWnd = source.Handle,
			uID = 1,
			uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
			uCallbackMessage = CallbackMessage,
			hIcon = _hIcon,
			szTip = tooltip,
		};

		_source.AddHook(WndProc);
		Shell_NotifyIcon(NIM_ADD, ref _data);
	}

	private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
	{
		if (msg == CallbackMessage)
		{
			switch (lParam.ToInt64() & 0xFFFF)
			{
				case WM_LBUTTONUP: _onLeftClick(); break;
				case WM_RBUTTONUP: _onRightClick(); break;
			}
			handled = true;
		}
		else if (msg == _taskbarCreatedMessage)
		{
			// Explorer restarted and forgot every tray icon.
			Shell_NotifyIcon(NIM_ADD, ref _data);
		}
		return IntPtr.Zero;
	}

	public void Dispose()
	{
		Shell_NotifyIcon(NIM_DELETE, ref _data);
		_source.RemoveHook(WndProc);
		DestroyIcon(_hIcon);
	}

	// Drawn at runtime so the project needs no .ico asset: a window with a sidebar on its left.
	private static IntPtr CreateIcon()
	{
		const int size = 32;

		var frame = new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1F));
		var accent = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6));

		var visual = new DrawingVisual();
		using (DrawingContext dc = visual.RenderOpen())
		{
			dc.DrawRectangle(accent, null, new Rect(1, 3, 30, 26));
			dc.DrawRectangle(frame, null, new Rect(3, 5, 26, 22));
			dc.DrawRectangle(accent, null, new Rect(3, 5, 11, 22));
			dc.DrawRectangle(Brushes.White, null, new Rect(5, 9, 7, 2));
			dc.DrawRectangle(Brushes.White, null, new Rect(5, 15, 7, 2));
			dc.DrawRectangle(Brushes.White, null, new Rect(5, 21, 7, 2));
		}

		var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
		bitmap.Render(visual);

		byte[] colour = new byte[size * size * 4];
		bitmap.CopyPixels(colour, size * 4, 0);

		// 1bpp AND mask: a set bit means "transparent".
		byte[] mask = new byte[size * size / 8];
		for (int i = 0; i < size * size; i++)
		{
			if (colour[i * 4 + 3] == 0)
				mask[i / 8] |= (byte)(0x80 >> (i % 8));
		}

		return NativeMethods.CreateIcon(IntPtr.Zero, size, size, 1, 32, mask, colour);
	}
}
