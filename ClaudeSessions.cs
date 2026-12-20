using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VSCodeWindowSidebar;

/// <summary>State of one Claude Code session, as last reported by a hook.</summary>
internal sealed class SessionRecord
{
	public const string Working = "working";
	public const string Finished = "finished";
	public const string Waiting = "waiting";

	public string SessionId { get; set; } = "";
	public string Cwd { get; set; } = "";
	public string State { get; set; } = "";
	public string Title { get; set; } = "";
	public string TranscriptPath { get; set; } = "";
	public DateTime Updated { get; set; }
}

// Source-generated serialisation: reflection-based JSON roughly doubles the hook's start-up time.
[JsonSerializable(typeof(SessionRecord))]
internal sealed partial class SessionJsonContext : JsonSerializerContext;

internal static class SessionStore
{
	private static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

	// Stop doesn't fire when a turn is interrupted, so "working" with a silent transcript is treated as idle.
	private static readonly TimeSpan WorkingStaleAfter = TimeSpan.FromMinutes(15);

	public static string PathFor(string sessionId)
	{
		var safe = new StringBuilder(sessionId.Length);
		foreach (char c in sessionId)
			safe.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_');
		return Path.Combine(AppPaths.SessionsDir, safe + ".json");
	}

	public static SessionRecord? Read(string path)
	{
		try
		{
			return JsonSerializer.Deserialize(File.ReadAllText(path), SessionJsonContext.Default.SessionRecord);
		}
		catch
		{
			return null;
		}
	}

	public static void Write(SessionRecord record)
	{
		Directory.CreateDirectory(AppPaths.SessionsDir);
		string path = PathFor(record.SessionId);
		string temp = path + "." + Environment.ProcessId + ".tmp";
		File.WriteAllText(temp, JsonSerializer.Serialize(record, SessionJsonContext.Default.SessionRecord));
		File.Move(temp, path, overwrite: true);
	}

	public static void Delete(string sessionId)
	{
		try { File.Delete(PathFor(sessionId)); } catch { }
	}

	/// <summary>All live sessions, with expired ones removed and silent "working" ones downgraded to idle.</summary>
	public static List<SessionRecord> LoadAll()
	{
		var records = new List<SessionRecord>();
		if (!Directory.Exists(AppPaths.SessionsDir))
			return records;

		DateTime now = DateTime.UtcNow;
		foreach (string path in Directory.EnumerateFiles(AppPaths.SessionsDir, "*.json"))
		{
			SessionRecord? record = Read(path);
			if (record is null)
				continue;

			if (now - record.Updated > MaxAge)
			{
				try { File.Delete(path); } catch { }
				continue;
			}

			if (record.State == SessionRecord.Working && now - LastActivity(record) > WorkingStaleAfter)
				record.State = "";

			records.Add(record);
		}
		return records;
	}

	private static DateTime LastActivity(SessionRecord record)
	{
		DateTime last = record.Updated;
		try
		{
			if (record.TranscriptPath.Length > 0 && File.Exists(record.TranscriptPath))
			{
				DateTime written = File.GetLastWriteTimeUtc(record.TranscriptPath);
				if (written > last)
					last = written;
			}
		}
		catch { }
		return last;
	}
}

/// <summary>
/// Entry point for <c>VSCodeWindowSidebar.exe --hook</c>. Claude Code pipes the hook event as JSON on stdin;
/// this records the session's state for the sidebar and exits. It never prints anything or fails the hook.
/// </summary>
internal static class ClaudeHook
{
	public static int Run()
	{
		try
		{
			using var reader = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
			using JsonDocument doc = JsonDocument.Parse(reader.ReadToEnd());
			Handle(doc.RootElement);
		}
		catch
		{
			// A status indicator must never get in Claude Code's way.
		}
		return 0;
	}

	private static void Handle(JsonElement input)
	{
		string sessionId = Str(input, "session_id");
		if (sessionId.Length == 0)
			return;

		string eventName = Str(input, "hook_event_name");
		if (eventName == "SessionEnd")
		{
			SessionStore.Delete(sessionId);
			return;
		}

		SessionRecord? existing = SessionStore.Read(SessionStore.PathFor(sessionId));
		string? state = eventName switch
		{
			"UserPromptSubmit" => SessionRecord.Working,
			"Stop" => SessionRecord.Finished,
			"Notification" => IsBlockingNotification(input) ? SessionRecord.Waiting : null,
			// A tool finishing means any permission prompt was answered. Skip the write in the common case.
			"PostToolUse" => existing is null || existing.State == SessionRecord.Waiting ? SessionRecord.Working : null,
			_ => null,
		};
		if (state is null)
			return;

		var record = existing ?? new SessionRecord { SessionId = sessionId };
		record.State = state;
		record.Updated = DateTime.UtcNow;

		string cwd = Str(input, "cwd");
		if (cwd.Length > 0)
			record.Cwd = cwd;

		string transcript = Str(input, "transcript_path");
		if (transcript.Length > 0)
			record.TranscriptPath = transcript;

		if (eventName == "UserPromptSubmit")
		{
			string title = FirstLine(Str(input, "prompt"));
			if (title.Length > 0)
				record.Title = title;
		}

		SessionStore.Write(record);
	}

	// Permission prompts and questions block the session; the "idle for a while" reminder does not.
	private static bool IsBlockingNotification(JsonElement input)
	{
		string type = Str(input, "notification_type");
		if (type.Length > 0)
			return type is "permission_prompt" or "elicitation_dialog" or "agent_needs_input";

		string message = Str(input, "message");
		return message.Contains("permission", StringComparison.OrdinalIgnoreCase)
			|| message.Contains("approval", StringComparison.OrdinalIgnoreCase);
	}

	private static string Str(JsonElement element, string name) =>
		element.ValueKind == JsonValueKind.Object
		&& element.TryGetProperty(name, out JsonElement value)
		&& value.ValueKind == JsonValueKind.String
			? value.GetString() ?? ""
			: "";

	private static string FirstLine(string text)
	{
		foreach (string line in text.Split('\n'))
		{
			string trimmed = line.Trim();
			if (trimmed.Length > 0)
				return trimmed.Length > 140 ? trimmed[..140] + "…" : trimmed;
		}
		return "";
	}
}
