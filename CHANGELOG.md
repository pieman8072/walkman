# Changelog

All notable changes to the Walkman mod. Format: [Keep a Changelog](https://keepachangelog.com/).

## [1.0.3] - 2026-12-27
### Fixed
- **Searching for a title of exactly 11 letters works** ("Radioactive", "rock-n-roll", "Summertime1"). It was taken for a video id, failed and could skip the song that was playing.
- **Others always see the song you are on now.** After quickly turning sharing off and on, or picking the Walkman up and putting it back, your song could stay hidden until the next one.
- If the Walkman can't read its settings file, it keeps a copy (`walkman-client.json.unreadable`) before starting a new one, so the address and the app's permission aren't lost.
- A typing mistake in the server's `ModConfig/walkman.json` no longer makes the mod overwrite the whole file with the defaults.

## [1.0.2] - 2026-12-02

### Fixed
- **The Walkman now shows your real volume and remembers it.** The volume slider used to start at 0 and never picked up the app's volume. The Walkman now keeps the last volume it knew between game sessions.
- **The play time stays right.** The Walkman now keeps its own clock for the song and only follows the app when you seek or pause, so the time no longer sticks or drifts.
- **Long song names no longer spill out of the box** at the top of the screen. It now shows the title on one line and the artist with the time on a second, each shortened with … when too long. The menu shortens long titles too.
- **The volume slider no longer jumps back while you look at the menu.** It only moves when the volume really changes.

### Changed
- **Setup tip:** after turning on the API Server plugin, restart Pear Desktop once. Until then the app doesn't report its volume, play position, shuffle, repeat or like state.

## [1.0.1] - 2026-12-02

### Changed
- **The setup help now points to Pear Desktop.** The YouTube Music desktop app the Walkman works with has been renamed from th-ch/youtube-music to Pear Desktop (github.com/pear-devs/pear-desktop). It works exactly the same; only the name and download page changed.

## [1.0.0] - 2026-12-02

### Added
- **The Walkman: control YouTube Music from inside the game.** Craft it from a rusty gear, resin, a copper ingot and leather. It works as a remote for the Pear Desktop app (YouTube Music) on your computer, so the music comes from the app and only you hear it.
- **Right-click to play or pause, sneak + right-click for the menu.** The menu shows the song, artist, album and progress, with buttons for previous/next, 10 seconds back/forward, volume, mute, like, dislike, shuffle and repeat.
- **Play any song.** Paste a YouTube Music or YouTube link, or type what to search for, and it plays right away (or press Queue to add it to the end).
- **Number pad remote.** While you carry a Walkman: 5 play/pause, 4/6 previous/next, 8/2 volume, 9 like, 0 menu. Change them under Controls.
- **Now playing at the top of your screen** while you hold the Walkman (switchable, or keep it on while it's only in your hotbar or backpack). The tooltip shows the song too.
- **Show nearby players what you're listening to.** Players who look at you see the song while it plays. On by default; switch it off in the Walkman's menu. Server owners can turn sharing off with `AllowSharing` in `ModConfig/walkman.json`.
- Handbook page with the setup steps.
