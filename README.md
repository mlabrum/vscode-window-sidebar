# VS Code Window Sidebar

A small Windows (.NET / WPF, no other dependencies) utility: push the mouse against the left edge of your leftmost monitor and a
sidebar slides out listing every open VS Code window. Click one to switch to it.

- Rows show the folder/workspace name, with the active editor underneath.
- Rows are sorted alphabetically so they stay in the same place.
- The window you were last in is highlighted.
- System tray icon: left-click toggles the sidebar; right-click (the icon or the sidebar) for **Start with Windows** and **Exit**.

- Drag the sidebar's right edge to resize it (160–800px). The width is saved to
  `%USERPROFILE%\.vscode-window-sidebar\settings.json`; **Reset width** in the menu restores the default.
- Claude Code sessions are listed under the window they run in, as **Working**, **Needs you**, **Finished** or **Idle**.

## Claude Code session status

The same exe doubles as a Claude Code hook: `VSCodeWindowSidebar.exe --hook` reads the hook event from stdin and
writes one small file per session to `%USERPROFILE%\.vscode-window-sidebar\sessions`. The sidebar reads those files
and matches each session to a window by the folder name of its working directory.

Register it in `~/.claude/settings.json` for `UserPromptSubmit`, `PostToolUse`, `Notification` and `Stop`
(with `"async": true` so Claude Code never waits on it) and `SessionEnd`:

```json
{ "type": "command", "command": "<path-to-repo>/bin/Release/net10.0-windows/VSCodeWindowSidebar.exe --hook", "async": true }
```

Replace `<path-to-repo>` with where you cloned this repo, using forward slashes (e.g. `C:/src/vscode-window-sidebar`).

- Only sessions that have had activity since the hooks were added show up.
- An interrupted turn fires no `Stop`, so it shows **Working** until the transcript has been quiet for 15 minutes, then **Idle**.
- Sessions whose folder matches no open VS Code window are not shown.

## Build and run

Requires the .NET 10 SDK.

```powershell
dotnet build -c Release
```

```powershell
.\bin\Release\net10.0-windows\VSCodeWindowSidebar.exe
```

## Notes

- Windows are found by process name (`Code`, `Code - Insiders`) — add forks such as Cursor in `WindowFinder.cs`.
- Names are parsed from the default VS Code `window.title` format (`file - folder - Visual Studio Code`).
