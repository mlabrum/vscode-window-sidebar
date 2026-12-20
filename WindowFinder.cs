using System.Diagnostics;
using System.Text;
using System.Windows.Media;
using static VSCodeWindowSidebar.NativeMethods;

namespace VSCodeWindowSidebar;

/// <summary>One Claude Code session shown under a window row.</summary>
public sealed record SessionInfo(string Title, string StateText, Brush Dot, bool IsWorking);

public sealed record WindowItem(IntPtr Handle, string Name, string Detail, string Initial, Brush Badge, bool IsActive)
{
	public IReadOnlyList<SessionInfo> Sessions { get; init; } = [];

	/// <summary>Most urgent session state, drawn on the badge; transparent when there are no sessions.</summary>
	public Brush StatusDot { get; init; } = Brushes.Transparent;

	// The list is rebuilt on every poll; value equality lets the UI skip refreshes when nothing changed.
	public bool Equals(WindowItem? other) =>
		other is not null
		&& Handle == other.Handle
		&& Name == other.Name
		&& Detail == other.Detail
		&& IsActive == other.IsActive
		&& Sessions.SequenceEqual(other.Sessions);

	public override int GetHashCode() => HashCode.Combine(Handle, Name, Detail, IsActive);
}

internal static class WindowFinder
{
	// Process names (without .exe) whose top-level windows are listed.
	private static readonly HashSet<string> ProcessNames = new(StringComparer.OrdinalIgnoreCase)
	{
		"Code",
		"Code - Insiders",
	};

	private static readonly string[] TitleSuffixes =
	[
		" - Visual Studio Code - Insiders",
		" - Visual Studio Code",
	];

	private static readonly Brush[] Palette = CreatePalette(
		"#3B82F6", "#10B981", "#F59E0B", "#EF4444", "#8B5CF6",
		"#EC4899", "#14B8A6", "#F97316", "#6366F1", "#84CC16");

	public static List<WindowItem> GetWindows(IntPtr activeHandle)
	{
		var items = new List<WindowItem>();
		var processNameByPid = new Dictionary<uint, string?>();
		var buffer = new StringBuilder(1024);

		EnumWindows((hWnd, _) =>
		{
			if (!IsWindowVisible(hWnd) || GetWindow(hWnd, GW_OWNER) != IntPtr.Zero || GetWindowTextLength(hWnd) == 0)
				return true;

			buffer.Clear();
			GetClassName(hWnd, buffer, buffer.Capacity);
			if (buffer.ToString() != "Chrome_WidgetWin_1")
				return true;

			GetWindowThreadProcessId(hWnd, out uint pid);
			if (!processNameByPid.TryGetValue(pid, out string? processName))
			{
				try { using var p = Process.GetProcessById((int)pid); processName = p.ProcessName; }
				catch { processName = null; }
				processNameByPid[pid] = processName;
			}
			if (processName is null || !ProcessNames.Contains(processName))
				return true;

			buffer.Clear();
			GetWindowText(hWnd, buffer, buffer.Capacity);
			var (name, detail) = ParseTitle(buffer.ToString());
			items.Add(new WindowItem(hWnd, name, detail, InitialOf(name), BadgeFor(name), hWnd == activeHandle));
			return true;
		}, IntPtr.Zero);

		// EnumWindows returns Z-order, which changes on every switch; sort so rows stay put.
		items.Sort((a, b) =>
		{
			int byName = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
			return byName != 0 ? byName : a.Handle.CompareTo(b.Handle);
		});

		AttachSessions(items);
		return items;
	}

	private static readonly Brush WorkingBrush = Frozen("#60A5FA");
	private static readonly Brush FinishedBrush = Frozen("#34D399");
	private static readonly Brush WaitingBrush = Frozen("#FBBF24");
	private static readonly Brush IdleBrush = Frozen("#6B7280");

	/// <summary>Attaches Claude Code sessions to the window whose folder matches the session's working directory.</summary>
	private static void AttachSessions(List<WindowItem> items)
	{
		if (items.Count == 0)
			return;

		List<SessionRecord> records = SessionStore.LoadAll();
		if (records.Count == 0)
			return;

		string[] folderNames = items.Select(i => FolderNameOf(i.Name)).ToArray();
		var byWindow = new List<SessionRecord>?[items.Count];

		foreach (SessionRecord record in records)
		{
			// The title only carries the folder's name, so match on that: the cwd's own name first, then its parents.
			string[] segments = record.Cwd.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
			int window = -1;
			for (int s = segments.Length - 1; s >= 0 && window < 0; s--)
				window = Array.FindIndex(folderNames, n => n.Equals(segments[s], StringComparison.OrdinalIgnoreCase));

			if (window >= 0)
				(byWindow[window] ??= []).Add(record);
		}

		for (int i = 0; i < items.Count; i++)
		{
			if (byWindow[i] is not { } sessions)
				continue;

			sessions.Sort((a, b) => b.Updated.CompareTo(a.Updated));
			items[i] = items[i] with
			{
				Sessions = sessions.Select(ToInfo).ToList(),
				StatusDot = sessions.Select(s => s.State).Contains(SessionRecord.Waiting) ? WaitingBrush
					: sessions.Any(s => s.State == SessionRecord.Working) ? WorkingBrush
					: sessions.Any(s => s.State == SessionRecord.Finished) ? FinishedBrush
					: IdleBrush,
			};
		}
	}

	private static SessionInfo ToInfo(SessionRecord record)
	{
		string title = record.Title.Length > 0 ? record.Title : "Claude session";
		return record.State switch
		{
			SessionRecord.Working => new SessionInfo(title, "Working", WorkingBrush, true),
			SessionRecord.Finished => new SessionInfo(title, "Finished", FinishedBrush, false),
			SessionRecord.Waiting => new SessionInfo(title, "Needs you", WaitingBrush, false),
			_ => new SessionInfo(title, "Idle", IdleBrush, false),
		};
	}

	// "repo (Workspace)" / "repo [WSL: Ubuntu]" -> "repo"
	private static string FolderNameOf(string windowName)
	{
		int cut = windowName.IndexOfAny(['(', '[']);
		return (cut > 0 ? windowName[..cut] : windowName).Trim();
	}

	private static Brush Frozen(string colour)
	{
		var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));
		brush.Freeze();
		return brush;
	}

	// Default VS Code title: "<active editor> - <folder/workspace> - Visual Studio Code"
	private static (string Name, string Detail) ParseTitle(string title)
	{
		foreach (string suffix in TitleSuffixes)
		{
			if (title.EndsWith(suffix, StringComparison.Ordinal))
			{
				title = title[..^suffix.Length];
				break;
			}
		}

		int idx = title.LastIndexOf(" - ", StringComparison.Ordinal);
		return idx < 0 ? (title, "") : (title[(idx + 3)..], title[..idx]);
	}

	private static string InitialOf(string name)
	{
		foreach (char c in name)
		{
			if (char.IsLetterOrDigit(c))
				return char.ToUpperInvariant(c).ToString();
		}
		return "?";
	}

	private static Brush BadgeFor(string name)
	{
		// FNV-1a so a folder keeps the same colour across runs.
		uint hash = 2166136261;
		foreach (char c in name)
			hash = (hash ^ c) * 16777619;
		return Palette[hash % (uint)Palette.Length];
	}

	private static Brush[] CreatePalette(params string[] colours) => colours.Select(Frozen).ToArray();
}
