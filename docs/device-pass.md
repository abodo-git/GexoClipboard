# His device pass: one command, five questions

Everything that needs a person at the screen is in one command. From the folder with
`gxcbprobe.exe`:

```
.\gxcbprobe.exe device --store "%LOCALAPPDATA%\GexoClipboard" --out "%USERPROFILE%\Desktop\gexo-device.txt"
```

It asks five questions, one at a time, with the setup and what to expect on screen before each.
He types `y` or `n` and presses Enter. It writes the answers to the file and says which checks
did not pass. Nothing in it measures anything it cannot see; it records what he saw, which is the
only honest source for these five.

The checks, in the order it asks them:

1. **Focus comes back, three apps.** Notepad, a browser and File Explorer: press the hotkey, pick
   with Enter, and the caret returns to that window.
2. **Focus comes back, elevated.** The same in a Notepad opened as administrator. If Windows
   refuses to give focus back across the elevation boundary, that is a Windows limitation worth
   knowing about rather than a crash, and the answer records which happened.
3. **Two monitors, two scales.** 100% on one and 150% on the other: the palette is crisp and
   fully visible on both, nothing cut off.
4. **Arabic and RTL.** Copy an Arabic sentence, type Arabic in the search box: right to left,
   no boxes, no reversed letters.
5. **The tray menu.** Right-click the icon: Open, Settings, Pause, Quit, and Open brings up the
   palette.

Run it twice if a check fails and the second run passes, and keep both files: a focus problem
that comes and goes is worth knowing about before it becomes a report.

CI lists all five on every build (`gxcbprobe device` with no terminal attached prints them and
says it needs a person), so the command cannot quietly disappear.
