# Optikist

Optikist helps Zeepkist spend less time on lighting, reflections, level previews and other players’ soapboxes.
Performance depends on your PC and the level.

## Install or update

1. Install the latest stable Steam version of Zeepkist, BepInEx 5.4.21 and ZeepSDK 2.7.5 or newer.
2. Close Zeepkist. In Steam, open **Manage > Browse local files**.
3. If updating, back up your old Optikist DLL and `BepInEx\config\zeepcentraal.optikist.cfg` outside the plugins folder.
4. Put one copy of `ZeepCentraal.Optikist.dll` in `BepInEx\plugins`. Replace the old DLL and check subfolders for duplicates.
5. Start Zeepkist. Open ZeepSDK’s mod settings and select **Optikist**.

## Choose your settings

- **Enable Mod** controls every feature. Turn it off to restore normal game behavior. Your choices stay saved.
- **Skip Intro** skips the logo and video when loading finishes. Friend invitations still take you to the lobby.
- **Limit Lights** allows up to 48 direct lights, 12 volumetric lights and 12 shadow faces by default. Turn it off if a track looks too dark. Photo Mode ignores these limits.
- **Show other play reflections** shows other players’ soapboxes in real-time reflections, including Photo Mode. It starts off. Floating names stay out of reflections either way.
- **Accurate Reflections** shows your racer in reflections outside split-screen. The config calls this **True Reflections**. Turn it off if reflections slow down the game.
- **Record Gameplay** is off by default. Leave **Vanilla Benchmark** off for normal play.

After a game update, an unavailable setting means Optikist could not safely apply that feature.
Other features can still work. Check `BepInEx\LogOutput.log` for details.

## What changed in 1.8.0

- Zeepkist handles level batching. Optikist ignores old Merge Meshes settings.
- Related patches now stop together if a required game method changes.
- Optikist clears old reflection rooms on level changes and waits for pending captures before releasing buffers.

## Remove or roll back

Close Zeepkist and remove `ZeepCentraal.Optikist.dll` from `BepInEx\plugins`.
To roll back, restore the previous DLL and its matching config. Leave BepInEx and ZeepSDK installed for other mods.

## Report a problem

Include your game, Optikist, BepInEx and ZeepSDK versions, level name, steps to reproduce and relevant log lines.
Mention whether the issue also happens with **Enable Mod** off. Check with only Optikist and its dependencies installed if possible.

Remove personal details before sharing logs. Benchmark JSON can contain local replay paths, settings and installed mods.
Share only the parts needed to explain the problem.

To build and test on Windows, install the .NET 8 SDK and run `./build.ps1` from the repository root.
