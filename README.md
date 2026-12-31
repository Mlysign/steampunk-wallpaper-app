# Steampunk wallpaper app

A small Windows program that gives two Wallpaper Engine wallpapers their live values. The clock shows the battery levels of
your keyboard, mouse, headset and microphone. The hardware machine shows CPU, GPU, memory, network and drives, and the Windows volume if you pick it.

Both wallpapers also work without it. They show the date and your music then.

**Not ready for other PCs yet.** There is no download and no installer so far, and only a few devices are supported.

## What it does on your PC

- It reads battery levels over USB, and usage values and the volume from Windows and the NVIDIA driver.
- It answers on `http://127.0.0.1:47810/`. Only your own PC can reach that address, and requests from websites are refused.
- It sends nothing to the internet.
- It writes its values and a log into the folder `data`.

## Supported devices

| Device | Battery | Charging |
|---|---|---|
| Razer BlackWidow V4 Low-profile HyperSpeed | yes | yes |
| Razer DeathAdder V3 HyperSpeed | yes | yes |
| Logitech G733 | yes | yes |
| Maono wireless microphone | yes | yes |

Graphics card values need an NVIDIA card. The wallpaper has plates for the drives C, E and X. Which drives get them is set in
`config\default.ini`.

## Build it yourself

You need nothing but Windows, it uses the compiler that comes with it.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Then start `bin\DesktopWidgets.exe`. It has no window. To stop it, end `DesktopWidgets.exe` in the Task Manager.

## Files

- `src`: `WidgetHelper.exe`, reads the devices once and ends.
- `hardware`: `DesktopWidgets.exe`, runs in the background and answers the wallpapers.
- `config`: settings, one file for all PCs or one per PC.
