# Walkman

A Walkman for Vintage Story that controls **YouTube Music** on your computer. See what's playing, play and pause, skip, seek, change the volume, like songs, shuffle, repeat, and start any song by link or search, all without leaving the game.

The music plays from the YouTube Music desktop app on your PC, so only you hear it. While a song plays, players who look at you can see what you're listening to (you can switch that off).

## Setting up (once)

1. Install the free **YouTube Music desktop app** by th-ch: https://github.com/th-ch/youtube-music (Windows, Mac, Linux), and sign in.
2. In the app, open **Plugins** and turn on **API Server**. Leave its settings as they are (port 26538).
3. In the game, hold the Walkman, **sneak + right-click** and press **Connect**. The YouTube Music app asks whether to allow "vintagestory-walkman": click **Allow**. (If the game is fullscreen, Alt+Tab to the app.)

## Using it

- **Right-click**: play / pause.
- **Sneak + right-click**: the Walkman menu: song, progress, previous / next, 10 s back / forward, volume, mute, like, dislike, shuffle, repeat.
- **Play a song**: in the menu, paste a YouTube Music link (or a YouTube link) or type a search, then press **Play** (now) or **Queue** (at the end).
- **Number pad** while you carry a Walkman (hotbar or backpack): 5 play/pause, 4 / 6 previous / next, 8 / 2 volume, 9 like, 0 menu. Rebind them under Settings, Controls.
- The song shows at the top of the screen while you hold the Walkman. Switch this in the menu, or keep it on while the Walkman is only in your hotbar or backpack.
- **Sharing**: while a song plays, players who look at you see "*name* is listening to: *song*". Switch it off in the menu.

## Crafting

Rusty gear + resin on top, copper ingot + leather below (2 x 2, any crafting grid).

## Installing

Drop the zip, still zipped, into the `Mods` folder on the server and on every client. Needs Vintage Story 1.22.

## For server owners

`ModConfig/walkman.json`: set `"AllowSharing": false` to stop players sharing what they listen to.

## Playing the app on another computer

The address in the menu can point to another computer on your network (for example `192.168.1.20`). In the app's API Server settings the hostname must then be `0.0.0.0` (the default).
