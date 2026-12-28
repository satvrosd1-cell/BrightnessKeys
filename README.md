# BrightnessKeys

**Make your keyboard's brightness keys control your external monitors on Windows, and see volume, brightness, Caps Lock and Num Lock on screen like on a laptop.**

[**Download**](../../releases/latest)

![The on-screen display for volume, brightness, mute and Caps Lock, in dark and light mode](images/osd.png)

On a desktop PC, the brightness keys usually do nothing useful: Windows generally controls only built-in laptop screens. BrightnessKeys listens for those keys and sets the brightness on the monitors themselves, over DDC/CI.

## Features

- **Brightness keys for external monitors.** Each press changes every connected monitor by 10%. Hold the key to keep going.
- **On-screen display** for volume, mute, brightness, Caps Lock and Num Lock.
- **Matches Windows:** your accent colour, light or dark mode.
- **Stays out of the way:** it never takes a click or the keyboard focus, and it keeps away from games in exclusive full screen.
- **Small and private:** three C# files, no network code, nothing to install first.

## Requirements

- Windows 10 or 11 (tested on Windows 11)
- For brightness: a monitor with DDC/CI, switched on in the monitor's own menu, and a keyboard that sends the standard brightness keys

## Install

1. Download **`BrightnessKeys-1.0.0.zip`** from the [latest release](../../releases/latest) and extract it to a folder you will keep.
2. Double-click `BrightnessKeys.exe`. It has no window: press Caps Lock to see that it runs.
3. To start it every time you sign in, open PowerShell in that folder and run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\add-to-startup.ps1
   ```

The program is not code-signed, so Windows may show a "Windows protected your PC" warning. If you prefer, build it yourself instead.

### Build it yourself

You need nothing but the C# compiler that comes with Windows. Click **Code > Download ZIP** above, extract it, open PowerShell in that folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

**Uninstall:** press Win+R, open `shell:startup` and delete `BrightnessKeys`. Then end `BrightnessKeys` in Task Manager and delete the folder.

## Troubleshooting

| Problem | What to check |
| --- | --- |
| The brightness doesn't change | Turn on DDC/CI in the monitor's menu, then run `BrightnessKeys.exe --test` and read `BrightnessKeys.log` |
| Nothing happens when I press the keys | The keyboard may handle them itself. If Windows' own brightness slider moves when you press them, they are the standard keys |
| No volume or brightness display | Windows Explorer already shows its own, so this one appears only when Explorer is not the desktop shell. Caps Lock and Num Lock always appear |
| No Caps Lock display in one program | It may not appear while a program running as administrator is in front |

## Command line

| Command | What it does |
| --- | --- |
| `BrightnessKeys.exe` | Runs in the background |
| `BrightnessKeys.exe --step -1` | Changes every monitor by that many steps, then exits |
| `BrightnessKeys.exe --test` | Dims each monitor by one step and restores it; the result is in the log |
| `BrightnessKeys.exe --preview DIR` | Saves pictures of the on-screen display to a folder |

## Privacy

It listens for the brightness and volume keys and checks whether Caps Lock or Num Lock was pressed. It does not read what you type. `BrightnessKeys.log`, beside the program, holds brightness changes and errors, and starts empty each time.

## How it works

- `BrightnessKeys.cs`: Raw Input for the keys, DDC/CI (`SetVCPFeature`, code 0x10) for the monitors
- `Osd.cs`: the on-screen display, a layered click-through window
- `Volume.cs`: volume and mute changes from Windows Core Audio

Bug reports and ideas are welcome in [Issues](../../issues). Please include your monitor model and the log.

## License

[MIT](LICENSE). Written with Claude Code.
