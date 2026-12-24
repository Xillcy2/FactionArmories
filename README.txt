FACTION ARMORIES & ARMOR VARIETY - a code mod for Meitou (Kenshi)
==================================================================

Your mod list is full of armour and weapons that nobody in the world ever wears. This mod finds them and hands them out.

Every time the game loads, Faction Armories looks at the armour and melee weapons your mods add, and picks out the ones
no ordinary NPC wears or carries. It then gives them out, using whatever mods YOU have installed:

- Faction armour: each faction gets armour of its own, a matching set where one exists (helmet, chest, legs, boots,
  gloves from the same set), matched to what its people already wear: the same kind of armour, a similar price and
  protection, and the same look (heavy plate to soldiers, cloth to farmers and nomads). Samurai stay samurai,
  Holy Nation paladins stay in plate.
- Faction weapons: each faction gets a weapon of its own of the kind its people already carry (a katana to sword
  users, a hammer to hammer users), at the same quality level.
- Wanderers: what is left over goes to drifters, vagrants, wandering adventurers and other people with no faction, so
  walking the world you meet a wider mix of armour and weapons.
- Shops: armour and weapon traders of a faction stock its new gear.

Nothing is taken away. People still wear what they wore before; the new pieces are added to what they can roll, with
a modest chance (about 1 in 5 for a faction's own armour, less for wanderers), so the old looks stay common. Nobody is
armed less often than before: a weapon only goes where it fits on the hip or the back.


SUMMARY WINDOW
--------------
The first time you play with the mod, a window shows what it found in your mods and who got what, faction by faction,
so you can see it worked. It shows again only when your mods' armour or weapons change (or the mod is updated).

It has three tabs:
- Summary: what was found and who got what.
- Left out: the gear that was not handed out, grouped by the reason (belt items, missing models or textures, special
  items, nobody it suits, and so on).
- By mod: how much of each mod's gear is in use, handed out or left out. Mods whose gear no NPC uses come first, with
  other ways to get it (shops, crafting, loot), what else the mod adds, and which of your mods need it.

The whole list is also saved as a text file at every game start: gear-list.txt, in the FactionArmories folder of
Meitou's data folder (normally %LOCALAPPDATA%\Meitou\FactionArmories). The Left out tab shows where it is.

Unused gear alone is not a reason to remove a mod: saves and other mods can still depend on it.

SETTINGS (Esc > Settings > Mods > FactionArmories)
--------------------------------------------------
  Summary                      Show: opens the summary window.
  Open the summary by itself   On / Off. (On)

GOOD TO KNOW
------------
- Works with any mod list. It only uses what is installed; with no extra armour or weapon mods it changes nothing.
- It changes game data at load, not your save. People already spawned keep their gear; new people (and people who
  respawn) get the new choices. Removing the mod is safe: new people go back to the old lists.
- The same mod list always gives the same result, so a faction keeps its armour from one session to the next.
  Adding or removing armour mods can move pieces between factions.
- Skipped on purpose: unique characters, start squads, slaves, items that are locked or broken (missing meshes or
  textures), very cheap or very expensive items, and pieces whose names say they are joke, test or debug items.
- RPG Classes and Fallout 4 equipment mods are left alone (their gear has its own rules).
- It takes about three seconds at load on a 790-mod list. The game log lists what was handed out
  ("FactionArmories: ... handed out").


REQUIREMENTS AND INSTALL
------------------------
The newest Meitou (built and tested on 0.47.0). Subscribe, or put the FactionArmories folder in Kenshi\mods, and enable
Faction Armories in the Meitou launcher (code mods go last in the list). Meitou asks once whether to trust the code mod.

This replaces the earlier "Nameless Encounters" data mod: you can disable Nameless Encounters.mod; Samurai of the
Nameless is no longer required (if you have it, its armour is handed out like any other).
