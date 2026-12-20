# Optikist

A performance mod for Zeepkist.

## Install or update

1. Use the latest stable Steam version of Zeepkist with BepInEx 5.4.21 and ZeepSDK 2.7.5 or newer.
2. Download the Optikist ZIP from [GitHub Releases](https://github.com/zeepkist/optikist/releases) and extract it.
3. Close Zeepkist. In Steam, right-click Zeepkist and select **Manage > Browse local files**.
4. Copy `ZeepCentraal.Optikist.dll` into `BepInEx\plugins`. Replace any old copy.
5. Start Zeepkist and select **Optikist** in ZeepSDK’s mod settings.

To uninstall, close Zeepkist and remove the DLL.

## Contribute

[Report a bug](https://github.com/zeepkist/optikist/issues) with steps to reproduce it and your Zeepkist, Optikist, BepInEx and ZeepSDK versions.
Include relevant lines from `BepInEx\LogOutput.log` after removing personal details.

For code changes, fork and clone the repository. Install the .NET 8 SDK on Windows.
Run this command in PowerShell from the repository root to build and test your changes.

```powershell
./build.ps1
```

The DLL is in `artifacts\performance-mod`. Open a pull request describing what changed and how you tested it.
