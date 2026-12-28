# Sound Device Switcher

Press **Ctrl + Win + A** to switch the default sound output device on Windows.

It changes both the main playback device and the default communications device, so call apps set to use the Windows default can follow along. It is one small `.exe` with nothing to install.

![The popup, with favorites listed above the other devices](docs/popup.png)

## Install

1. Download `AudioToggle.exe` from the [latest release](https://github.com/MechaKnightz/sound-device-switcher/releases/latest).
2. Put it somewhere permanent and run it. A speaker icon appears near the clock.
3. To start it automatically, right-click the icon and tick **Start with Windows**.

Requires 64-bit Windows 10 or 11. Admin rights are not needed.

The file is not code-signed, so Windows SmartScreen may warn about an unknown publisher. Each release includes a SHA-256 checksum you can compare with the output of `Get-FileHash AudioToggle.exe`.

## Use

| Action | Result |
|---|---|
| Ctrl + Win + A, with favorites | Switches to the next favorite |
| Ctrl + Win + A, without favorites | Opens the list; press again for the next device |
| Click a device, or ↑ / ↓ then Enter | Switches to that device |
| Click a star | Adds or removes a favorite |
| Esc, or click elsewhere | Closes the popup |
| Left-click the tray icon | Opens the list without switching |
| Right-click the tray icon | Hide devices, start with Windows, exit |

## Troubleshooting

- **An app does not follow the switch.** Set its output device to "Default". Some apps only check the default when they start or join a call.
- **The shortcut does nothing.** Another program may already use Ctrl + Win + A. AudioToggle shows a message at startup if so; clicking the tray icon still works.
- **Something else goes wrong.** `%APPDATA%\AudioToggle\log.txt` records shortcut presses, device switches and errors. It stays on your PC.
- **It stopped starting with Windows after being moved.** Run it from the new location and tick **Start with Windows** again.

## Uninstall

Untick **Start with Windows**, choose **Exit** from the tray icon, then delete the `.exe` and the `%APPDATA%\AudioToggle` folder, which holds the favorites, hidden devices and log.

## Build

Run `build.cmd`. It uses the C# compiler included with Windows, so no SDK is needed. Exit the running program first, or the `.exe` will be locked.

## Release

1. Update `AssemblyVersion` in `AudioToggle.cs` and commit it.
2. Push a matching tag:

   ```
   git tag v1.2.3
   git push origin v1.2.3
   ```

GitHub Actions then builds the program and publishes a release with the `.exe` and its checksum. The build fails if the tag and `AssemblyVersion` differ.

## How it works

Windows has no public API for changing the default audio device. Like other tools of this kind, this one uses the undocumented `IPolicyConfig` COM interface, which a future Windows update could change. The shortcut is registered with Windows through `RegisterHotKey`, so the program does not monitor the keyboard. The arrow, Enter and Esc keys are claimed only while the popup is open.
