# Using DollMI

A walk from the release zip to a mod on screen. If something goes wrong, the last section covers what
usually causes it.

## 1. Install

Extract the release zip anywhere you like — Desktop, a games folder, an external drive. Do not
extract it *into* the game folder; DollMI keeps its mods beside itself on purpose, so that a game
update can never touch them.

Run `DollMI.exe`. There is no installer and no runtime to install.

The first thing to check is the bottom-right of the window: it should read **✓ 3DMigoto ready**. That
is the app confirming that the 3DMigoto it ships with is intact. If it says a piece is missing, the
extract was incomplete — re-extract the whole zip.

## 2. Point it at the game

The top of the window shows **Game:** and the folder it found. Steam and standalone installs are
detected automatically, so this is usually already done.

If it says no game folder was found, open **Settings** and pick the folder by hand. It is the one
containing `GF2_Exilium_Data` — for a default Steam install, something like:

```
C:\Program Files (x86)\Steam\steamapps\common\GIRLS' FRONTLINE 2 EXILIUM
```

## 3. Add a mod

Drag the mod onto the window — a folder or a `.zip`, either works — or use **Add mod…**.

What you want to drop is the mod folder itself: the one that has `mod.ini` in it. If the zip you
downloaded holds one folder with everything inside it, drop the zip and DollMI works it out.

The mod appears as a card, **off**. Nothing has changed in the game yet.

If the card says it is already in the library, a mod by that name is already there. Delete that one
first — DollMI does not overwrite a mod in place.

## 4. Switch it on

Click **Activate** on the card. The badge flips to active.

Behind the scenes this renames the mod's folder: 3DMigoto skips any folder whose name starts with
`DISABLED_`, and that prefix is the whole of "off". You can see it for yourself with **ⓘ → Reveal
folder**.

Only run one mod per character at a time. Two mods that replace the same meshes will fight, and
neither DollMI nor 3DMigoto picks a winner.

## 5. Launch

Click **▶ Launch game**.

- Windows asks for administrator rights. That is 3DMigoto's loader, and it genuinely needs them —
  it has to hook the game as the game starts up. Approve it.
- The loader starts, then the game does. Give it a moment; the line beside the button reports each
  stage.
- The button stays off while the game is running.

**Start the game from DollMI, not from Steam.** 3DMigoto cannot attach to a game that is already
running, so a game started any other way will simply have no mods in it.

Once you are in game, your mod should be visible on the character it was built for.

## 6. Change your mind, in game

**F10** is 3DMigoto's own key: it reloads every mod without restarting the game.

That makes DollMI usable with the game still open. Alt-tab out, activate or deactivate whatever you
like, alt-tab back, press F10, and the change is on screen. No restart, no relaunch.

## 7. Housekeeping

- **ⓘ** opens the details drawer — version, author, description, and the mod's own `README.txt` if it
  came with one. Worth a look before asking why a mod does something unexpected.
- **Delete** removes the mod's folder from the library for good. An active mod can be deleted; the
  confirmation says so. Shift-clicking Delete on a card skips the confirmation.
- **Search** filters the list once you have more mods than fit the window.
- **Settings → Copy diagnostics** puts a redacted summary on your clipboard — app version, your mods
  and their states, and the environment facts that explain most problems. Paste it when asking for
  help; it carries no usernames or personal paths.

## When something doesn't work

**The mod isn't in the game.**
Check, in this order: the card is active; the game was started with **Launch game** rather than from
Steam; and you are looking at the right character. Press F10 in game to force a reload. If it still
does not appear, the mod may have been built for an older version of the game — a game update can
leave a mod pointing at geometry that no longer matches, and the result is a mod that quietly does
nothing.

**A mod won't switch on or off.**
The message says what the file system refused. If it mentions the game holding the files, close the
game and try again.

**"Locate the game folder" and auto-detect fails.**
Set the folder in Settings. Pick the folder containing `GF2_Exilium_Data`, not `GF2_Exilium_Data`
itself and not the Steam `common` folder.

**Launch game is greyed out.**
Hover it — it says which half is missing: no game folder, an incomplete bundled 3DMigoto, or the
game already running.

**Two cards for the same mod, marked as a duplicate.**
Two folders in `3dmigoto\Mods\` claim the same name — usually one active and one `DISABLED_` copy
left by hand. DollMI will not guess which you meant. Open `3dmigoto\Mods\` and delete the one you do
not want.

## Updating DollMI

Extract the new zip into a **fresh folder**, then move your `3dmigoto\Mods\` folder across. Extracting
over the old folder works and keeps your mods, but it can leave behind files an older version shipped
and this one no longer uses.
