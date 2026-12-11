# The hotkey route: what is known, and the experiment

`Win+V` is the default binding he chose. Windows uses it for its own clipboard
history, so this is the one design question that a decision cannot settle and
only his machine can answer.

## What is certain from the API contract

- `RegisterHotKey(MOD_WIN, VK_V)` fails while Windows clipboard history is on.
  The shell owns the combination and `GetLastError` reports
  `ERROR_HOTKEY_ALREADY_REGISTERED` (1409). No flag changes that.
- The only way to take a combination the shell reserved is a low-level keyboard
  hook, `SetWindowsHookEx(WH_KEYBOARD_LL)`, which sees keystrokes before the
  target application and can swallow one by returning 1.
- A low-level hook runs on the thread that installed it and needs that thread to
  pump messages. It can be refused by security policy, and input aimed at a
  higher-integrity window does not reach a normal-integrity hook.

## What the experiment answers

`tools/hotkey-experiment.ps1`, run on his machine, reports in this shape:

```
windows=<product> build <number> (<display version>)
clipboard_history=on|off
register_win_v=ok | failed:1409 (...)
register_fallback_ctrl_alt_v=ok | failed:<code>
hook_install=ok | failed:<code>
hook_saw_win_v=<count>
hook_foreground_at_press=<process>
windows_panel_opened_pass_through=True|False
hook_swallowed=<count>
windows_panel_opened_swallowed=True|False
hook_saw_win_v_elevated=<count>
hook_foreground_elevated=<process>
verdict=register_or_hook | hook | fallback
```

How to read the verdict:

| Verdict | Meaning | What ships |
| --- | --- | --- |
| `register_or_hook` | `RegisterHotKey` accepts `Win+V` on this machine, so the ordinary path is enough | `RegisterHotKey` source, hook kept as the second option |
| `hook` | `Win+V` needs the hook, and the hook sees and swallows it | Hook source for `Win+V`, fallback binding armed |
| `fallback` | Neither works, or the hook never sees the key | `Ctrl+Alt+V` as the default, with the reason shown in settings |

## Status

Not yet run. Until the verdict line exists in this file, the app must not claim
`Win+V` works: M5 ships the hook implemented and `Ctrl+Alt+V` as the default
binding, and the settings window says which source is live.
