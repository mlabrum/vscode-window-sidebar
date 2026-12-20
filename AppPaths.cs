using System.IO;

namespace VSCodeWindowSidebar;

internal static class AppPaths
{
	/// <summary>%USERPROFILE%\.vscode-window-sidebar — shared by the sidebar and the Claude Code hook.</summary>
	public static readonly string DataDir = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vscode-window-sidebar");

	public static readonly string SettingsFile = Path.Combine(DataDir, "settings.json");

	/// <summary>One JSON file per live Claude Code session, written by the hook.</summary>
	public static readonly string SessionsDir = Path.Combine(DataDir, "sessions");
}
