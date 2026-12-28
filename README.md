# BrightnessKeys

A small Windows program for desktop PCs with external monitors:

- **Brightness keys that work.** The keyboard's brightness keys change every external monitor. Windows' own brightness control generally covers only built-in laptop screens.
- **An on-screen display** for volume, mute, brightness, Caps Lock and Num Lock, in your Windows accent colour and light or dark mode.

![The on-screen display](images/osd.png)

## Install

There is no download: you build it with the C# compiler that comes with Windows. In PowerShell, in this folder:

```powershell
.\build.ps1
.\add-to-startup.ps1
```

The second line starts it and makes it start with Windows. If PowerShell refuses to run scripts, put `powershell -ExecutionPolicy Bypass -File` before each one.

To undo it, press Win+R, open `shell:startup` and delete `BrightnessKeys`.

## Good to know

- The monitors must support DDC/CI, and it must be switched on in the monitor's own menu.
- The keyboard must send the standard brightness keys. If Windows' brightness slider moves when you press them, it does.
- Each press changes the brightness by 10%; holding the key keeps going.
- The volume and brightness displays appear only when Windows Explorer is not the desktop shell, because Explorer shows its own. Caps Lock and Num Lock always appear.
- The display never takes a click or the focus, and stays away from games in exclusive full screen.
- The Caps Lock and Num Lock display may not appear while a program running as administrator is in front.

## Privacy

It has no network code. It listens for the brightness and volume keys and checks whether Caps Lock or Num Lock was pressed; it does not read what you type. `BrightnessKeys.log`, beside the program, holds brightness changes and errors, and starts empty each time.

## Command line

| Command | What it does |
| --- | --- |
| `BrightnessKeys.exe` | Runs in the background |
| `BrightnessKeys.exe --step -1` | Changes every monitor by that many steps, then exits |
| `BrightnessKeys.exe --test` | Dims each monitor by one step and restores it; the result is in the log |
| `BrightnessKeys.exe --preview DIR` | Saves pictures of the on-screen display to a folder |

Tested on Windows 11 with a Dell U2518D and a TCL 27G64.

*Written with Claude Code.*
