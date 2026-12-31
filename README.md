# Roos Works Share Manager (beta)

Finds shared folders (SMB shares) on your network, connects them as drives with a name and letter, and watches them if you
want. When a drive stops working it tells you what is wrong and what helps.

<!-- download -->
**[Download Share Manager 0.10.5 beta](https://github.com/roos-works/share-manager/raw/main/updates/Roos-Works-Share-Manager-0.10.5.exe)**

This is a beta: something may still go wrong. Tell us with **Report a problem** under Settings, or with an issue here.

You need Windows 10 or 11 and the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64).
Start the exe and choose: install it for yourself (no administrator needed), or use it portable. The exe is not digitally signed, so Windows may show a SmartScreen warning.

## Good to know

- At the first start you choose simple or advanced mode. The guide in the app explains everything.
- Dutch, English (UK and US), German, French and Spanish.
- User names and passwords are kept in Windows Credential Manager, never in the files of the app or in an export.
- After a rejected password the app stops trying until you type a new one, so your account doesn't get locked.
- The scan only tries TCP port 445, only in your own network range and only when you press the button. On a company network, ask the administrator first.
- The app never turns on SMB 1 or guest access and never turns off SMB signing.
- **Installed**, the app can stay next to the clock and start with Windows, to watch your drives all the time. You can turn both off, during the install and later under Settings. It is copied to `%LOCALAPPDATA%\Programs\Roos Works Share Manager`.
- **Portable**, nothing is installed and the app only runs while its window is open. Its settings are still kept in `%APPDATA%\Roos Works Share Manager` on that PC.
- To remove an installed app: Windows Settings > Apps > Installed apps. That also deletes its settings, log and installation number. Portable: delete the exe and the folder
  `%APPDATA%\Roos Works Share Manager`. Connected drives stay in Windows until you disconnect them.

## Updates

The app looks in this repository for a new version when it starts and then every 24 hours. It only updates when you click
**Update to ...**. See [CHANGELOG.md](CHANGELOG.md) for what changed.

## Usage reporting

The app sends a small usage report to Roos Works (roos-works.com) when it starts and then every 24 hours while it is running:
the name and version of the app, the name and version of Windows, and a random number that belongs to the installation.
It doesn't contain your name, computer name, files, settings or anything you do in the app. This can't be turned off.
The welcome page says so before the first report, and the full text is under Settings. A bug report is only sent when you press Send.

## Licence

Copyright (C) 2026 Roos Works

This program is free software under the [GNU General Public License version 3](LICENSE.txt) (GPL-3.0-only).
It comes without any warranty. The fonts Chakra Petch and Inter have their own licence, the SIL Open Font License; see `src/Fonts`.

## For developers

From `src`: `dotnet publish -c Release -o ..\app`.

- `Diagnosis.cs` decides what is wrong and holds the explanations. `Network.cs` is the only file that talks to Windows about shares. `Watcher.cs` checks drives and decides when to tell the user. `MainWindow.cs` has one method per page.
- `texts.txt` holds the translations: the English text, then a line per language. New language: also a line in `L.cs` and a flag in `Flags.cs`.
- `--selftest <file>` checks logic, translations and pages with a pretend network. `--render <folder>` saves pictures of every page.
- `--check \\server\share` writes what is wrong with a real share to `check.txt`. `--live \\server\share` connects, breaks, repairs and removes a real drive, result in `live.txt`.
- With `SHAREMANAGER_TEST_ROOT` set to a folder, settings stay there, installing happens next to that folder, Start with Windows is not changed and nothing is sent. Drives you connect are still real.
- `src\tools\test-online.ps1` tests usage reports, bug reports and updates with a server on this PC.
- `src\tools\test-install.ps1` installs, updates and removes the app in a test folder, and tests portable use.
- `src\tools\publish-update.ps1` prepares a release in `updates`. Pushing that to `main` offers it to all users.
