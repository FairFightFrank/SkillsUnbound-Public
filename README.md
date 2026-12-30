# Skills Unbound for Barotrauma

Skills Unbound lets your crew keep improving their skills beyond level 100. It works on its own with LuaCsForBarotrauma and can also run alongside Quality Unbound.

**Version 0.1.3** · [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3864187358) · [Build and test from source](BUILDING.md)

## Install and play

Subscribe to [LuaCsForBarotrauma](https://steamcommunity.com/sharedfiles/filedetails/?id=2559634234) and Skills Unbound. Enable LuaCs and one copy of Skills Unbound in the mod menu, enable C# mods, then restart. In multiplayer, use matching versions on the server and clients.

Open **Settings → Mod Gameplay Settings → Skills Unbound** to change the skill cap and XP rates. You can adjust global XP, gains above 100 and each of the seven vanilla and DLC skills. To speed up only the later levels, leave global XP at 1.0 and set the multiplier above 100 to 1.5. Apply and restart.

## What's new in 0.1.3

- Turrets stay steady at extreme Weapons levels while your crew keeps the full skill level.
- In player-owned Home & Harbor outposts, the default supply limit is 100 physical items per resource group. Lower workstation limits still apply. Excess stock stays in reserve.
- With [Quality Unbound](https://github.com/FairFightFrank/QualityUnbound-Public) 0.2.30, Skills Unbound handles XP and skill caps. The two mods share the aiming and outpost fixes and use the lower stock limit.

Quality Unbound plans to stop raising the skill cap in 0.3.0. If you're already using Skills Unbound, you can keep your current setup.

## Get help or share an idea

- [Report a bug](https://github.com/FairFightFrank/SkillsUnbound-Public/issues/new) if something breaks or a skill behaves unexpectedly.
- [Browse existing reports](https://github.com/FairFightFrank/SkillsUnbound-Public/issues) to add details to a known issue.
- [Join the discussions](https://github.com/FairFightFrank/SkillsUnbound-Public/discussions) for questions, suggestions, balance ideas and general feedback.

This repository includes the C# source, game content definitions, build scripts and tests. The Workshop provides the playable package.

## Before reporting a problem

Open the in-game console and run `su_status` to check the version, progression settings and Quality Unbound compatibility. If you play on a server, the server sets XP rates. Ask the host to check the command if you lack console permissions.

In **Settings → Mod Gameplay Settings**, a maximum of **0** means unlimited while uncapping is on. The default multipliers are 1.0 and vanilla diminishing returns are on. Apply gameplay changes and restart the game or server. A multiplier of 0 stops the corresponding natural XP gains.

When both mods are loaded, Skills Unbound controls progression and Quality Unbound controls item quality. Please include both versions when reporting an interaction.

**Reports and comments are public.** Remove player names, account IDs, addresses, local file paths and private chat from screenshots and log excerpts. Please keep campaign saves and complete logs off the public tracker.
