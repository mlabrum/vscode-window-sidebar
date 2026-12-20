using System.IO;
using System.Text.Json;

namespace VSCodeWindowSidebar;

/// <summary>User settings, stored as JSON in %USERPROFILE%\.vscode-window-sidebar\settings.json.</summary>
internal sealed class Settings
{
	public const double DefaultWidth = 300;
	public const double MinWidth = 160;
	public const double MaxWidth = 800;

	private static readonly string FilePath = AppPaths.SettingsFile;

	private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

	/// <summary>Sidebar width in device-independent pixels.</summary>
	public double Width { get; set; } = DefaultWidth;

	public static Settings Load()
	{
		Settings settings;
		try
		{
			settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
		}
		catch
		{
			// Missing or corrupt file: fall back to defaults.
			settings = new Settings();
		}

		settings.Width = double.IsFinite(settings.Width) ? Math.Clamp(settings.Width, MinWidth, MaxWidth) : DefaultWidth;
		return settings;
	}

	public void Save()
	{
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
			File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
		}
		catch
		{
			// Not worth crashing over; the width just won't persist.
		}
	}
}
