# Walkman: notes for future sessions

Follow the project's mod workflow (`claude/mod-workflow.md` in the Claude project): CI build + server test with Vintage Doctor, `[release]` in the commit message to publish, CHANGELOG entry in the same commit.

## How it works
- The Walkman is a **remote for the Pear Desktop app** (pear-devs/pear-desktop, formerly th-ch/youtube-music, archived Dec 2026; API Server plugin unchanged) ("API Server" plugin, REST on port 26538, `/api/v1/...`).
  The user chose this over embedding a browser (Chromium would be 150-250 MB per platform and Google sign-in in embedded
  browsers is unreliable). Ripping audio from YouTube is out (ToS).
- API reference: `git clone --depth 1 https://github.com/pear-devs/pear-desktop`, `src/plugins/api-server/backend/routes/control.ts`
  and `scheme/`. Auth: `POST /auth/{id}` shows an Allow dialog in the app and returns `{accessToken}` (JWT); every `/api/*` call
  then needs `Authorization: Bearer <token>`. 401 = not allowed / token stale (secret changed) -> Connect again. 204 on `/song` = nothing playing.
  Volume 0-100. `/search` returns YouTube Music's raw search JSON; we take the first `watchEndpoint.videoId`.
- Client: `WalkmanClient` polls `/song` every 1 s (5 s when offline/unauthorised) **only while a Walkman is in hotbar/backpack or
  the menu is open**; extras (volume, shuffle, repeat, like) every 3rd poll. All HTTP on the thread pool, results via
  `capi.Event.EnqueueMainThreadTask`. Config: `ModConfig/walkman-client.json` (host, port, token, share/HUD switches).
- Sharing: client sends `NowPlayingPacket` on change (empty = clear); server cleans it (`NowPlaying.Clean`: no < >, control chars, 80 chars),
  stores it in the player entity's watched attribute `walkmanNowPlaying`, clears it on join/leave. `SharingLimiter` allows 4 songs
  a second per player; one that comes too soon waits for its turn (clients send a song only once, so never drop one). Others see it in the HUD
  when they look at the player. Server config `ModConfig/walkman.json` `AllowSharing`.

## Testing
- Self-test runs a **fake YouTube Music API** (`FakeYtm`, HttpListener on localhost) built from the real routes, and drives
  `YtmClient` against it (auth, 401, 204, toggle, volume cap, seek, play-now = queue after current + next, search, repeat, offline).
- Not testable in CI: GUI layout, HUD, hotkeys, item transforms (the user checks in game).
