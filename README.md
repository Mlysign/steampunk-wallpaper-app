# Steampunk wallpaper app

### [Download for Windows](https://github.com/Mlysign/steampunk-wallpaper-app/releases/latest/download/SteampunkWallpaperApp-Setup.exe)

A small Windows program that gives two Wallpaper Engine wallpapers their live values. The clock shows the battery levels of
your keyboard, mouse, headset and microphone. The hardware machine shows CPU, GPU, memory, network and drives, and the Windows volume if you pick it.

Both wallpapers also work without it. They show the date and your music then.

## Install and remove

1. Download the file with the link above and open it.
2. Click "Install". It needs no admin rights and starts with Windows from then on.

Windows may warn you about an unknown publisher, because the file isn't signed. Click "More info", then "Run anyway", or build it yourself (see below).

To remove it, open the Windows settings, go to "Installed apps" and look for "Steampunk Wallpaper App".

The app lives in `%LOCALAPPDATA%\Programs\SteampunkWallpaperApp`.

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

Graphics cards: NVIDIA values come from its driver, all others from Windows. Some of those don't report a temperature.
So far this has only been tested on a PC with an NVIDIA card.

The first three tubes show the first three drives inside your PC. You can pick others in `config\default.ini`. A drive that you plug in shows in the fourth tube.

## Build it yourself

You need nothing but Windows, it uses the compiler that comes with it.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

That makes `bin\SteampunkWallpaperApp-Setup.exe`, the same file as the download. To run the app without installing it, start `bin\DesktopWidgets.exe`. It has no window. To stop it, end `DesktopWidgets.exe` in the Task Manager.

## Files

- `src`: `WidgetHelper.exe`, reads the devices once and ends.
- `hardware`: `DesktopWidgets.exe`, runs in the background and answers the wallpapers.
- `setup`: the installer, with both programs inside.
- `config`: settings, one file for all PCs or one per PC.
